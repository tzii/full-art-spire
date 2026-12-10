using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FullArtSpire;

/// <summary>Layer sets that passed their pixel check, remembered across
/// sessions so each card's depth layers are decompressed and scanned once,
/// not on every launch. Keys identify the exact files (paths, sizes, write
/// times and GPU variant hashes), so a changed file is checked again. Only
/// passes are kept, since a failure can be transient. Not thread-safe: the
/// renderer uses it on the main thread.</summary>
internal sealed class LayerVerdictStore
{
    internal const string FileName = "layer-checks.json";
    // Bump when layer admission rules change, so earlier passes are checked again.
    internal const int RulesVersion = 1;
    internal const int MaxEntries = 4096;

    private readonly string _path;
    private readonly HashSet<string> _passed = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    internal LayerVerdictStore(string path)
    {
        _path = path;
        foreach (string hash in Read(path))
            if (_passed.Add(hash)) _order.Add(hash);
    }

    internal int Count => _passed.Count;
    internal bool Dirty { get; private set; }

    internal bool HasPassed(string key) => _passed.Contains(Hash(key));

    internal void RememberPass(string key)
    {
        string hash = Hash(key);
        if (!_passed.Add(hash)) return;
        _order.Add(hash);
        Dirty = true;
        if (_order.Count <= MaxEntries) return;
        // Stale entries (files since updated) are the oldest; drop those first.
        int excess = _order.Count - MaxEntries;
        foreach (string old in _order.GetRange(0, excess)) _passed.Remove(old);
        _order.RemoveRange(0, excess);
    }

    /// <summary>Writes the file, replacing it in one step. Throws on I/O errors.</summary>
    internal void Save()
    {
        if (!Dirty) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new { rules = RulesVersion, passed = _order }));
        File.Move(temp, _path, overwrite: true);
        Dirty = false;
    }

    // A missing, unreadable or outdated file starts empty; the next save replaces it.
    private static IEnumerable<string> Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return Array.Empty<string>();
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("rules", out JsonElement rules) || rules.ValueKind != JsonValueKind.Number
                || rules.GetInt32() != RulesVersion
                || !root.TryGetProperty("passed", out JsonElement passed) || passed.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();
            return passed.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(IsHash)
                .TakeLast(MaxEntries)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or InvalidOperationException or FormatException)
        {
            return Array.Empty<string>();
        }
    }

    internal static string Hash(string key)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    private static bool IsHash(string value)
        => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
