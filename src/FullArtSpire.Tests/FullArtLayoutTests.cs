using MegaCrit.Sts2.Core.Entities.Cards;

namespace FullArtSpire.Tests;

internal static class FullArtLayoutTests
{
    internal static void Run()
    {
        static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }

        Require(!FullArtLayout.ShowsStandardFrame(portrait: false, portraitBorder: false, frame: false),
            "a card in the full-art layout is left alone");
        Require(FullArtLayout.ShowsStandardFrame(true, false, false) && FullArtLayout.ShowsStandardFrame(false, true, false)
                && FullArtLayout.ShowsStandardFrame(false, false, true),
            "any part of the standard frame over the art is repaired");
        Require(!FullArtLayout.StandardParts.Intersect(FullArtLayout.AncientParts).Any(), "no part is both hidden and shown");

        Require(FullArtLayout.TextBackingPath(CardType.Attack).EndsWith("ancient_text_bg_attack.tres", StringComparison.Ordinal)
                && FullArtLayout.TextBackingPath(CardType.Power).EndsWith("ancient_text_bg_power.tres", StringComparison.Ordinal),
            "attacks and powers keep their own text backing");
        foreach (CardType type in new[] { CardType.Skill, CardType.Quest, CardType.Status, CardType.Curse, CardType.None })
            Require(FullArtLayout.TextBackingPath(type) == "atlases/compressed_atlas.sprites/ancient_text_bg_skill.tres",
                $"{type} cards use the Skill text backing");

        int checks = 0;
        bool onDisk = false;
        bool Find() { checks++; return onDisk; }
        var cache = new FoundCache(recheckMilliseconds: 2000);
        Require(!cache.Get("card", 0, Find) && !cache.Get("CARD", 1999, Find) && checks == 1,
            "a missing file is not looked up on every read");
        onDisk = true;
        Require(cache.Get("card", 2000, Find) && checks == 2, "a file that comes back is found again");
        onDisk = false;
        Require(cache.Get("card", 999999, Find) && checks == 2, "a file once found is not looked up again");
        cache.Clear();
        Require(!cache.Get("card", 999999, Find) && checks == 3, "a new card table starts afresh");
        Console.WriteLine("Full-art layout repair tests passed");
    }
}
