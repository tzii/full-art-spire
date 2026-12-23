using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;

namespace FullArtSpire;

// Mods start before the game loads its text, so the Install in MainFile finds
// no table yet. This puts the text in place as soon as the table exists, before
// BaseLib lists the mod (which otherwise falls back to the name "FullArtSpire").
[HarmonyPatch(typeof(LocManager), nameof(LocManager.Initialize))]
internal static class LocManagerReadyPatch
{
    private static void Postfix() => SettingsText.Install();
}

// Which language the settings page (and the Clean Art toggle) uses. Auto follows
// the game: Chinese when the game is in Simplified or Traditional Chinese.
public enum SettingsLanguage { Auto, English, SimplifiedChinese }

// Text for the settings page, in English and Simplified Chinese. BaseLib reads
// labels, group titles, dropdown entries and hover tips from the game's
// settings_ui table, which mods normally fill from a .pck. This mod ships none,
// so the entries for the chosen language are merged into the loaded table
// instead: once the game has loaded its text (mods start before it does), again
// whenever it reloads it (a language change), and when the player switches the
// page's language. SmartFormat reads these strings: no braces.
// Chinese terms follow the game's own zhs text (先古, 初始, 罕见, 衍生, 百科大全,
// 查看升级, 抽牌堆, 弃牌堆, 模组) and the Chinese Workshop page.
internal static class SettingsText
{
    internal const string Prefix = "FULLARTSPIRE-";
    internal const string PacksSection = "PacksSection";
    internal const string CardsSection = "CardsSection";
    internal const string AdvancedSection = "AdvancedSection";
    internal const string English = "eng";
    internal const string Chinese = "zhs";

    // Pack switches with a hover tip, by tip key; their text is built in the
    // page's language whenever it is merged.
    private static readonly Dictionary<string, DiscoveredPack> PackTips = new(StringComparer.Ordinal);
    private static bool _subscribed;

    internal static readonly IReadOnlyDictionary<string, string> Entries = Build(chinese: false);
    internal static readonly IReadOnlyDictionary<string, string> ChineseEntries = Build(chinese: true);

