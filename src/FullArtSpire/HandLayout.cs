using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace FullArtSpire;

// Raises the resting hand so more of each card's art shows above the screen
// edge. Every resting slot comes from HandPosHelper.GetPosition (NPlayerHand
// .RefreshLayout and NHandCardHolder.SetDefaultTargets). The hovered card is
// placed by its own height (-209 on center cards vs -50 resting), so MaxRaise
// leaves clear room for the hover pop.
[HarmonyPatch(typeof(HandPosHelper), nameof(HandPosHelper.GetPosition), new[] { typeof(int), typeof(int) })]
internal static class HandLayout
{
    internal const int MaxRaise = 100;

    private static readonly MethodInfo? RefreshLayoutMethod = AccessTools.Method(typeof(NPlayerHand), "RefreshLayout");
    private static int? _appliedRaise;
    private static bool _warned;

    internal static float RaiseFor(int setting) => Math.Clamp(setting, 0, MaxRaise);

    internal static bool NeedsRelayout(int? applied, int current) => applied != current;

    internal static void SyncSetting()
        => _appliedRaise = (int)RaiseFor(FullArtModConfig.HandRaise);

    [HarmonyPostfix]
    private static void GetPositionPostfix(ref Vector2 __result)
        => __result.Y -= RaiseFor(FullArtModConfig.HandRaise);

    /// <summary>Lays out the hand on screen again after the setting changes.</summary>
    internal static void ApplySetting()
    {
        int raise = (int)RaiseFor(FullArtModConfig.HandRaise);
        if (!NeedsRelayout(_appliedRaise, raise)) return;
        if (RefreshLayoutMethod is null || NPlayerHand.Instance is not { } hand || !GodotObject.IsInstanceValid(hand))
        {
            _appliedRaise = raise;
            return;
        }
        try
        {
            RefreshLayoutMethod.Invoke(hand, null);
            _appliedRaise = raise;
        }
        catch (TargetInvocationException ex)
        {
            if (_warned) return;
            _warned = true;
            GD.PushWarning($"[FullArtSpire] Could not lay out the hand again: {ex.InnerException?.Message}");
        }
    }
}
