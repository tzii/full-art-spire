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
        Console.WriteLine("Full-art layout repair tests passed");
    }
}
