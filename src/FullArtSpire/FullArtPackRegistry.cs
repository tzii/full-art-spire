using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Debug;

namespace FullArtSpire;

// Cards from every enabled pack, plus the pack roots their paths resolve under.
internal sealed record PackLoadPlan(
    IReadOnlyList<string> Roots,
    IReadOnlyDictionary<string, FullArtCardEntry> Cards,
    IReadOnlyDictionary<string, string> CardOwners,
    IReadOnlyList<string> Overrides);

internal static class FullArtPackRegistry
{
    private const string ModId = "FullArtSpire";

    private static Dictionary<string, FullArtCardEntry> CardsByRuntimeModel = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, string> CardOwners = new Dictionary<string, string>();
    // The Rarity getter asks this during every card reload; avoid a disk check per call.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> ReplacementCache = new(StringComparer.OrdinalIgnoreCase);
    // Index 0 is the mod folder. Replaced, never mutated, so readers need no lock.
    private static IReadOnlyList<string> _roots = Array.Empty<string>();

    internal static string ModDirectory { get; private set; } = "";

    // Bumped whenever pack switches or frame settings change, so card nodes shown
    // under an older state know to reload (LiveCardRefresh).
    internal static int Generation { get; private set; }

    internal static void BumpGeneration() => Generation++;

    private static bool _loaded;
    private static string _appliedSwitches = "";

    // Every pack found at the last load, including disabled and skipped ones.
    internal static IReadOnlyList<DiscoveredPack> Packs { get; private set; } = Array.Empty<DiscoveredPack>();

    // Cards that show full art under the current pack switches.
    internal static int ActiveCardCount => CardsByRuntimeModel.Count;

    internal static string PlayerPacksDirectory()
        => Path.Combine(OS.GetUserDataDir(), ModIdentity.UserDataFolder, "packs");

    internal static void Load(IReadOnlyList<InstalledMod> otherMods, SemanticVersion? gameVersion)
    {
        // Explicit reload is the boundary for replaced/recovered files.
        // Drop cache ownership only; active native nodes keep their resources.
        TextureCache.Invalidate();
        LayeredCardRenderer.InvalidateResources();
        EffectRenderer.InvalidateResources();
        ModDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
        _roots = new[] { ModDirectory };

        PackDiscoveryResult discovery = PackDiscovery.Discover(
            new PackDiscoveryInput(ModDirectory, PlayerPacksDirectory(), otherMods, gameVersion));
        foreach (string note in discovery.Notes) GD.Print($"[{ModId}] {note}");
        foreach (string warning in discovery.Warnings) GD.PushWarning($"[{ModId}] {warning}");
        Packs = discovery.Packs;

        ISet<string> disabled = FullArtModConfig.EffectiveDisabledPackIds(discovery.Packs);
        PackLoadPlan plan = Plan(ModDirectory, discovery.Packs, disabled, FullArtModConfig.DisabledCardModels());
        foreach (string line in plan.Overrides) GD.Print($"[{ModId}] {line}");

        _roots = plan.Roots;
        GpuTextureVariants.Load(plan.Roots);
        Publish(plan, disabled);
        _loaded = true;

        foreach (DiscoveredPack pack in discovery.Packs)
        {
            string state = pack.SkipReason is not null ? "skipped"
                : disabled.Contains(pack.Id) ? "switched off"
                : $"{plan.CardOwners.Values.Count(owner => owner == pack.Id)} of {pack.Cards.Count} cards";
            GD.Print($"[{ModId}] Pack {PackDiscovery.Describe(pack)}: {state}");
        }

        GD.Print($"[{ModId}] loaded {CardsByRuntimeModel.Count} card art mappings from {discovery.Packs.Count} packs.");
    }

    // Applies changed pack switches to the card table without rediscovering packs.
    // Pack roots do not depend on the switches, so every cached texture, layer
    // verdict and GPU variant stays valid. Main thread only.
    internal static bool ApplySwitches()
    {
        if (!_loaded) return false;
        ISet<string> disabled = FullArtModConfig.EffectiveDisabledPackIds(Packs);
        if (SwitchState(disabled) == _appliedSwitches) return false;

        Publish(Plan(ModDirectory, Packs, disabled, FullArtModConfig.DisabledCardModels()), disabled);
        Generation++;
        string off = disabled.Count == 0 ? "none" : string.Join(", ", disabled.OrderBy(id => id, StringComparer.Ordinal));
        GD.Print($"[{ModId}] Pack switches applied: {CardsByRuntimeModel.Count} cards have full art; switched off: {off}; "
            + $"single cards switched off: {FullArtModConfig.DisabledCardModels().Count}.");
        return true;
    }

