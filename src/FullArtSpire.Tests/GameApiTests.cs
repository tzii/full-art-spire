using System.Reflection;
using System.Security.Cryptography;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

internal static class GameApiTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Run()
    {
        // Compilation cannot catch renamed private portrait fields or ambiguous
        // name-only Harmony targets. Inspect the actual referenced game assembly
        // without creating Godot nodes or touching the user's installation/saves.
        foreach (string fieldName in new[] { "_portrait", "_ancientPortrait" })
        {
            FieldInfo? field = typeof(NCard).GetField(fieldName, Instance);
            Require(field is not null && typeof(TextureRect).IsAssignableFrom(field.FieldType),
                $"NCard.{fieldName} must remain a TextureRect portrait field");
        }

        MethodInfo update = UniqueMethod(typeof(NCard), "UpdateVisuals");
        Require(update.GetParameters().Any(p => p.Name == "pileType" && p.ParameterType == typeof(PileType)),
            "NCard.UpdateVisuals must expose pileType for the Harmony postfix");
        Require(update.GetParameters().Any(p => p.Name == "previewMode" && p.ParameterType == typeof(CardPreviewMode)),
            "NCard.UpdateVisuals must expose previewMode for the Harmony postfix");
        foreach (string name in new[] { "_EnterTree", "Reload", "OnFreedToPool" })
            UniqueMethod(typeof(NCard), name);
        // LiveCardRefresh invokes Reload() itself when pack switches change.
        Require(UniqueMethod(typeof(NCard), "Reload").GetParameters().Length == 0,
            "NCard.Reload must stay parameterless for live pack switching");

        Require(typeof(CardModel).GetProperty("Rarity", Instance)?.GetMethod is { ReturnType: var rarity }
            && rarity == typeof(CardRarity), "CardModel.Rarity must remain a CardRarity getter");
        Require(typeof(CardModel).GetProperty("Type", Instance)?.GetMethod is { ReturnType: var cardType }
            && cardType == typeof(CardType), "CardModel.Type must remain a CardType getter");
        Require(typeof(CardModel).GetProperty("AncientTextBg", Instance)?.GetMethod is { ReturnType: var ancientTextBg }
            && typeof(Texture2D).IsAssignableFrom(ancientTextBg),
            "CardModel.AncientTextBg must remain a Texture2D getter");
        Require(ImageHelper.GetImagePath("atlases/compressed_atlas.sprites/ancient_text_bg_skill.tres")
            == "res://images/atlases/compressed_atlas.sprites/ancient_text_bg_skill.tres",
            "ImageHelper.GetImagePath must keep resolving res://images/ paths");
        Require(typeof(NCardLibraryGrid).GetMethod("FilterCards", Instance, new[] { typeof(Func<CardModel, bool>) }) is not null,
            "NCardLibraryGrid.FilterCards(predicate) Harmony target must exist");
        Require(typeof(NCardLibraryGrid).GetMethod("FilterCards", Instance,
            new[] { typeof(Func<CardModel, bool>), typeof(List<SortingOrders>) }) is not null,
            "NCardLibraryGrid.FilterCards(predicate, sorting) Harmony target must exist");

        // ClassicBannerPatch swaps the Ancient top banner for the standard banner.
        Require(typeof(NCard).GetField("_ancientBanner", Instance)?.FieldType is { } ancientBannerType
            && typeof(Control).IsAssignableFrom(ancientBannerType),
            "NCard._ancientBanner must remain a Control field for classic banner switching");
        Require(typeof(NCard).GetField("_banner", Instance)?.FieldType is { } bannerType
            && typeof(TextureRect).IsAssignableFrom(bannerType),
            "NCard._banner must remain a TextureRect field for classic banner switching");
        Require(typeof(NCard).GetField("_typePlaque", Instance)?.FieldType is { } typePlaqueType
            && typeof(NinePatchRect).IsAssignableFrom(typePlaqueType),
            "NCard._typePlaque must remain a NinePatchRect field for classic banner tinting");
        Require(typeof(CardModel).GetProperty("BannerTexture", Instance)?.GetMethod is { ReturnType: var bannerTex }
            && typeof(Texture2D).IsAssignableFrom(bannerTex),
            "CardModel.BannerTexture must remain a Texture2D getter");
        Require(typeof(CardModel).GetProperty("BannerMaterial", Instance)?.GetMethod is { ReturnType: var bannerMat }
            && typeof(Material).IsAssignableFrom(bannerMat),
            "CardModel.BannerMaterial must remain a Material getter");

        // FullArtLayout puts the Ancient layout back on a card showing the standard frame.
        foreach (string part in FullArtSpire.FullArtLayout.StandardParts.Concat(FullArtSpire.FullArtLayout.AncientParts))
            Require(typeof(NCard).GetField(part, Instance)?.FieldType is { } partType && typeof(CanvasItem).IsAssignableFrom(partType),
                $"NCard.{part} must remain a CanvasItem field for layout repair");
        Require(typeof(NCard).GetField("_portraitCanvasGroup", Instance)?.FieldType is { } groupType
            && typeof(CanvasGroup).IsAssignableFrom(groupType),
            "NCard._portraitCanvasGroup must remain a CanvasGroup field for layout repair");
        // The inspect screen swaps in the large portrait after our patches ran.
        Require(FullArtSpire.InspectPortraitPatch.Target()?.GetParameters() is { Length: 1 } portraitArgs
            && portraitArgs[0].ParameterType == typeof(Texture2D),
            "NCard.SetPortraitTexture(Texture2D) must remain for keeping full art on inspected Ancient cards");

        // HandLayout raises every resting slot through this one table lookup.
        Require(typeof(HandPosHelper).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Count(m => m.Name == "GetPosition") == 1,
            "HandPosHelper.GetPosition static Harmony target must remain unambiguous");
        Require(typeof(HandPosHelper).GetMethod("GetPosition", BindingFlags.Public | BindingFlags.Static,
                new[] { typeof(int), typeof(int) })?.ReturnType == typeof(Vector2),
            "HandPosHelper.GetPosition(int, int) must remain a static Vector2 lookup");
        Require(UniqueMethod(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand), "RefreshLayout").GetParameters().Length == 0,
            "NPlayerHand.RefreshLayout must stay parameterless for live hand raising");
        Require(FullArtSpire.HandLayout.RaiseFor(-20) == 0f, "hand raise never lowers the hand");
        Require(FullArtSpire.HandLayout.RaiseFor(400) == FullArtSpire.HandLayout.MaxRaise, "hand raise is capped");
        Require(FullArtSpire.HandLayout.NeedsRelayout(null, 0), "first hand raise check after startup triggers relayout");
        Require(FullArtSpire.HandLayout.NeedsRelayout(80, 0), "restoring a saved non-zero hand raise to 0 triggers relayout");
        Require(!FullArtSpire.HandLayout.NeedsRelayout(80, 80), "unchanged hand raise skips relayout");

        // CleanArtViewPatch adds a Clean Art toggle beside View Upgrades on NInspectCardScreen.
        Require(typeof(MegaCrit.Sts2.Core.Nodes.Screens.NInspectCardScreen).GetField("_card", Instance)?.FieldType == typeof(NCard),
            "NInspectCardScreen._card must remain an NCard field for clean art view");
        Require(typeof(MegaCrit.Sts2.Core.Nodes.Screens.NInspectCardScreen).GetField("_upgradeTickbox", Instance)?.FieldType
            == typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NTickbox),
            "NInspectCardScreen._upgradeTickbox must remain an NTickbox field for the clean art toggle");
        Require(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NTickbox).GetConstructor(Type.EmptyTypes) is not null,
            "NTickbox must keep a public parameterless constructor: the clean art toggle is built with new NTickbox()");
        Require(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NTickbox).GetMethod("ConnectSignals", Instance)?.DeclaringType
            == typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NTickbox),
            "NTickbox.ConnectSignals must still resolve %TickboxVisuals itself for the clean art toggle");

        // SettingsText installs the page text right after the game loads its own
        // (mods start first), follows the game's language and borrows its
        // Chinese fonts; the page is rebuilt through BaseLib's LoadModConfig.
        MethodInfo? locInitialize = typeof(MegaCrit.Sts2.Core.Localization.LocManager).GetMethod("Initialize",
            BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        Require(locInitialize is not null && locInitialize.ReturnType == typeof(void),
            "LocManager.Initialize() must remain a static Harmony target for installing the settings text");
        Require(typeof(MegaCrit.Sts2.Core.Localization.LocManager).GetProperty("Language")?.PropertyType == typeof(string),
            "LocManager.Language must remain a string language code");
        Require(MegaCrit.Sts2.Core.Localization.LocManager.Languages.Contains(FullArtSpire.SettingsText.Chinese),
            "the game must still offer Simplified Chinese as zhs");
        Require(typeof(MegaCrit.Sts2.Core.Localization.Fonts.FontManager).GetMethod("GetSubstituteFont",
                BindingFlags.Public | BindingFlags.Static,
                new[] { typeof(string), typeof(MegaCrit.Sts2.Core.Localization.Fonts.FontType) })?.ReturnType == typeof(Font),
            "FontManager.GetSubstituteFont(string, FontType) must remain for the Chinese settings font");
        Require(MegaCrit.Sts2.Core.Localization.Fonts.FontManager.NeedsFontSubstitution(FullArtSpire.SettingsText.Chinese),
            "the game must still substitute fonts for zhs");
        Require(typeof(BaseLib.Config.UI.NModConfigSubmenu).GetMethod("LoadModConfig", Instance,
                new[] { typeof(BaseLib.Config.ModConfig) }) is not null,
            "BaseLib NModConfigSubmenu.LoadModConfig(ModConfig) rebuilds the page after a language switch");

        string assembly = typeof(NCard).Assembly.Location;
        using var stream = File.OpenRead(assembly);
        Console.WriteLine($"Game render API contracts passed: {assembly}, sha256={Convert.ToHexStringLower(SHA256.HashData(stream))}");
        Console.WriteLine("API checks do not establish Harmony installation, scene layout or in-game compatibility.");
    }

    private static MethodInfo UniqueMethod(Type type, string name)
    {
        MethodInfo[] matches = type.GetMethods(Instance).Where(m => m.Name == name).ToArray();
        Require(matches.Length == 1, $"{type.Name}.{name} name-only Harmony target must be unambiguous; found {matches.Length}");
        return matches[0];
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
