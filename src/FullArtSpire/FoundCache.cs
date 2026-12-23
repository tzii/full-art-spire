using System.Collections.Concurrent;

namespace FullArtSpire;

// Remembers what was found for good, and what was not only for a while.
internal sealed class FoundCache
{
    private readonly ConcurrentDictionary<string, long> _missingUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _recheckMilliseconds;

    internal FoundCache(long recheckMilliseconds) => _recheckMilliseconds = recheckMilliseconds;

    internal bool Get(string key, long now, Func<bool> find)
    {
        if (_missingUntil.TryGetValue(key, out long until))
        {
            if (until == Found) return true;
            if (now < until) return false;
        }
        bool found = find();
        _missingUntil[key] = found ? Found : now + _recheckMilliseconds;
        return found;
    }

    internal void Clear() => _missingUntil.Clear();

    private const long Found = long.MinValue;
}
