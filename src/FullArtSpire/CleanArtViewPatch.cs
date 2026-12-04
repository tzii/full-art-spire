using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace FullArtSpire;

[HarmonyPatch(typeof(NInspectCardScreen), "_Ready")]
internal static class CleanArtViewPatch
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo? CardField = typeof(NInspectCardScreen).GetField("_card", Instance);
    private static readonly FieldInfo[] ChromeFields = new[]
    {
        "_titleLabel", "_descriptionLabel", "_frame", "_ancientBorder", "_ancientBanner",
        "_ancientTextBg", "_portraitBorder", "_banner", "_typePlaque", "_typeLabel",
        "_energyIcon", "_energyLabel", "_unplayableEnergyIcon", "_starIcon", "_starLabel",
        "_unplayableStarIcon", "_enchantmentTab", "_enchantmentVfxOverride",
    }.Select(name => typeof(NCard).GetField(name, Instance)).OfType<FieldInfo>().ToArray();

    private static void Postfix(NInspectCardScreen __instance)
    {
        SceneTree tree = __instance.GetTree();
        var saved = new Dictionary<CanvasItem, (Color Color, bool Subtree)>();
        NCard? hiddenCard = null;

        void Restore()
        {
            foreach (var (node, state) in saved)
            {
                if (!GodotObject.IsInstanceValid(node)) continue;
                if (state.Subtree) node.Modulate = state.Color;
                else node.SelfModulate = state.Color;
            }
            saved.Clear();
            hiddenCard = null;
        }

        void Poll()
        {
            if (!FullArtModConfig.CleanArtView || !Input.IsPhysicalKeyPressed(Key.V)
                || !__instance.IsVisibleInTree() || NDevConsole.IsConsoleVisible
                || !ActiveScreenContext.Instance.IsCurrent(__instance)
                || CardField?.GetValue(__instance) is not NCard card
                || card.Visibility != ModelVisibility.Visible
                || !FullArtPackRegistry.HasReplacement(card.Model?.GetType().FullName))
            {
                Restore();
                return;
            }

            if (hiddenCard != card) Restore();
            hiddenCard = card;
            foreach (FieldInfo field in ChromeFields)
            {
                if (field.GetValue(card) is not CanvasItem node || !GodotObject.IsInstanceValid(node)) continue;
                bool subtree = field.Name is "_ancientBanner" or "_enchantmentTab";
                saved.TryAdd(node, (subtree ? node.Modulate : node.SelfModulate, subtree));
                if (subtree) node.Modulate = node.Modulate with { A = 0f };
                else node.SelfModulate = node.SelfModulate with { A = 0f };
            }
        }

        tree.ProcessFrame += Poll;
        __instance.TreeExiting += () =>
        {
            tree.ProcessFrame -= Poll;
            Restore();
        };
    }
}
