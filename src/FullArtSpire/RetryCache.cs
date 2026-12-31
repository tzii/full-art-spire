namespace FullArtSpire;

internal enum LayerVerdict { Accepted, Rejected, ReadFailure }

// Main-thread cache for both texture paths and layer file checks. A failed
// read is reusable briefly. Repeated reads must not extend its deadline.
internal sealed class RetryCache<TKey, TValue> where TKey : notnull
{
    private readonly LruCache<TKey, (TValue Value, long? RetryAt)> _entries;
    private readonly Func<TValue, bool> _failed;
    private readonly Func<long> _now;
    internal const int RetryMilliseconds = 2000;

    internal RetryCache(int capacity, Func<TValue, bool> failed,
        IEqualityComparer<TKey>? comparer = null, Func<long>? now = null)
    {
        _entries = new(capacity, comparer);
        _failed = failed;
        _now = now ?? (() => System.Environment.TickCount64);
    }

    internal bool TryGetValue(TKey key, out TValue value)
    {
        if (_entries.TryGetValue(key, out var item)
            && (item.RetryAt is not long retry || _now() < retry))
        {
            value = item.Value;
            return true;
        }
        value = default!;
        return false;
    }

    // True on the first failure for a resident key. Retrying an expired
    // entry must not produce another warning until a successful read.
    internal bool Set(TKey key, TValue value)
    {
        // A late worker failure must never replace a success or postpone a retry.
        bool failed = _failed(value);
        bool firstFailure = failed && !_entries.ContainsKey(key);
        if (failed && TryGetValue(key, out _)) return false;
        _entries.Set(key, (value, failed ? _now() + RetryMilliseconds : null));
        return firstFailure;
    }

    internal void Clear() => _entries.Clear();
}