    // Built-in packs are named after their pool; these are the game's own
    // Chinese names for the characters and card types.
    private static readonly IReadOnlyDictionary<string, string> ChinesePoolNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["colorless"] = "无色", ["curse"] = "诅咒", ["defect"] = "故障机器人", ["event"] = "事件",
        ["fool"] = "愚者", ["ironclad"] = "铁甲战士", ["necrobinder"] = "亡灵契约师", ["quest"] = "任务",
        ["regent"] = "储君", ["silent"] = "静默猎手", ["status"] = "状态", ["token"] = "衍生",
    };

    // The language the page shows now: eng or zhs.
    internal static string Language => Resolve(FullArtModConfig.SettingsLanguage, GameLanguage());

    internal static bool IsChinese => Language == Chinese;

    internal static string Resolve(SettingsLanguage choice, string? gameLanguage) => choice switch
    {
        SettingsLanguage.English => English,
        SettingsLanguage.SimplifiedChinese => Chinese,
        _ => gameLanguage is "zhs" or "zht" ? Chinese : English,
    };

    internal static IReadOnlyDictionary<string, string> EntriesFor(string language)
        => language == Chinese ? ChineseEntries : Entries;

    private static string? GameLanguage()
    {
        try
        {
            return LocManager.Instance?.Language;
        }
        catch
        {
            return null;
        }
    }

    private static string L(string english, string chinese) => IsChinese ? chinese : english;

    private static Dictionary<string, string> Build(bool chinese)
    {
        string L(string english, string zh) => chinese ? zh : english;
        var e = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // One title in both languages: BaseLib builds its mod list once and finds
            // the highlighted entry by this text, so it must not change on a switch.
            ["FULLARTSPIRE.mod_title"] = ModIdentity.DisplayName,
        };

        void Section(string name, string title) => e[Key(name) + ".title"] = title;
        void Option(string property, string title, string tip)
        {
            e[Key(property) + ".title"] = title;
            e[Key(property) + ".hover.desc"] = tip;
        }

        Section(PacksSection, L("Card packs", "卡包"));
        Section(CardsSection, L("Individual cards", "单卡开关"));
        Section("DepthSection", L("Depth", "景深"));
        Section("FinishesSection", L("Finishes", "卡面特效"));
        Section("FinishStrengthSection", L("Finish strength by screen", "各界面特效强度"));
        Section("MotionSection", L("Motion", "动态效果"));
        Section("CardFrameSection", L("Card frame", "卡牌边框"));
        Section("HandLayoutSection", L("Hand layout", "手牌布局"));
        Section(AdvancedSection, L("Advanced", "高级"));

        // Both languages on every row, so a player who reads only one finds it.
        Option(nameof(FullArtModConfig.SettingsLanguage), "Language · 语言",
            "The language of this page and of the Clean Art toggle. Game language follows the game: Chinese when the "
            + "game is in Chinese, English otherwise.\n"
            + "本页面和“纯净卡图”开关使用的语言。“跟随游戏”：游戏为中文时显示中文，否则显示英文。");

        Option(nameof(FullArtModConfig.EnableFullArt), L("Enable full art", "启用全图卡面"),
            L("Switch all full-art cards off or on at once. Your individual pack choices are remembered. Changes apply right away.",
                "一键关闭或开启全部全图卡面，各卡包的单独选择会保留。改动立即生效。"));

        Option(nameof(FullArtModConfig.EnableLayeredCards), L("Depth layers", "分层景深"),
            L("Cards with a depth layer show the character in front of a separate background, which shifts as you move "
                + "the pointer over the card.\nOff: every card shows its full art flat.",
                "有景深图层的卡牌会把角色放在单独的背景前方，鼠标指针在卡牌上移动时，背景会随之移动。\n关闭：所有卡牌都显示平面全图。"));
        Option(nameof(FullArtModConfig.LayerDepth), L("Background depth", "背景景深"),
            L("How far the background shifts behind the character as the pointer moves. 0% keeps it still.",
                "指针移动时，角色后方背景的移动幅度。0% 时背景保持不动。"));
        Option(nameof(FullArtModConfig.PortraitParallax), L("Character follows pointer", "角色跟随指针"),
            L("How far the character itself follows the pointer. 0% keeps it in place. Reduced motion turns this off.",
                "角色本身跟随指针移动的幅度。0% 时角色保持不动。开启“减少动态效果”后此项不生效。"));
        Option(nameof(FullArtModConfig.SubjectPop), L("Character pop", "角色立体感"),
            L("A soft shadow, a rim light and a slightly receding background that lift the character off the card. "
                + "0% shows the art as painted.",
                "柔和的阴影、轮廓光和略微后退的背景，让角色从卡面上浮现出来。0% 时按原画显示。"));

        Option(nameof(FullArtModConfig.EnableEffects), L("Card finishes", "卡面特效"),
            L("A sheen over the card art, like a foil trading card.\nOff: no finishes on any card.",
                "卡图上的一层光泽，就像闪卡一样。\n关闭：所有卡牌都不显示特效。"));
        Option(nameof(FullArtModConfig.FinishAssignment), L("Finish style", "特效风格"),
            L("Which finish each card gets:\n"
                + "[b]Rarity showcase[/b]: satin on starters and commons, pearl holo on uncommons, gold foil with glints on "
                + "rares, prismatic on Ancients.\n"
                + "[b]By rarity[/b]: shimmer on commons, foil on uncommons, prismatic on rares.\n"
                + "[b]Pack default[/b]: the finish each pack chose.\n"
                + "[b]Random per card[/b]: one of seven classic finishes, always the same for a card.\n"
                + "[b]Experimental mix[/b]: the same, from eleven newer finishes.\n"
                + "[b]One finish for all[/b]: pick it below.",
                "每张卡使用哪种特效：\n"
                + "[b]稀有度展示[/b]：初始卡和普通卡为缎面，罕见卡为珍珠全息，稀有卡为带闪光的金箔，先古卡为幻彩。\n"
                + "[b]按稀有度[/b]：普通卡为微光，罕见卡为箔面，稀有卡为幻彩。\n"
                + "[b]卡包默认[/b]：使用每个卡包自己选择的特效。\n"
                + "[b]每张卡随机[/b]：从七种经典特效中随机选一种，同一张卡始终相同。\n"
                + "[b]实验混合[/b]：同上，但从十一种较新的特效中选择。\n"
                + "[b]全部统一[/b]：在下方选择。"));
        Option(nameof(FullArtModConfig.SingleFinish), L("Finish for every card", "统一特效"),
            L("The finish every card gets with the style One finish for all.",
                "特效风格为“全部统一”时，每张卡使用的特效。"));
        Option(nameof(FullArtModConfig.UpgradeFinishBoost), L("Upgraded card shine", "升级卡光泽"),
            L("Gives upgraded cards a slightly stronger sheen and glints in Rarity showcase.",
                "在“稀有度展示”中，让升级后的卡牌光泽和闪光略强一些。"));
        Option(nameof(FullArtModConfig.FinishSeed), L("Shuffle number", "随机编号"),
            L("Change this number to deal the random finishes out differently. The same number always gives the same cards "
                + "the same finishes.",
                "改变这个数字，随机特效就会重新分配。同一个数字总会让同一张卡得到同样的特效。"));
        Option(nameof(FullArtModConfig.RareFirstEffects), L("Rare cards only", "仅限稀有卡"),
            L("Some packs ask for their finishes on rare cards only. Off: those finishes show on every rarity.",
                "有些卡包只想在稀有卡上显示特效。关闭：这些特效会显示在所有稀有度的卡牌上。"));
        Option(nameof(FullArtModConfig.LayerSubjectFinishes), L("Finishes on depth cards", "景深卡特效"),
            L("Lets cards with depth layers take a finish, on the character, even where their pack sets none.\n"
                + "Off: those cards show no finish.",
                "让有景深图层的卡牌在角色上显示特效，即使卡包没有设置特效。\n关闭：这些卡牌不显示特效。"));
        Option(nameof(FullArtModConfig.EffectIntensity), L("Overall strength", "整体强度"),
            L("Strength of every finish together. 100% is the designed look.",
                "所有特效的整体强度。100% 为设计效果。"));

        Option(nameof(FullArtModConfig.GridIntensity), L("Card grids", "卡牌列表"),
            L("Finish strength on small cards: your deck, draw and discard piles, the Compendium and other card lists.",
                "小卡牌上的特效强度：牌组、抽牌堆、弃牌堆、百科大全以及其他卡牌列表。"));
        Option(nameof(FullArtModConfig.HandIntensity), L("Hand", "手牌"),
            L("Finish strength on cards resting in your hand.",
                "手牌中静置卡牌的特效强度。"));
        Option(nameof(FullArtModConfig.FocusedIntensity), L("Hovered and inspected", "悬停与检视"),
            L("Finish strength on the card you hover, drag or play, and on cards shown full size.",
                "悬停、拖动或打出的卡牌，以及全尺寸显示的卡牌上的特效强度。"));
        Option(nameof(FullArtModConfig.RewardIntensity), L("Card rewards", "卡牌奖励"),
            L("Finish strength on cards offered as rewards.",
                "作为奖励提供的卡牌上的特效强度。"));

        Option(nameof(FullArtModConfig.ReducedMotion), L("Reduced motion", "减少动态效果"),
            L("Stills the finishes and stops the finishes and the character from following the pointer. "
                + "The background still shifts; set Background depth to 0% to stop that too.",
                "让特效静止，特效和角色也不再跟随指针。背景仍会移动；把“背景景深”设为 0% 可让背景也静止。"));
        Option(nameof(FullArtModConfig.EffectFollowPointer), L("Light follows pointer", "光泽跟随指针"),
            L("The light in a finish moves with the pointer over the card.\nOff: the light stays centred.",
                "特效中的光随指针在卡牌上移动。\n关闭：光保持在中央。"));
        Option(nameof(FullArtModConfig.GridMotion), L("Finish motion in grids", "列表中的特效动态"),
            L("How much finishes move on small cards in grids. Glints on rares and Ancients keep a little movement so "
                + "they still read, unless this is 0%.",
                "列表中小卡牌上特效的动态幅度。稀有卡和先古卡上的闪光会保留少许动态以便看清，除非设为 0%。"));
        Option(nameof(FullArtModConfig.FocusedMotion), L("Finish motion up close", "近看时的特效动态"),
            L("How much finishes move on cards in your hand, in rewards and when hovered or inspected.",
                "手牌、奖励中以及悬停或检视时，卡牌上特效的动态幅度。"));

        Option(nameof(FullArtModConfig.ClassicTitleBanner), L("Classic title banner", "经典标题横幅"),
            L("Uses the game's standard title banner without the flame ornament on top, tinted by each card's real "
                + "rarity. Full art, depth and finishes stay on, and real Ancient cards keep their Ancient banner. "
                + "Changes apply right away.",
                "使用游戏标准的标题横幅，去掉顶部的火焰装饰，并按每张卡的真实稀有度着色。全图、景深和特效保持不变，"
                + "真正的先古卡保留先古横幅。改动立即生效。"));

        Option(nameof(FullArtModConfig.HandRaise), L("Raise hand", "抬高手牌"),
            L("Lifts the cards resting in your hand during combat, so more of their art shows. The card you hover is "
                + "unchanged. Higher values cover more of the battlefield. 0 keeps the game's layout.",
                "战斗中抬高手牌中静置的卡牌，露出更多卡图。悬停的卡牌不受影响。数值越高，挡住的战场越多。0 为游戏原本的布局。"));
        Option(nameof(FullArtModConfig.CleanArtView), L("Clean art view", "纯净查看"),
            L("Adds a Clean Art toggle under inspected full-art cards and lets you hold V to hide the text, costs and frame.",
                "检视全图卡牌时，在“查看升级”旁边添加“纯净卡图”开关，也可以按住 V 键隐藏文字、费用和边框。"));

        Option(nameof(FullArtModConfig.BackgroundTextureLoading), L("Load art in the background", "后台加载卡图"),
            L("Loads card art without pausing the game, so screens full of cards open smoothly. The game's own art shows "
                + "for a moment until the full art is ready.\nOff: art loads at once, which can stutter.",
                "在不暂停游戏的情况下加载卡图，打开满是卡牌的界面时更流畅。全图准备好之前会短暂显示游戏原画。\n"
                + "关闭：立即加载卡图，可能会卡顿。"));
        Option(nameof(FullArtModConfig.GpuCompressedTextures), L("Compressed textures", "压缩纹理"),
            L("Uses the GPU-compressed copies of the art: faster to load and lighter on video memory. Off only matters "
                + "for packs that also ship the original images.",
                "使用经过 GPU 压缩的卡图副本：加载更快，占用显存更少。只有同时附带原始图片的卡包才会受此项关闭的影响。"));
        Option(nameof(FullArtModConfig.EnableCardReports), L("F8 card reports", "F8 卡牌报告"),
            L("Press F8 while pointing at a card to save a report on its art and your settings, to attach to a bug "
                + "report. Reports go to full_art_spire/card-reports.jsonl in the game's user folder.",
                "指针指向卡牌时按 F8，可以保存一份关于该卡卡图和你当前设置的报告，方便附在问题反馈中。"
                + "报告保存在游戏用户文件夹中的 full_art_spire/card-reports.jsonl。"));

        string language = Key(nameof(FullArtModConfig.SettingsLanguage));
        // Each language names itself, so either reader finds theirs in the list.
        e[$"{language}.{SettingsLanguage.Auto}"] = L("Game language", "跟随游戏");
        e[$"{language}.{SettingsLanguage.English}"] = "English";
        e[$"{language}.{SettingsLanguage.SimplifiedChinese}"] = "简体中文";

        string assignment = Key(nameof(FullArtModConfig.FinishAssignment));
        e[$"{assignment}.{FinishAssignment.RarityShowcase}"] = L("Rarity showcase", "稀有度展示");
        e[$"{assignment}.{FinishAssignment.ByRarity}"] = L("By rarity", "按稀有度");
        e[$"{assignment}.{FinishAssignment.PackDefault}"] = L("Pack default", "卡包默认");
        e[$"{assignment}.{FinishAssignment.StableRandom}"] = L("Random per card", "每张卡随机");
        e[$"{assignment}.{FinishAssignment.ExperimentalMix}"] = L("Experimental mix", "实验混合");
        e[$"{assignment}.{FinishAssignment.SingleFinish}"] = L("One finish for all", "全部统一");

        string single = Key(nameof(FullArtModConfig.SingleFinish));
        foreach (TrialFinish finish in Enum.GetValues<TrialFinish>())
            e[$"{single}.{finish}"] = chinese ? ChineseFinishName(finish) : Words(finish.ToString());

        return e;
    }

    private static string ChineseFinishName(TrialFinish finish) => finish switch
    {
        TrialFinish.Shimmer => "微光",
        TrialFinish.Foil => "箔面",
        TrialFinish.Holo => "全息",
        TrialFinish.Prismatic => "幻彩",
        TrialFinish.BrushedSilver => "拉丝银",
        TrialFinish.Ember => "余烬",
        TrialFinish.Frost => "霜冻",
        TrialFinish.DiffractiveFoil => "衍射箔",
        TrialFinish.EtchedFoil => "蚀刻箔",
        TrialFinish.GlitterFoil => "闪粉箔",
        TrialFinish.CrackedIce => "碎冰",
        TrialFinish.OilSlick => "油膜",
        TrialFinish.Pearlescent => "珠光",
        TrialFinish.Embossed => "浮雕",
        TrialFinish.Lenticular => "光栅",
        TrialFinish.Aurora => "极光",
        TrialFinish.Starfield => "星空",
        TrialFinish.Circuit => "电路",
        _ => Words(finish.ToString()),
    };

    // Text the page builds itself rather than reading from the table.
    internal static string PacksIntro => L(
        "Switch a pack off to show the game's own art for its cards. Changes apply right away.",
        "关闭某个卡包后，其中的卡牌会显示游戏原画。改动立即生效。");

    internal static string CardsIntro => L(
        "Switch a single card off to show the game's own look, or the art another mod gives that card. Open a pack to see "
        + "its cards. Changes apply right away.",
        "关闭某张卡牌后，它会显示游戏原本的样子，或其他模组为它提供的卡图。展开卡包即可查看其中的卡牌。改动立即生效。");

    internal static string CardListLabel(DiscoveredPack pack, int cards)
        => L($"{PackLabel(pack)} ({cards})", $"{PackLabel(pack)}（{cards}）");

    // The pack's name for a card the game has no title for.
    internal static string CardName(FullArtCardEntry card)
        => !string.IsNullOrWhiteSpace(card.DisplayName) ? card.DisplayName
            : card.RuntimeModel[(card.RuntimeModel.LastIndexOf('.') + 1)..];

    internal static string CleanArtLabel => L("Clean Art (V)", "纯净卡图 (V)");

    internal static string VersionLine(string version, int cards, int packs) => IsChinese
        ? $"版本 {version} · {packs} 个卡包，{cards} 张全图卡牌"
        : $"Version {version} · {cards} {(cards == 1 ? "card" : "cards")} with full art from {packs} {(packs == 1 ? "pack" : "packs")}";

    internal static string PackLabel(DiscoveredPack pack)
    {
        string name = PackName(pack);
        if (pack.Version.Length != 0) name = $"{name} {pack.Version}";
        return pack.Source switch
        {
            PackSource.Mod => L($"{name} (from {pack.SourceModId})", $"{name}（来自 {pack.SourceModId}）"),
            PackSource.Player => L($"{name} (your pack)", $"{name}（你的卡包）"),
            _ => name,
        };
    }

    // The base game's packs get the game's Chinese names; other packs keep the
    // name their author gave them.
    internal static string PackName(DiscoveredPack pack)
    {
        if (IsChinese && pack.Source is PackSource.Legacy or PackSource.Bundled
            && pack.Id.StartsWith("megacrit.", StringComparison.Ordinal)
            && ChinesePoolNames.TryGetValue(pack.Id["megacrit.".Length..], out string? chinese))
            return chinese;
        return pack.Name;
    }

    internal static string Key(string name) => Prefix + StringHelper.Slugify(name);

    // "BrushedSilver" -> "Brushed silver".
    internal static string Words(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c)) text.Append(' ').Append(char.ToLowerInvariant(c));
            else text.Append(c);
        }
        return text.ToString();
    }

    // Merges the text into the current table and keeps it there across reloads.
    // Safe to call before the game has loaded its text: it then does nothing,
    // and LocManagerReadyPatch calls it again once the table exists.
    internal static void Install()
    {
        try
        {
            if (LocManager.Instance is not { } manager) return;
            Merge(manager);
            if (!_subscribed)
            {
                manager.SubscribeToLocaleChange(() => Merge(LocManager.Instance));
                _subscribed = true;
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"{ModIdentity.LogPrefix} Settings text unavailable; the page shows setting names: {ex.Message}");
        }
    }

    private static void Merge(LocManager? manager)
    {
        if (manager is null) return;
        LocTable table = manager.GetTable("settings_ui");
        table.MergeWith(new Dictionary<string, string>(EntriesFor(Language)));
        lock (PackTips) table.MergeWith(PackTipEntries(PackTips));
    }

    internal static Dictionary<string, string> PackTipEntries(IEnumerable<KeyValuePair<string, DiscoveredPack>> packs)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, pack) in packs)
        {
            entries[key + ".hover.title"] = Safe(PackLabel(pack));
            entries[key + ".hover.desc"] = Safe(PackDescription(pack));
        }
        return entries;
    }

    // A hover tip for one pack switch, in the page's current language; returns
    // the title and description keys.
    internal static (string? Title, string Description) AddPackTip(string modPrefix, DiscoveredPack pack)
    {
        string key = modPrefix + "PACK_" + StringHelper.Slugify(pack.Id.Replace('.', '_'));
        lock (PackTips) PackTips[key] = pack;
        LocManager.Instance?.GetTable("settings_ui").MergeWith(PackTipEntries(new[] { KeyValuePair.Create(key, pack) }));
        return (key + ".hover.title", key + ".hover.desc");
    }

    internal static string PackDescription(DiscoveredPack pack)
    {
        var lines = new List<string>
        {
            IsChinese ? $"{pack.Cards.Count} 张卡牌。" : pack.Cards.Count == 1 ? "1 card." : $"{pack.Cards.Count} cards.",
        };
        if (pack.Source == PackSource.Mod && !string.IsNullOrWhiteSpace(pack.SourceModId))
            lines.Add(L($"Comes with the mod {pack.SourceModId}.", $"随模组 {pack.SourceModId} 提供。"));
        else if (pack.Source == PackSource.Player)
            lines.Add(L("Installed in your own packs folder.", "安装在你自己的卡包文件夹中。"));
        if (pack.Authors.Count > 0)
            lines.Add(L("By ", "作者：") + string.Join(", ", pack.Authors) + L(".", "。"));
        if (!string.IsNullOrWhiteSpace(pack.Credits))
            lines.Add(pack.Credits.Trim());
        return string.Join("\n", lines);
    }

    // Pack text is not ours: keep it from opening BBCode tags or SmartFormat fields.
    internal static string Safe(string text)
        => text.Replace("[", "[lb]").Replace("{", "(").Replace("}", ")");

    // With Chinese chosen while the game itself is in another language, the
    // page's labels and dropdown lists use the game's own Simplified Chinese
    // fonts, as its Chinese menus do. Hover tips (built by the game outside the
    // page) keep the game's font, whose fallback still draws the characters.
    internal static void ApplyPageFont(Node root)
    {
        try
        {
            if (!IsChinese || GameLanguage() == Chinese) return;
            Font? regular = FontManager.GetSubstituteFont(Chinese, FontType.Regular);
            Font? bold = FontManager.GetSubstituteFont(Chinese, FontType.Bold);
            if (regular is null) return;
            ApplyFont(root, regular, bold ?? regular);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"{ModIdentity.LogPrefix} Chinese font unavailable; the page keeps the game's font: {ex.Message}");
        }
    }

    private static void ApplyFont(Node node, Font regular, Font bold)
    {
        switch (node)
        {
            case RichTextLabel rich:
                rich.AddThemeFontOverride("normal_font", regular);
                rich.AddThemeFontOverride("bold_font", bold);
                break;
            case Label label:
                label.AddThemeFontOverride("font", regular);
                break;
        }
        foreach (Node child in node.GetChildren()) ApplyFont(child, regular, bold);
    }
}
