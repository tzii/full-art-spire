namespace FullArtSpire.Tests;

internal static class RevealHoldTests
{
    internal static void Run()
    {
        static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }

        var hold = new RevealHold(600);
        Require(!hold.ShouldWait(1, "Bash", layersPending: false, artReady: false, nowMs: 0),
            "a card without pending layers never waits");
        Require(hold.ShouldWait(1, "Bash", layersPending: true, artReady: false, nowMs: 0),
            "a card whose art and layers both load waits");
        Require(hold.ShouldWait(1, "Bash", layersPending: true, artReady: true, nowMs: 50),
            "it keeps waiting once its art arrives, until the layers do");
        Require(!hold.ShouldWait(1, "Bash", layersPending: false, artReady: true, nowMs: 80) && hold.Count == 0,
            "art and layers show together once both are in");

        Require(!hold.ShouldWait(2, "Bash", layersPending: true, artReady: true, nowMs: 100),
            "a card whose art is already loaded is never held back");

        Require(hold.ShouldWait(3, "Strike", layersPending: true, artReady: false, nowMs: 1000), "slow load starts waiting");
        Require(!hold.ShouldWait(3, "Strike", layersPending: true, artReady: true, nowMs: 1600),
            "after the time limit the flat art shows first");
        Require(!hold.ShouldWait(3, "Strike", layersPending: true, artReady: false, nowMs: 1700),
            "a timed-out card does not start a second wait while its layers are still loading");
        Require(!hold.ShouldWait(3, "Strike", layersPending: false, artReady: true, nowMs: 1800) && hold.Count == 0,
            "finished layers clear the timed-out state");

        Require(hold.ShouldWait(4, "Strike", layersPending: true, artReady: false, nowMs: 2000), "pooled node waits");
        Require(hold.ShouldWait(4, "Defend", layersPending: true, artReady: false, nowMs: 2700),
            "a node rebound to another card waits on its own clock");
        hold.Forget(4);
        Require(hold.Count == 0, "a node returned to the pool is forgotten");

        for (ulong node = 100; node < 400; node++) hold.ShouldWait(node, "Card", true, false, nowMs: 0);
        hold.ShouldWait(999, "Card", true, false, nowMs: 10_000);
        Require(hold.Count < 300, $"long-finished entries of freed nodes are pruned ({hold.Count} left)");
        Console.WriteLine("Reveal hold tests passed");
    }
}
