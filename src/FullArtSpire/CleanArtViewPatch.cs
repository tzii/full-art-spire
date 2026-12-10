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
    private static bool _loggedToggle;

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
                // The settings language may have changed since the screen was
                // built; re-label before sizing the row to the text.
                if (!cleanTickbox.Visible && cleanTickbox.GetNodeOrNull<MegaLabel>("Row/CleanArtLabel") is { } label
                    && label.Text != SettingsText.CleanArtLabel)
                    label.SetTextAutoSize(SettingsText.CleanArtLabel);
                FitToRow(cleanTickbox, upgradeTickbox);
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
        NTickbox? created = null;
        try
        {
            Node? parent = upgradeTickbox.GetParent();
            if (parent is null) return null;

            // The game's View Upgrades box (%Upgrade) is an HBoxContainer with
            // NUpgradePreviewTickbox attached; its children (the tickbox scene
            // instance %TickboxVisuals, %HotkeyIcon, %ShowUpgradeLabel) are owned
            // by the screen. Neither instantiating the tickbox scene (its root
            // is a plain Control) nor duplicating %Upgrade works: a copy's
            // children have no owner, so NTickbox.ConnectSignals cannot find
            // %TickboxVisuals, and the copy would inherit the confirm hotkey.
            // Build a plain NTickbox (no hotkeys) around copies of the visuals
            // and the label instead.
            Control visualsSource = upgradeTickbox.GetNode<Control>("%TickboxVisuals");
            MegaLabel? labelSource = screen.GetNodeOrNull<MegaLabel>("%ShowUpgradeLabel");
            const Node.DuplicateFlags copyFlags = Node.DuplicateFlags.Groups | Node.DuplicateFlags.Scripts
                | Node.DuplicateFlags.UseInstantiation;

            var cleanTickbox = new NTickbox
            {
                Name = "FullArtSpireCleanArtTickbox",
                FocusMode = Control.FocusModeEnum.All,
                AnchorLeft = upgradeTickbox.AnchorLeft,
                AnchorTop = upgradeTickbox.AnchorTop,
                AnchorRight = upgradeTickbox.AnchorRight,
                AnchorBottom = upgradeTickbox.AnchorBottom,
                OffsetLeft = upgradeTickbox.OffsetLeft,
                OffsetTop = upgradeTickbox.OffsetTop,
                OffsetRight = upgradeTickbox.OffsetRight,
                OffsetBottom = upgradeTickbox.OffsetBottom,
                Scale = upgradeTickbox.Scale,
                PivotOffset = upgradeTickbox.PivotOffset,
                SizeFlagsHorizontal = upgradeTickbox.SizeFlagsHorizontal,
                SizeFlagsVertical = upgradeTickbox.SizeFlagsVertical,
            };
            created = cleanTickbox;

            var row = new HBoxContainer { Name = "Row", MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", upgradeTickbox.GetThemeConstant("separation", "HBoxContainer"));
            if (upgradeTickbox.Get("alignment").VariantType == Variant.Type.Int)
                row.Alignment = (BoxContainer.AlignmentMode)upgradeTickbox.Get("alignment").AsInt32();
            cleanTickbox.AddChild(row);
            row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

            var visuals = (Control)visualsSource.Duplicate((int)copyFlags);
            visuals.Name = "TickboxVisuals";
            // Own hover shader, so hovering one box does not light up both.
            if (visualsSource.Material?.Duplicate() is Material material) visuals.Material = material;
            row.AddChild(visuals);
            visuals.Owner = cleanTickbox;
            visuals.UniqueNameInOwner = true;

            MegaLabel? cleanLabel = null;
            if (labelSource?.Duplicate((int)copyFlags) is MegaLabel label)
            {
                label.UniqueNameInOwner = false;
                label.Name = "CleanArtLabel";
                row.AddChild(label);
                cleanLabel = label;
            }
            IgnoreMouse(row);

            parent.AddChild(cleanTickbox);
            cleanLabel?.SetTextAutoSize(SettingsText.CleanArtLabel);
            cleanTickbox.IsTicked = false;
            cleanTickbox.Visible = false;
            cleanTickbox.MouseFilter = Control.MouseFilterEnum.Ignore;
            cleanTickbox.Disable();
            if (!_loggedToggle)
            {
                _loggedToggle = true;
                GD.Print($"[{ModIdentity.ModId}] Added the Clean Art toggle to the inspect screen.");
            }
            return cleanTickbox;
        }
        catch (Exception ex)
        {
            if (created is not null && GodotObject.IsInstanceValid(created))
            {
                if (created.IsInsideTree()) created.QueueFree();
                else created.Free();
            }
            if (!_warnedToggle)
            {
                _warnedToggle = true;
                GD.PushWarning($"[FullArtSpire] Could not add Clean Art toggle on inspect screen (Hold V still works): {ex.Message}");
            }
            return null;
        }
    }

    // Clicks go to the tickbox itself (NClickableControl._GuiInput), never to
    // the copied visuals or label.
    private static void IgnoreMouse(Node node)
    {
        if (node is Control control) control.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (Node child in node.GetChildren()) IgnoreMouse(child);
    }

    // The row fills a plain Control, so size the tickbox to the row (at least
    // as tall as the game's box): the whole row is the click target, as on
    // the game's box, and both rows line up.
    private static void FitToRow(NTickbox tickbox, Control upgradeTickbox)
    {
        if (tickbox.GetNodeOrNull<Control>("Row") is not { } row) return;
        Vector2 min = row.GetCombinedMinimumSize();
        var size = new Vector2(min.X, MathF.Max(min.Y, upgradeTickbox.Size.Y));
        if (tickbox.CustomMinimumSize != size) tickbox.CustomMinimumSize = size;
        if (tickbox.Size != size) tickbox.Size = size;
    }
}
