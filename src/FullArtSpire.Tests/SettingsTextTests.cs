using System.Reflection;
using BaseLib.Config;
using BaseLib.Extensions;
using FullArtSpire;

namespace FullArtSpire.Tests;

// The settings page reads every label and hover tip from SettingsText by key.
// A missing entry shows a raw property name in game, so check them here.
internal static class SettingsTextTests
{
    // Saved settings are keyed by these names; renaming one resets it for players.
    private static readonly string[] SavedNames =
    {
        "EnableFullArt", "DisabledPacks", "LegacyPackSelectionImported", "EnableLayeredCards", "LayerDepth", "PortraitParallax",
        "SubjectPop", "EnableEffects", "FinishAssignment", "SingleFinish", "FinishSeed", "RareFirstEffects",
        "LayerSubjectFinishes", "EffectIntensity", "GridIntensity", "HandIntensity", "FocusedIntensity",
        "RewardIntensity", "ReducedMotion", "EffectFollowPointer", "GridMotion", "FocusedMotion",
        "ClassicTitleBanner", "CleanArtView", "UpgradeFinishBoost", "HandRaise", "BackgroundTextureLoading", "GpuCompressedTextures", "EnableCardReports",
        "SettingsLanguage", "DisabledCards",
    };

    internal static void Run()
    {
        Require(typeof(FullArtModConfig).GetPrefix() == SettingsText.Prefix,
            "SettingsText keys use BaseLib's prefix for the config class");
        Require(SettingsText.Entries.ContainsKey("FULLARTSPIRE.mod_title"), "the mod list has a title");

        PropertyInfo[] settings = typeof(FullArtModConfig).GetProperties(BindingFlags.Public | BindingFlags.Static);
        Require(settings.Select(p => p.Name).OrderBy(n => n).SequenceEqual(SavedNames.OrderBy(n => n)),
            "saved setting names are unchanged: " + string.Join(",", settings.Select(p => p.Name)));

        foreach (PropertyInfo property in settings)
        {
            bool hidden = property.GetCustomAttribute<ConfigHideInUI>() is not null;
            if (hidden && property.Name is not nameof(FullArtModConfig.EnableFullArt) and not nameof(FullArtModConfig.SettingsLanguage)
                && !FullArtModConfig.AdvancedSettings.Contains(property.Name)) continue;
            string key = SettingsText.Key(property.Name);
            Require(SettingsText.Entries.ContainsKey(key + ".title"), $"{property.Name} has a label");
            Require(SettingsText.Entries.ContainsKey(key + ".hover.desc"), $"{property.Name} has a hover tip");

            if (property.GetCustomAttribute<ConfigSectionAttribute>() is { } section)
                Require(SettingsText.Entries.ContainsKey(SettingsText.Key(section.Name) + ".title"),
                    $"section {section.Name} has a title");

            if (property.GetCustomAttribute<ConfigVisibleIfAttribute>() is { } visibleIf)
            {
                PropertyInfo? target = typeof(FullArtModConfig).GetProperty(visibleIf.TargetName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo? method = typeof(FullArtModConfig).GetMethod(visibleIf.TargetName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                Require(target?.PropertyType == typeof(bool) || (method?.ReturnType == typeof(bool)
                        && method.GetParameters().Length == 0),
                    $"{property.Name} shows or hides on a bool setting or check");
            }

            if (property.PropertyType.IsEnum)
                foreach (object value in Enum.GetValues(property.PropertyType))
                    Require(SettingsText.Entries.ContainsKey($"{key}.{value}"), $"{property.Name}.{value} has a label");
        }

        foreach (string section in new[] { SettingsText.PacksSection, SettingsText.CardsSection, SettingsText.AdvancedSection })
            Require(SettingsText.Entries.ContainsKey(SettingsText.Key(section) + ".title"), $"{section} has a title");
        foreach (string name in FullArtModConfig.AdvancedSettings)
            Require(typeof(FullArtModConfig).GetProperty(name)?.GetCustomAttribute<ConfigHideInUI>() is not null,
                $"{name} is built only in the Advanced group, not twice");

        foreach (var (key, text) in SettingsText.Entries.Concat(SettingsText.ChineseEntries))
            Require(!text.Contains('{') && !text.Contains('}') && text.Trim().Length > 0
                    && Count(text, "[b]") == Count(text, "[/b]"),
                $"{key} is plain text SmartFormat can read, with balanced bold tags");
        LanguageTests();

        Require(SettingsText.Words("BrushedSilver") == "Brushed silver", "finish names read as words");
        Require(SettingsText.Safe("[b]{x}[/b]") == "[lb]b](x)[lb]/b]", "pack text cannot open tags or fields");

        var pack = new DiscoveredPack
        {
            Id = "a.pack", Name = "A", Source = PackSource.Mod, SourceModId = "other_mod", Root = "r", ManifestPath = "m",
            Authors = new[] { "someone" }, Credits = "Art (c) Mega Crit.",
        };
        string description = SettingsText.PackDescription(pack);
        Require(description == "0 cards.\nComes with the mod other_mod.\nBy someone.\nArt (c) Mega Crit.",
            "pack hover tip: " + description);
        Console.WriteLine("Settings page labels, hover tips, groups and saved names tests passed");
    }

    private static void LanguageTests()
    {
        Require(SettingsText.ChineseEntries.Keys.OrderBy(k => k, StringComparer.Ordinal)
                .SequenceEqual(SettingsText.Entries.Keys.OrderBy(k => k, StringComparer.Ordinal)),
            "English and Chinese have the same entries, so switching replaces every label");
        string languageKey = SettingsText.Key(nameof(FullArtModConfig.SettingsLanguage));
        const string titleKey = "FULLARTSPIRE.mod_title";
        Require(SettingsText.ChineseEntries[titleKey] == SettingsText.Entries[titleKey],
            "the mod title stays the same, as BaseLib's mod list matches its highlighted entry by title");
        foreach (var (key, text) in SettingsText.ChineseEntries)
            Require(key == $"{languageKey}.{SettingsLanguage.English}" || key == titleKey
                    || text.Any(c => c >= '\u4e00' && c <= '\u9fff'),
                $"{key} is translated: {text}");
        foreach (var (key, text) in SettingsText.Entries)
            Require(key.StartsWith(languageKey, StringComparison.Ordinal) || !text.Any(c => c >= '\u4e00' && c <= '\u9fff'),
                $"{key} has no Chinese in the English text");
        foreach (string suffix in new[] { ".title", ".hover.desc" })
            Require(SettingsText.Entries[languageKey + suffix] == SettingsText.ChineseEntries[languageKey + suffix]
                    && SettingsText.Entries[languageKey + suffix].Contains("语言"),
                "the language switch reads the same, in both languages, whichever is shown");
        Require(SettingsText.Entries[$"{languageKey}.{SettingsLanguage.Auto}"] == "Game language"
                && SettingsText.ChineseEntries[$"{languageKey}.{SettingsLanguage.Auto}"] == "跟随游戏",
            "the game-language choice is short and in the page's language, so it fits the dropdown");
        foreach (var entries in new[] { SettingsText.Entries, SettingsText.ChineseEntries })
            Require(entries[$"{languageKey}.{SettingsLanguage.English}"] == "English"
                    && entries[$"{languageKey}.{SettingsLanguage.SimplifiedChinese}"] == "简体中文",
                "each language is listed under its own name on both pages");
        Require(typeof(FullArtModConfig).GetProperty(nameof(FullArtModConfig.SettingsLanguage))!
                .GetCustomAttribute<ConfigIgnoreRestoreDefaultsAttribute>() is not null,
            "Restore defaults keeps the page language");

        Require(SettingsText.Resolve(SettingsLanguage.Auto, "zhs") == SettingsText.Chinese, "Auto follows a Chinese game");
        Require(SettingsText.Resolve(SettingsLanguage.Auto, "zht") == SettingsText.Chinese, "Auto shows Chinese for Traditional Chinese too");
        Require(SettingsText.Resolve(SettingsLanguage.Auto, "eng") == SettingsText.English, "Auto follows an English game");
        Require(SettingsText.Resolve(SettingsLanguage.Auto, null) == SettingsText.English, "Auto is English before the game loads its text");
        Require(SettingsText.Resolve(SettingsLanguage.English, "zhs") == SettingsText.English, "English can be chosen in a Chinese game");
        Require(SettingsText.Resolve(SettingsLanguage.SimplifiedChinese, "deu") == SettingsText.Chinese, "Chinese can be chosen in any game");

        var bundled = new DiscoveredPack
        {
            Id = "megacrit.ironclad", Name = "Ironclad", Source = PackSource.Legacy, Root = "r", ManifestPath = "m",
        };
        var player = new DiscoveredPack
        {
            Id = "me.extra", Name = "Extra", Version = "2", Source = PackSource.Player, Root = "r", ManifestPath = "m",
            Authors = new[] { "me" },
        };
        var shadow = new DiscoveredPack
        {
            Id = "megacrit.ironclad", Name = "Not Ironclad", Source = PackSource.Mod, SourceModId = "other", Root = "r", ManifestPath = "m",
        };
        SettingsLanguage saved = FullArtModConfig.SettingsLanguage;
        try
        {
            FullArtModConfig.SettingsLanguage = SettingsLanguage.English;
            Require(SettingsText.VersionLine("1.1.0", 719, 12) == "Version 1.1.0 · 719 cards with full art from 12 packs",
                "English version line");
            Require(SettingsText.VersionLine("1.1.0", 1, 1) == "Version 1.1.0 · 1 card with full art from 1 pack",
                "English version line, one pack");
            Require(SettingsText.PackLabel(bundled) == "Ironclad" && SettingsText.PackLabel(player) == "Extra 2 (your pack)",
                "English pack labels");
            Require(SettingsText.CleanArtLabel == "Clean Art (V)", "English Clean Art label");
            Require(SettingsText.CardListLabel(bundled, 90) == "Ironclad (90)", "English card list label");
            Require(SettingsText.CardName(new FullArtCardEntry { RuntimeModel = "Some.Mod.Cards.Zap" }) == "Zap"
                    && SettingsText.CardName(new FullArtCardEntry { RuntimeModel = "Some.Zap", DisplayName = "Zap!" }) == "Zap!",
                "a card without a game title is listed by its pack name, then its type name");
            var tips = new[] { KeyValuePair.Create("T", player with { Name = "Ext[ra] {x}" }) };
            Require(SettingsText.PackTipEntries(tips)["T.hover.title"] == "Ext[lb]ra] (x) 2 (your pack)",
                "pack tips cannot open BBCode tags or SmartFormat fields");

            FullArtModConfig.SettingsLanguage = SettingsLanguage.SimplifiedChinese;
            Require(SettingsText.VersionLine("1.1.0", 719, 12) == "版本 1.1.0 · 12 个卡包，719 张全图卡牌", "Chinese version line");
            Require(SettingsText.PackLabel(bundled) == "铁甲战士", "base-game packs use the game's Chinese names");
            Require(SettingsText.PackLabel(player) == "Extra 2（你的卡包）", "other packs keep their own names");
            Require(SettingsText.PackLabel(shadow) == "Not Ironclad（来自 other）", "only this mod's own packs are renamed");
            Require(SettingsText.PackDescription(player) == "0 张卡牌。\n安装在你自己的卡包文件夹中。\n作者：me。",
                "Chinese pack hover tip: " + SettingsText.PackDescription(player));
            Require(SettingsText.CleanArtLabel == "纯净卡图 (V)", "Chinese Clean Art label");
            Require(SettingsText.CardListLabel(bundled, 90) == "铁甲战士（90）", "Chinese card list label");
            var chineseTips = SettingsText.PackTipEntries(new[] { KeyValuePair.Create("T", bundled), KeyValuePair.Create("U", player) });
            Require(chineseTips["T.hover.title"] == "铁甲战士" && chineseTips["U.hover.title"] == "Extra 2（你的卡包）"
                    && chineseTips["U.hover.desc"] == SettingsText.PackDescription(player),
                "pack tips are rebuilt in the page's language");
            foreach (string pool in new[] { "colorless", "curse", "defect", "event", "fool", "ironclad", "necrobinder",
                         "quest", "regent", "silent", "status", "token" })
                Require(SettingsText.PackName(bundled with { Id = "megacrit." + pool }).Any(c => c >= '\u4e00' && c <= '\u9fff'),
                    $"base-game pack {pool} has a Chinese name");
        }
        finally
        {
            FullArtModConfig.SettingsLanguage = saved;
        }
    }

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
