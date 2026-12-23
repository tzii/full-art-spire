using BaseLib.Config;
using BaseLib.Extensions;
using Godot;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace FullArtSpire;

[ConfigHoverTipsByDefault]
public class FullArtModConfig : SimpleModConfig
{
    [ConfigHideInUI]
    public static bool EnableFullArt { get; set; } = true;

    // Ids of packs the player switched off, comma-separated and sorted. Packs are
    // on unless listed, so newly installed packs appear switched on. Edited
    // through the pack switches in SetupConfigUI.
    [ConfigHideInUI]
    public static string DisabledPacks { get; set; } = "";

    // Runtime models (full .NET type names) of single cards the player switched
    // back to the game's own look, comma-separated and sorted. They get no full
    // art from any pack, which leaves them to other mods.
    [ConfigHideInUI]
    public static string DisabledCards { get; set; } = "";

    // Set once the packs a 0.3.x player had switched off have been copied into
    // DisabledPacks, so later launches respect the player's own switches.
    [ConfigHideInUI]
    [ConfigIgnoreRestoreDefaults]
    public static bool LegacyPackSelectionImported { get; set; } = false;

    // The page's language. Built by hand at the very top of the page, labelled
    // in both languages; a reading preference, so Restore defaults keeps it.
    [ConfigHideInUI]
    [ConfigIgnoreRestoreDefaults]
    public static SettingsLanguage SettingsLanguage { get; set; } = SettingsLanguage.Auto;

    // Rows appear in declaration order; [ConfigSection] starts a group. Labels,
    // group titles and hover tips are in SettingsText. Saved settings are keyed
    // by property name, so names stay fixed whatever the order.

    [ConfigSection("DepthSection")]
    public static bool EnableLayeredCards { get; set; } = true;

