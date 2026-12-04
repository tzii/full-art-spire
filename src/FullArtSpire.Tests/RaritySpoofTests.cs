using FullArtSpire;
using MegaCrit.Sts2.Core.Entities.Cards;

internal static class RaritySpoofTests
{
    internal static void Run()
    {
        // Compendium regression: the grid reloads card nodes inside FilterCards.
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Basic, true, true, true) == CardRarity.Ancient,
            "a mapped Basic card reloaded during Compendium filtering gets the full-art layout");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Rare, true, true, true) == CardRarity.Ancient,
            "a mapped Rare card reloaded during filtering gets the full-art layout");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Basic, true, false, true) == CardRarity.Ancient,
            "a mapped Basic card reloaded elsewhere gets the full-art layout");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Basic, false, true, true) == CardRarity.Common,
            "Compendium filtering still sorts mapped Basic cards with Common");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Uncommon, false, true, true) == CardRarity.Uncommon,
            "Compendium filtering leaves other rarities alone");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Basic, true, true, false) == CardRarity.Basic,
            "unmapped cards keep their real rarity");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Basic, false, false, true) == CardRarity.Basic,
            "gameplay outside both scopes sees the real rarity");
        Require(CardRenderRaritySpoofPatch.Decide(CardRarity.Ancient, false, true, true) == CardRarity.Ancient,
            "real Ancient cards stay Ancient");
        Require(QuestAncientTextBgPatch.ShouldUseSkillFallback(true, CardType.Quest, CardRarity.Quest),
            "spoofed Quest cards replace the placeholder ancient_text_bg_quest with the Skill backing");
        Require(!QuestAncientTextBgPatch.ShouldUseSkillFallback(false, CardType.Quest, CardRarity.Quest),
            "Quest cards outside reload spoofing stay untouched");
        Require(!QuestAncientTextBgPatch.ShouldUseSkillFallback(true, CardType.Quest, CardRarity.Ancient),
            "real Ancient Quest cards keep the game's own texture");
        foreach (CardType other in new[] { CardType.Attack, CardType.Skill, CardType.Power, CardType.Status, CardType.Curse, CardType.None })
            Require(!QuestAncientTextBgPatch.ShouldUseSkillFallback(true, other, CardRarity.Common),
                $"spoofed {other} cards keep the game's own ancient text background");

        Require(ClassicBannerPatch.ShouldUseClassicBanner(true, true, CardRarity.Common),
            "mapped Common cards use the classic banner when enabled");
        Require(ClassicBannerPatch.ShouldUseClassicBanner(true, true, CardRarity.Rare),
            "mapped Rare cards use the classic banner when enabled");
        Require(ClassicBannerPatch.ShouldUseClassicBanner(true, true, CardRarity.Basic),
            "mapped Basic cards use the classic banner when enabled");
        Require(!ClassicBannerPatch.ShouldUseClassicBanner(false, true, CardRarity.Common),
            "classic banner stays off when disabled");
        Require(!ClassicBannerPatch.ShouldUseClassicBanner(true, false, CardRarity.Common),
            "unmapped cards stay untouched by classic banner patch");
        Require(!ClassicBannerPatch.ShouldUseClassicBanner(true, true, CardRarity.Ancient),
            "real Ancient cards keep their Ancient banner");

        bool savedBanner = FullArtModConfig.ClassicTitleBanner;
        try
        {
            FullArtModConfig.ClassicTitleBanner = true;
            ClassicBannerPatch.SyncSetting();
            Require(!ClassicBannerPatch.ConsumeSettingChange(), "synced classic banner reports no change");
            FullArtModConfig.ClassicTitleBanner = false;
            Require(ClassicBannerPatch.ConsumeSettingChange(), "toggling classic banner off triggers reload");
            Require(!ClassicBannerPatch.ConsumeSettingChange(), "consumed classic banner change does not re-trigger");
            FullArtModConfig.ClassicTitleBanner = true;
            Require(ClassicBannerPatch.ConsumeSettingChange(), "toggling classic banner on triggers reload");
        }
        finally
        {
            FullArtModConfig.ClassicTitleBanner = savedBanner;
            ClassicBannerPatch.SyncSetting();
        }
        Console.WriteLine("Full-art rarity spoof tests passed");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
