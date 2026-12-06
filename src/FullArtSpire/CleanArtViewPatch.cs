using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace FullArtSpire;

[HarmonyPatch(typeof(NInspectCardScreen), "_Ready")]
internal static class CleanArtViewPatch
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo? CardField = typeof(NInspectCardScreen).GetField("_card", Instance);
    private static readonly FieldInfo? UpgradeTickboxField = typeof(NInspectCardScreen).GetField("_upgradeTickbox", Instance);
    private static readonly FieldInfo[] ChromeFields = new[]
    {
        "_titleLabel", "_descriptionLabel", "_frame", "_ancientBorder", "_ancientBanner",
        "_ancientTextBg", "_portraitBorder", "_banner", "_typePlaque", "_typeLabel",
        "_energyIcon", "_energyLabel", "_unplayableEnergyIcon", "_starIcon", "_starLabel",
        "_unplayableStarIcon", "_enchantmentTab", "_enchantmentVfxOverride",
    }.Select(name => typeof(NCard).GetField(name, Instance)).OfType<FieldInfo>().ToArray();

    private static bool _warnedToggle;

    private static void Postfix(NInspectCardScreen __instance)
    {
        SceneTree tree = __instance.GetTree();
        var saved = new Dictionary<CanvasItem, (Color Color, bool Subtree)>();
        NCard? hiddenCard = null;
        CardModel? hiddenModel = null;

        NTickbox? upgradeTickbox = UpgradeTickboxField?.GetValue(__instance) as NTickbox;
        NTickbox? cleanTickbox = upgradeTickbox is not null ? TryCreateCleanToggle(__instance, upgradeTickbox) : null;
        float? upgradeBaseX = null;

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
            hiddenModel = null;
        }

        void ResetToggle()
        {
            if (cleanTickbox is null || !GodotObject.IsInstanceValid(cleanTickbox)) return;
            if (cleanTickbox.IsTicked) cleanTickbox.IsTicked = false;
            if (cleanTickbox.Visible)
            {
                cleanTickbox.Visible = false;
                cleanTickbox.MouseFilter = Control.MouseFilterEnum.Ignore;
                cleanTickbox.Disable();
            }
            if (upgradeBaseX is { } baseX && upgradeTickbox is not null
                && GodotObject.IsInstanceValid(upgradeTickbox)
                && upgradeTickbox.GetParent() is not BoxContainer)
            {
                upgradeTickbox.Position = upgradeTickbox.Position with { X = baseX };
            }
        }

        void SyncToggleLayout(bool canClean)
        {
            if (cleanTickbox is null || !GodotObject.IsInstanceValid(cleanTickbox)
                || upgradeTickbox is null || !GodotObject.IsInstanceValid(upgradeTickbox))
                return;

            if (canClean)
            {
                if (!cleanTickbox.Visible)
                {
                    cleanTickbox.Visible = true;
                    cleanTickbox.MouseFilter = Control.MouseFilterEnum.Stop;
                    cleanTickbox.Enable();
                }
            }
            else if (cleanTickbox.Visible)
            {
                cleanTickbox.IsTicked = false;
                cleanTickbox.Visible = false;
                cleanTickbox.MouseFilter = Control.MouseFilterEnum.Ignore;
                cleanTickbox.Disable();
            }

            if (upgradeTickbox.GetParent() is BoxContainer) return;

            upgradeBaseX ??= upgradeTickbox.Position.X;
            float baseX = upgradeBaseX.Value;
            bool showUpgrade = upgradeTickbox.Visible;
            if (showUpgrade && canClean)
            {
                float halfOffset = MathF.Max(155f, upgradeTickbox.Size.X * 0.55f + 28f);
                upgradeTickbox.Position = upgradeTickbox.Position with { X = baseX - halfOffset };
                cleanTickbox.Position = new Vector2(baseX + halfOffset, upgradeTickbox.Position.Y);
            }
            else if (showUpgrade)
            {
                upgradeTickbox.Position = upgradeTickbox.Position with { X = baseX };
            }
            else if (canClean)
            {
                cleanTickbox.Position = new Vector2(baseX, upgradeTickbox.Position.Y);
            }
        }

        void Poll()
        {
            if (!GodotObject.IsInstanceValid(__instance) || !__instance.IsVisibleInTree()
                || !ActiveScreenContext.Instance.IsCurrent(__instance))
            {
                ResetToggle();
                Restore();
                return;
            }

            NCard? card = CardField?.GetValue(__instance) as NCard;
            bool canClean = FullArtModConfig.CleanArtView
                && card is not null
                && card.Visibility == ModelVisibility.Visible
                && FullArtPackRegistry.HasReplacement(card.Model?.GetType().FullName);

            SyncToggleLayout(canClean);

            bool pinned = cleanTickbox is not null && GodotObject.IsInstanceValid(cleanTickbox) && cleanTickbox.IsTicked;
            bool held = Input.IsPhysicalKeyPressed(Key.V);
            if (!canClean || NDevConsole.IsConsoleVisible || !(pinned || held) || card is null)
            {
                Restore();
                return;
            }

            if (hiddenCard != card || !ReferenceEquals(hiddenModel, card.Model)) Restore();
            hiddenCard = card;
            hiddenModel = card.Model;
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

    private static NTickbox? TryCreateCleanToggle(NInspectCardScreen screen, NTickbox upgradeTickbox)
    {
        try
        {
            Node? parent = upgradeTickbox.GetParent();
            if (parent is null) return null;

            string scenePath = !string.IsNullOrEmpty(upgradeTickbox.SceneFilePath)
                ? upgradeTickbox.SceneFilePath
                : SceneHelper.GetScenePath("ui/tickbox");
            if (string.IsNullOrEmpty(scenePath) || !ResourceLoader.Exists(scenePath))
                return null;

            NTickbox cleanTickbox = PreloadManager.Cache.GetScene(scenePath).Instantiate<NTickbox>();
            cleanTickbox.Name = "FullArtSpireCleanArtTickbox";
            cleanTickbox.AnchorLeft = upgradeTickbox.AnchorLeft;
            cleanTickbox.AnchorTop = upgradeTickbox.AnchorTop;
            cleanTickbox.AnchorRight = upgradeTickbox.AnchorRight;
            cleanTickbox.AnchorBottom = upgradeTickbox.AnchorBottom;
            cleanTickbox.OffsetLeft = upgradeTickbox.OffsetLeft;
            cleanTickbox.OffsetTop = upgradeTickbox.OffsetTop;
            cleanTickbox.OffsetRight = upgradeTickbox.OffsetRight;
            cleanTickbox.OffsetBottom = upgradeTickbox.OffsetBottom;
            cleanTickbox.Scale = upgradeTickbox.Scale;
            cleanTickbox.PivotOffset = upgradeTickbox.PivotOffset;
            cleanTickbox.CustomMinimumSize = upgradeTickbox.CustomMinimumSize;
            cleanTickbox.SizeFlagsHorizontal = upgradeTickbox.SizeFlagsHorizontal;
            cleanTickbox.SizeFlagsVertical = upgradeTickbox.SizeFlagsVertical;

            MegaLabel? upgradeLabel = screen.GetNodeOrNull<MegaLabel>("%ShowUpgradeLabel");
            MegaLabel? cleanLabel = null;
            if (upgradeLabel?.Duplicate(0) is MegaLabel duplicatedLabel)
            {
                duplicatedLabel.UniqueNameInOwner = false;
                duplicatedLabel.Name = "CleanArtLabel";
                if (upgradeLabel.GetParent() != upgradeTickbox)
                {
                    duplicatedLabel.Position = new Vector2(MathF.Max(upgradeTickbox.Size.X, 48f) + 12f, 0f);
                }
                cleanTickbox.AddChild(duplicatedLabel);
                cleanLabel = duplicatedLabel;
            }

            parent.AddChild(cleanTickbox);
            cleanLabel?.SetTextAutoSize("Clean Art (V)");
            cleanTickbox.IsTicked = false;
            cleanTickbox.Visible = false;
            cleanTickbox.MouseFilter = Control.MouseFilterEnum.Ignore;
            cleanTickbox.Disable();
            return cleanTickbox;
        }
        catch (Exception ex)
        {
            if (!_warnedToggle)
            {
                _warnedToggle = true;
                GD.PushWarning($"[FullArtSpire] Could not add Clean Art toggle on inspect screen (Hold V still works): {ex.Message}");
            }
            return null;
        }
    }
}