    [ConfigVisibleIf(nameof(EnableLayeredCards))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float LayerDepth { get; set; } = 1f;

    // How far the character follows the pointer; zero keeps it fixed.
    [ConfigVisibleIf(nameof(EnableLayeredCards))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float PortraitParallax { get; set; } = 0.5f;

    // Shadow, rim light and background recession that separate the character.
    [ConfigVisibleIf(nameof(EnableLayeredCards))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float SubjectPop { get; set; } = 0.5f;

    [ConfigSection("FinishesSection")]
    public static bool EnableEffects { get; set; } = true;

    // Subtle satin on commons, escalating to prismatic glints and an aura on the rarest.
    [ConfigVisibleIf(nameof(EnableEffects))]
    public static FinishAssignment FinishAssignment { get; set; } = FinishAssignment.RarityShowcase;

    [ConfigVisibleIf(nameof(ShowUpgradeFinish))]
    public static bool UpgradeFinishBoost { get; set; } = true;

    [ConfigVisibleIf(nameof(ShowSingleFinish))]
    public static TrialFinish SingleFinish { get; set; } = TrialFinish.Foil;

    [ConfigVisibleIf(nameof(ShowFinishSeed))]
    [ConfigSlider(0, 999, 1, Format = "{0:F0}")]
    public static int FinishSeed { get; set; } = 0;

    // Applies to PackDefault only; the rarity showcase already tiers every card.
    [ConfigVisibleIf(nameof(ShowRareFirst))]
    public static bool RareFirstEffects { get; set; } = true;

    // Finishes on the reviewed depth subject of every layered card.
    [ConfigVisibleIf(nameof(EnableEffects))]
    public static bool LayerSubjectFinishes { get; set; } = true;

    // 1.0 is the designed look; lower values fade every finish together.
    [ConfigVisibleIf(nameof(EnableEffects))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float EffectIntensity { get; set; } = 1f;

    [ConfigSection("FinishStrengthSection")]
    [ConfigVisibleIf(nameof(EnableEffects))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float GridIntensity { get; set; } = 0.5f;

    [ConfigVisibleIf(nameof(EnableEffects))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float HandIntensity { get; set; } = 0.8f;

    [ConfigVisibleIf(nameof(EnableEffects))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float FocusedIntensity { get; set; } = 1f;

    [ConfigVisibleIf(nameof(EnableEffects))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float RewardIntensity { get; set; } = 0.75f;

    [ConfigSection("MotionSection")]
    public static bool ReducedMotion { get; set; } = false;

    [ConfigVisibleIf(nameof(ShowFinishMotion))]
    public static bool EffectFollowPointer { get; set; } = true;

    [ConfigVisibleIf(nameof(ShowFinishMotion))]
    [ConfigSlider(0, 0.25, 0.01, Format = "{0:P0}")]
    public static float GridMotion { get; set; } = 0.05f;

    [ConfigVisibleIf(nameof(ShowFinishMotion))]
    [ConfigSlider(0, 1, 0.05, Format = "{0:P0}")]
    public static float FocusedMotion { get; set; } = 1f;

    // Show the game's standard title banner (without the Ancient flame) on
    // non-Ancient full-art cards; keeps full art, depth and finishes.
    [ConfigSection("CardFrameSection")]
    public static bool ClassicTitleBanner { get; set; } = false;

    public static bool CleanArtView { get; set; } = true;

    // Pixels the resting hand rises in combat; 0 keeps the game's layout.
    [ConfigSection("HandLayoutSection")]
    [ConfigSlider(0, HandLayout.MaxRaise, 10, Format = "{0:F0} px")]
    public static int HandRaise { get; set; } = 0;

    // Advanced: built by hand in a section that starts collapsed (SetupConfigUI).

    // Decode card art off the main thread; the native portrait shows until it is ready.
    [ConfigHideInUI]
    public static bool BackgroundTextureLoading { get; set; } = true;

    // Use verified DDS variants. Turning this off prefers original PNGs where a
    // package still ships them; release packages carry only the DDS copy.
    [ConfigHideInUI]
    public static bool GpuCompressedTextures { get; set; } = true;

    // F8 records the hovered card and current visual settings for local QA.
    [ConfigHideInUI]
    public static bool EnableCardReports { get; set; } = true;

    internal static readonly string[] AdvancedSettings =
        { nameof(BackgroundTextureLoading), nameof(GpuCompressedTextures), nameof(EnableCardReports) };

    private static bool ShowSingleFinish() => EnableEffects && FinishAssignment == FinishAssignment.SingleFinish;
    private static bool ShowUpgradeFinish() => EnableEffects && FinishAssignment == FinishAssignment.RarityShowcase;

    private static bool ShowFinishSeed() => EnableEffects
        && FinishAssignment is FinishAssignment.StableRandom or FinishAssignment.ExperimentalMix;

    private static bool ShowRareFirst() => EnableEffects && FinishAssignment == FinishAssignment.PackDefault;

    private static bool ShowFinishMotion() => EnableEffects && !ReducedMotion;

    private static string _parsedDisabledPacks = "";
    private static HashSet<string> _disabledPackIds = new(StringComparer.Ordinal);

    internal static ISet<string> DisabledPackIds()
    {
        string current = DisabledPacks ?? "";
        if (!ReferenceEquals(current, _parsedDisabledPacks))
        {
            _disabledPackIds = ParsePackIds(current);
            _parsedDisabledPacks = current;
        }

        return _disabledPackIds;
    }

    internal static HashSet<string> ParsePackIds(string? list)
    {
        return new HashSet<string>(
            (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(PackDiscovery.IsValidPackId),
            StringComparer.Ordinal);
    }

    internal static ISet<string> EffectiveDisabledPackIds(IEnumerable<DiscoveredPack> packs)
        => EnableFullArt ? DisabledPackIds() : packs.Select(pack => pack.Id).ToHashSet(StringComparer.Ordinal);

    internal static string FormatPackIds(IEnumerable<string> ids)
        => string.Join(",", ids.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal));

    internal static void SetPackEnabled(string packId, bool enabled)
    {
        var ids = new HashSet<string>(DisabledPackIds(), StringComparer.Ordinal);
        if (enabled ? ids.Remove(packId) : ids.Add(packId))
        {
            DisabledPacks = FormatPackIds(ids);
        }
    }

    private static string _parsedDisabledCards = "";
    private static HashSet<string> _disabledCardModels = new(StringComparer.OrdinalIgnoreCase);

    internal static ISet<string> DisabledCardModels()
    {
        string current = DisabledCards ?? "";
        if (!ReferenceEquals(current, _parsedDisabledCards))
        {
            _disabledCardModels = new HashSet<string>(
                current.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);
            _parsedDisabledCards = current;
        }

        return _disabledCardModels;
    }

    internal static string FormatCardModels(IEnumerable<string> models)
        => string.Join(",", models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(model => model, StringComparer.Ordinal));

    internal static void SetCardEnabled(string runtimeModel, bool enabled)
    {
        var models = new HashSet<string>(DisabledCardModels(), StringComparer.OrdinalIgnoreCase);
        if (enabled ? models.Remove(runtimeModel) : models.Add(runtimeModel))
        {
            DisabledCards = FormatCardModels(models);
        }
    }

    public override void SetupConfigUI(Control optionContainer)
    {
        // Labels and hover tips come from the game's settings_ui table, in the
        // page's language.
        _page = optionContainer;
        SettingsText.Install();
        AddLanguageSwitch(optionContainer);
        AddVersionLine(optionContainer);
        optionContainer.AddChild(GenerateOptionFromProperty(typeof(FullArtModConfig).GetProperty(nameof(EnableFullArt))!));
        try
        {
            AddPackSection(optionContainer);
        }
        catch (Exception ex)
        {
            // The rest of the page still works without the pack switches.
            GD.PushWarning($"[FullArtSpire] Could not add the pack switches: {ex}");
        }
        try
        {
            AddCardSection(optionContainer);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[FullArtSpire] Could not add the card switches: {ex}");
        }

        GenerateOptionsForAllProperties(optionContainer);
        AddAdvancedSection(optionContainer);
        AddRestoreDefaultsButton(optionContainer);
        SetupFocusNeighbors(optionContainer);
        ClearTipsOfHiddenRows(optionContainer);
        SettingsText.ApplyPageFont(optionContainer);
        // Again next frame, for rows BaseLib or the game add deferred.
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(optionContainer)) SettingsText.ApplyPageFont(optionContainer);
        }).CallDeferred();
    }

    // BaseLib's rows follow the pointer only while visible. Collapsing a group
    // slides its rows under the pointer and then hides them, which would leave
    // the last one's tip on screen, over the rows below, until the page closes.
    private static void ClearTipsOfHiddenRows(Node node)
    {
        if (node is BaseLib.Config.UI.NConfigOptionRow row)
        {
            row.VisibilityChanged += () =>
            {
                if (!row.IsVisibleInTree()) MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.Remove(row);
            };
            return;
        }
        foreach (Node child in node.GetChildren()) ClearTipsOfHiddenRows(child);
    }

    // English / 简体中文 at the top, so nobody has to read the other language to
    // find it. A change re-labels the page at once by having BaseLib rebuild it.
    private void AddLanguageSwitch(Control optionContainer)
    {
        optionContainer.AddChild(GenerateOptionFromProperty(typeof(FullArtModConfig).GetProperty(nameof(SettingsLanguage))!));
        string shown = SettingsText.Language;
        bool rebuildQueued = false;
        EventHandler update = (_, _) =>
        {
            if (SettingsText.Language == shown || !GodotObject.IsInstanceValid(optionContainer)) return;
            shown = SettingsText.Language;
            // Hover tips (pack tips included) read the table when shown, so they
            // switch even if the page cannot be rebuilt.
            SettingsText.Install();
            if (rebuildQueued) return;
            rebuildQueued = true;
            Callable.From(() =>
            {
                rebuildQueued = false;
                RebuildPage(optionContainer);
            }).CallDeferred();
        };
        ConfigChanged += update;
        optionContainer.TreeExiting += () => ConfigChanged -= update;
    }

    // The page built last, for putting focus back after a rebuild.
    private Control? _page;

    private void FocusPage()
    {
        try
        {
            if (_page is { } page && GodotObject.IsInstanceValid(page) && page.IsInsideTree())
                page.FindFirstFocusable()?.TryGrabFocus();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"{ModIdentity.LogPrefix} Could not focus the rebuilt page: {ex.Message}");
        }
    }

    private static readonly System.Reflection.MethodInfo? LoadModConfigMethod = typeof(BaseLib.Config.UI.NModConfigSubmenu)
        .GetMethod("LoadModConfig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new[] { typeof(ModConfig) }, null);

    // BaseLib builds the page in its private LoadModConfig, which saves this
    // config, frees the old rows and calls SetupConfigUI again. Without it the
    // labels switch the next time the page opens.
    private void RebuildPage(Control optionContainer)
    {
        try
        {
            // A page already being replaced (another mod picked, the menu closed) stays so.
            if (!GodotObject.IsInstanceValid(optionContainer) || !optionContainer.IsInsideTree()
                || optionContainer.IsQueuedForDeletion()) return;
            for (Node? node = optionContainer.GetParent(); node is not null; node = node.GetParent())
            {
                if (node is not BaseLib.Config.UI.NModConfigSubmenu submenu) continue;
                if (LoadModConfigMethod is null)
                {
                    GD.PushWarning($"{ModIdentity.LogPrefix} This BaseLib cannot rebuild the page; the new language shows when it is reopened.");
                    return;
                }
                LoadModConfigMethod.Invoke(submenu, new object[] { this });
                // BaseLib focuses a page only after a click in its mod list. Put a
                // controller or keyboard player back on the language row.
                Callable.From(FocusPage).CallDeferred();
                return;
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"{ModIdentity.LogPrefix} Could not re-label the page; reopen it to see the new language: {ex.InnerException?.Message ?? ex.Message}");
        }
    }

    private void AddVersionLine(Control optionContainer)
    {
        var label = ConfigureNoteLabel(CreateRawLabelControl(VersionLine(), 24));
        label.Name = "VersionLine";
        // The card count follows the pack switches while the page is open.
        EventHandler update = (_, _) =>
        {
            if (GodotObject.IsInstanceValid(label)) label.Text = VersionLine();
        };
        ConfigChanged += update;
        label.TreeExiting += () => ConfigChanged -= update;
        optionContainer.AddChild(label);
    }

    // BaseLib's CreateRawLabelControl leaves FitContent off and CustomMinimumSize
    // at zero, so standalone labels in a VBoxContainer collapse to 0 px tall.
    private static T ConfigureNoteLabel<T>(T label) where T : RichTextLabel
    {
        label.FitContent = true;
        label.CustomMinimumSize = new Vector2(0f, 36f);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    internal static string VersionLine()
    {
        int packs = EnableFullArt ? FullArtPackRegistry.Packs.Count(pack => pack.SkipReason is null && !DisabledPackIds().Contains(pack.Id)) : 0;
        return SettingsText.VersionLine(ModVersion.Current, FullArtPackRegistry.ActiveCardCount, packs);
    }

    private void AddPackSection(Control optionContainer)
    {
        DiscoveredPack[] packs = FullArtPackRegistry.Packs
            .Where(pack => pack.SkipReason is null)
            .OrderBy(pack => pack.Source)
            .ThenBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (packs.Length == 0)
        {
            return;
        }

        var section = CreateCollapsibleSection(SettingsText.PacksSection);
        optionContainer.AddChild(section);
        Control content = section.ContentContainer;
        content.AddChild(ConfigureNoteLabel(CreateRawLabelControl(SettingsText.PacksIntro, 24)));
        for (int i = 0; i < packs.Length; i++)
        {
            if (i > 0)
            {
                content.AddChild(CreateDividerControl());
            }

            var property = new PackToggleProperty(packs[i].Id);
            AddPackRow(content, property, packs[i]);
        }
    }

    private void AddPackRow(Control container, PackToggleProperty property, DiscoveredPack pack)
    {
        var tickbox = CreateRawTickboxControl(property);
        string label = SettingsText.PackLabel(pack).Replace("[", "[lb]");
        var row = new BaseLib.Config.UI.NConfigOptionRow(ModPrefix, property.Name, CreateRawLabelControl(label, 28), tickbox);
        tickbox.ClearFocusNeighbors();
        try
        {
            var (title, description) = SettingsText.AddPackTip(ModPrefix, pack);
            row.AddCustomHoverTip(title, description);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[FullArtSpire] No hover tip for pack {pack.Id}: {ex.Message}");
        }
        container.AddChild(row);
    }

    // One switch per card, in a collapsed list per pack. A list is built when it
    // is first opened: all 700-odd rows at once would make the page slow to open.
    private void AddCardSection(Control optionContainer)
    {
        CardList[] lists = CardLists(FullArtPackRegistry.Packs, DisabledPackIds());
        if (lists.Length == 0) return;

        var section = CreateCollapsibleSection(SettingsText.CardsSection, collapsedByDefault: true);
        optionContainer.AddChild(section);
        section.ContentContainer.AddChild(ConfigureNoteLabel(CreateRawLabelControl(SettingsText.CardsIntro, 24)));
        foreach (CardList list in lists)
        {
            string title = SettingsText.CardListLabel(list.Pack, list.Cards.Count).Replace("[", "[lb]");
            var packSection = CreateCollapsibleSection(title, collapsedByDefault: true);
            section.ContentContainer.AddChild(packSection);
            bool filled = false;
            packSection.OnToggled += expanded =>
            {
                if (!expanded || filled) return;
                filled = true;
                try
                {
                    AddCardRows(packSection.ContentContainer, list.Cards);
                    SettingsText.ApplyPageFont(packSection.ContentContainer);
                    SetupFocusNeighbors(optionContainer);
                }
                catch (Exception ex)
                {
                    GD.PushWarning($"[FullArtSpire] Could not list the cards of {list.Pack.Id}: {ex}");
                }
            };
        }
    }

    internal sealed record CardList(DiscoveredPack Pack, IReadOnlyList<FullArtCardEntry> Cards);

    // Every card with full art once, under the pack that supplies its art (packs
    // switched off supply none, so they come last). The switch covers the card in
    // every pack.
    internal static CardList[] CardLists(IEnumerable<DiscoveredPack> packs, ISet<string> disabledPacks)
    {
        DiscoveredPack[] usable = packs.Where(pack => pack.SkipReason is null).ToArray();
        var suppliers = new Dictionary<string, FullArtCardEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (DiscoveredPack pack in PackDiscovery.ApplicationOrder(usable).OrderBy(pack => !disabledPacks.Contains(pack.Id)))
            foreach (FullArtCardEntry card in pack.Cards) suppliers[card.RuntimeModel] = card;
        return usable
            .OrderBy(pack => pack.Source)
            .ThenBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase)
            .Select(pack => new CardList(pack, pack.Cards
                .Where(card => !card.PreserveOriginalLayout && ReferenceEquals(suppliers[card.RuntimeModel], card)).ToArray()))
            .Where(list => list.Cards.Count > 0)
            .ToArray();
    }

    private void AddCardRows(Control container, IReadOnlyList<FullArtCardEntry> cards)
    {
        IReadOnlyDictionary<string, string> titles = GameCardTitles();
        var named = cards
            .Select(card => (Card: card, Name: titles.TryGetValue(card.RuntimeModel, out string? title)
                ? title : SettingsText.CardName(card)))
            .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var (card, name) in named)
        {
            var property = new CardToggleProperty(card.RuntimeModel);
            var tickbox = CreateRawTickboxControl(property);
            container.AddChild(new BaseLib.Config.UI.NConfigOptionRow(ModPrefix, property.Name,
                CreateRawLabelControl(name.Replace("[", "[lb]"), 28), tickbox));
            tickbox.ClearFocusNeighbors();
        }
    }

    // Card names as the game shows them, in its language.
    private static IReadOnlyDictionary<string, string> GameCardTitles()
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (MegaCrit.Sts2.Core.Models.CardModel card in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
            {
                try
                {
                    if (card.GetType().FullName is { } model && card.Title is { Length: > 0 } title) titles[model] = title;
                }
                catch
                {
                    // One card without a title keeps its name from the pack.
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[FullArtSpire] Game card names unavailable; the list uses the packs' names: {ex.Message}");
        }
        return titles;
    }

    // Rarely needed switches, in a group that starts collapsed.
    private void AddAdvancedSection(Control optionContainer)
    {
        var section = CreateCollapsibleSection(SettingsText.AdvancedSection, collapsedByDefault: true);
        optionContainer.AddChild(section);
        Control content = section.ContentContainer;
        for (int i = 0; i < AdvancedSettings.Length; i++)
        {
            if (i > 0)
            {
                content.AddChild(CreateDividerControl());
            }

            content.AddChild(GenerateOptionFromProperty(typeof(FullArtModConfig).GetProperty(AdvancedSettings[i])!));
        }
    }
}