    private static void Publish(PackLoadPlan plan, ISet<string> disabled)
    {
        // Replace, then clear: a reader never sees the new table with old cached verdicts.
        CardsByRuntimeModel = new Dictionary<string, FullArtCardEntry>(plan.Cards, StringComparer.OrdinalIgnoreCase);
        CardOwners = plan.CardOwners;
        ReplacementCache.Clear();
        _appliedSwitches = SwitchState(disabled);
    }

    private static string SwitchState(ISet<string> disabledPacks)
        => FullArtModConfig.FormatPackIds(disabledPacks) + "|"
            + FullArtModConfig.FormatCardModels(FullArtModConfig.DisabledCardModels());

    // Pure: no Godot, no globals. Packs are applied in PackDiscovery.ApplicationOrder,
    // so the winner of a card is the highest-priority, latest-source pack. Roots are
    // numbered from every usable pack, switched on or not, so a card's path prefix
    // never changes when the switches do. A card switched off gets no art from any pack.
    internal static PackLoadPlan Plan(string modDirectory, IEnumerable<DiscoveredPack> packs, ISet<string> disabledIds,
        ISet<string>? disabledCards = null)
    {
        var roots = new List<string> { modDirectory };
        var rootIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.TrimEndingDirectorySeparator(Path.GetFullPath(modDirectory))] = 0,
        };
        var cards = new Dictionary<string, FullArtCardEntry>(StringComparer.OrdinalIgnoreCase);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var overrides = new List<string>();

        DiscoveredPack[] usable = PackDiscovery.ApplicationOrder(packs.Where(pack => pack.SkipReason is null)).ToArray();
        foreach (DiscoveredPack pack in usable)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pack.Root));
            if (!rootIndexes.ContainsKey(root))
            {
                rootIndexes[root] = roots.Count;
                roots.Add(root);
            }
        }

        foreach (DiscoveredPack pack in usable.Where(pack => !disabledIds.Contains(pack.Id)))
        {
            string prefix = PackPaths.Prefix(rootIndexes[Path.TrimEndingDirectorySeparator(Path.GetFullPath(pack.Root))]);
            foreach (FullArtCardEntry card in pack.Cards)
            {
                if (disabledCards?.Contains(card.RuntimeModel) == true) continue;
                if (owners.TryGetValue(card.RuntimeModel, out string? owner) && owner != pack.Id)
                {
                    overrides.Add($"{card.RuntimeModel}: {PackDiscovery.Describe(pack)} overrides {owner}");
                }

                cards[card.RuntimeModel] = PackPaths.Rebase(card, prefix);
                owners[card.RuntimeModel] = pack.Id;
            }
        }

        return new PackLoadPlan(roots, cards, owners, overrides);
    }

    internal static bool HasReplacement(string? runtimeModel)
    {
        if (string.IsNullOrWhiteSpace(runtimeModel)) return false;
        if (ReplacementCache.ContainsKey(runtimeModel)) return true;
        bool found = CardsByRuntimeModel.TryGetValue(runtimeModel, out FullArtCardEntry? entry)
            && !entry.PreserveOriginalLayout
            && !string.IsNullOrWhiteSpace(entry.Art)
            && TryResolveModPath(entry.Art, out string artPath)
            && (File.Exists(artPath) || GpuTextureVariants.Has(artPath));
        // Only a hit is kept. A file missing for a moment (Steam replacing it
        // during an update) must not hold the card to the standard frame all session.
        if (found) ReplacementCache.TryAdd(runtimeModel, true);
        return found;
    }

    internal static bool TryGetCard(string? runtimeModel, out FullArtCardEntry? entry)
    {
        entry = null;
        return !string.IsNullOrWhiteSpace(runtimeModel)
            && CardsByRuntimeModel.TryGetValue(runtimeModel, out entry);
    }

    // The id of the pack that supplied this card's art.
    internal static string? PackFor(string? runtimeModel)
        => runtimeModel is not null && CardOwners.TryGetValue(runtimeModel, out string? owner) ? owner : null;

    // Resolves a card path (prefixed with its pack root) or a mod-folder path, and
    // refuses anything that leaves that root.
    internal static bool TryResolveModPath(string? relativePath, out string fullPath)
        => PackPaths.TryResolve(_roots.Count == 0 ? new[] { ModDirectory } : _roots, relativePath, out fullPath);

    internal static string ImportedPackSelectionPath()
    {
        return Path.Combine(OS.GetUserDataDir(), ModIdentity.UserDataFolder, LegacyMigration.PackSelectionFileName);
    }
}
