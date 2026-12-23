using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace FullArtSpire;

// Full art uses the game's Ancient card layout. NCard.Reload normally chooses
// it, because the card's rarity reads as Ancient while it reloads. If a mapped
// card still shows any part of the standard frame (another mod changed the
// reload, the rarity or the nodes), the frame would stay over the art until the
// node is reloaded. This puts the layout right on the nodes themselves, whenever
// the card is next refreshed, and logs once per card which mods patch that code.
internal static class FullArtLayout
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string MaskMaterial = "res://scenes/cards/card_canvas_group_mask_material.tres";
    private const string MaskBlurMaterial = "res://scenes/cards/card_canvas_group_mask_blur_material.tres";

    // Hidden and shown by NCard.Reload for an Ancient card.
    internal static readonly string[] StandardParts = { "_portrait", "_portraitBorder", "_frame", "_banner" };
    internal static readonly string[] AncientParts =
        { "_ancientPortrait", "_ancientBorder", "_ancientTextBg", "_ancientBanner" };

    private static readonly Dictionary<string, FieldInfo?> Fields = StandardParts.Concat(AncientParts)
        .Append("_portraitCanvasGroup").ToDictionary(name => name, name => typeof(NCard).GetField(name, Instance));
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    private static bool _warned;

    // The standard banner alone is no fault: the classic title banner shows it.
    // Missing Ancient parts are not either: another mod may hide them on purpose.
    internal static bool ShowsStandardFrame(bool portrait, bool portraitBorder, bool frame)
        => portrait || portraitBorder || frame;

    internal static bool ShowsStandardFrame(NCard card)
        => ShowsStandardFrame(IsShown(card, "_portrait"), IsShown(card, "_portraitBorder"), IsShown(card, "_frame"));

    /// <summary>Restores the full-art layout of a mapped card that shows the
    /// standard frame. True when it had to.</summary>
    internal static bool Ensure(NCard card)
    {
        if (!card.IsNodeReady() || card.Model is not { } model
            || !FullArtPackRegistry.HasReplacement(model.GetType().FullName)
            || !ShowsStandardFrame(card))
            return false;
        try
        {
            Repair(card, model);
        }
        catch (Exception ex)
        {
            if (!_warned)
            {
                _warned = true;
                GD.PushWarning($"{ModIdentity.LogPrefix} Could not restore the full-art layout: {ex.Message}");
            }
            return false;
        }
        string cardId = model.GetType().FullName!;
        if (Reported.Add(cardId))
            GD.PushWarning($"{ModIdentity.LogPrefix} {cardId} showed the standard frame; restored its full-art layout. "
                + $"Other mods patching card visuals: {OtherPatchers()}.");
        return true;
    }

    private static void Repair(NCard card, CardModel model)
    {
        // Textures first, so a failure leaves the card as it was.
        Texture2D border, textBacking;
        bool spoofed = CardRenderRaritySpoofPatch.BeginSpoofFor(card);
        try
        {
            border = model.AncientBorder;
            // The game's getter throws unless the rarity reads as Ancient, which
            // is the very thing that may have failed here.
            textBacking = model.Rarity == CardRarity.Ancient ? model.AncientTextBg : LoadTextBacking(model.Type);
        }
        finally
        {
            CardRenderRaritySpoofPatch.EndSpoof(spoofed);
        }
        Material mask = PreloadManager.Cache.GetMaterial(
            card.Visibility == ModelVisibility.Visible ? MaskMaterial : MaskBlurMaterial);

        if (Part<TextureRect>(card, "_ancientBorder") is { } ancientBorder) ancientBorder.Texture = border;
        if (Part<TextureRect>(card, "_ancientTextBg") is { } ancientTextBg) ancientTextBg.Texture = textBacking;
        // Until the full art is in, the slot shows the game's portrait, as after a normal reload.
        if (Part<TextureRect>(card, "_ancientPortrait") is { } portrait) portrait.Texture = model.Portrait;
        if (Part<CanvasGroup>(card, "_portraitCanvasGroup") is { } group) group.Material = mask;
        foreach (string name in StandardParts)
            if (Part<CanvasItem>(card, name) is { } part) part.Visible = false;
        foreach (string name in AncientParts)
            if (Part<CanvasItem>(card, name) is { } part) part.Visible = true;
        ClassicBannerPatch.Apply(card);
    }

    private static Texture2D LoadTextBacking(CardType type)
        => ResourceLoader.Load<Texture2D>(ImageHelper.GetImagePath(TextBackingPath(type)), null,
            ResourceLoader.CacheMode.Reuse);

    // As CardModel.AncientTextBgPath, with Quest on the Skill backing (see QuestAncientTextBgPatch).
    internal static string TextBackingPath(CardType type)
    {
        string name = type switch
        {
            CardType.Attack => "attack",
            CardType.Power => "power",
            _ => "skill",
        };
        return $"atlases/compressed_atlas.sprites/ancient_text_bg_{name}.tres";
    }

    // For the log line and F8 card reports.
    internal static string OtherPatchers()
    {
        try
        {
            string[] owners = new MethodBase?[]
                {
                    AccessTools.Method(typeof(NCard), "Reload"), AccessTools.Method(typeof(NCard), "UpdateVisuals"),
                    typeof(NCard).GetMethod("UpdatePortrait", Instance), InspectPortraitPatch.Target(),
                    AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Rarity)),
                    AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Portrait)),
                }
                .Where(method => method is not null)
                .SelectMany(method => Harmony.GetPatchInfo(method)?.Owners ?? Enumerable.Empty<string>())
                .Where(owner => owner != ModIdentity.ModId)
                .Distinct(StringComparer.Ordinal).OrderBy(owner => owner, StringComparer.Ordinal).ToArray();
            return owners.Length == 0 ? "none" : string.Join(", ", owners);
        }
        catch (Exception ex)
        {
            return $"unknown ({ex.Message})";
        }
    }

    private static bool IsShown(NCard card, string name) => Part<CanvasItem>(card, name) is { Visible: true };

    private static T? Part<T>(NCard card, string name) where T : class => Fields[name]?.GetValue(card) as T;
}

// The inspect screen sets the game's large portrait after UpdateVisuals, which
// on a real Ancient card replaces the full art just applied. Missing in older
// game versions, so it is only patched where it exists.
[HarmonyPatch]
internal static class InspectPortraitPatch
{
    internal static MethodInfo? Target() => AccessTools.Method(typeof(NCard), "SetPortraitTexture");

    private static bool Prepare() => Target() is not null;

    private static MethodBase TargetMethod() => Target()!;

    private static void Postfix(NCard __instance)
    {
        if (FullArtPackRegistry.HasReplacement(__instance.Model?.GetType().FullName))
            PortraitPatch.Refresh(__instance);
    }
}
