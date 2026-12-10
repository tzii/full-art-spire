namespace FullArtSpire;

/// <summary>Keeps a card's full art back while its depth layers still load, so
/// art and depth appear in the same frame instead of the flat art showing
/// first and the character then shifting as the layers switch on. A card
/// whose art is already loaded is never held, and a hold ends after a time
/// limit so a slow load falls back to flat art first. Main thread only.</summary>
internal sealed class RevealHold
{
    private readonly record struct Card(ulong Node, string CardId);

    private readonly ulong _limitMs;
    private readonly Dictionary<Card, ulong> _since = new();
    private readonly HashSet<Card> _expired = new();

    internal RevealHold(ulong limitMs) => _limitMs = limitMs;

    internal int Count => _since.Count + _expired.Count;

    /// <param name="layersPending">The card has depth layers that are still loading or being checked.</param>
    /// <param name="artReady">The flat art is loaded, so showing it would be immediate.</param>
    /// <returns>True while the card should keep waiting for its layers.</returns>
    internal bool ShouldWait(ulong node, string cardId, bool layersPending, bool artReady, ulong nowMs)
    {
        var card = new Card(node, cardId);
        if (!layersPending)
        {
            _since.Remove(card);
            _expired.Remove(card);
            return false;
        }
        if (_expired.Contains(card)) return false;
        if (_since.TryGetValue(card, out ulong start))
        {
            if (nowMs - start < _limitMs) return true;
            _since.Remove(card);
            _expired.Add(card);
            return false;
        }
        // A hold starts only while the art itself is still loading. A card
        // whose art is cached shows it at once; evicted layers reload behind.
        if (artReady) return false;
        Prune(nowMs);
        _since[card] = nowMs;
        return true;
    }

    internal void Forget(ulong node)
    {
        _since.Keys.Where(card => card.Node == node).ToList().ForEach(card => _since.Remove(card));
        _expired.RemoveWhere(card => card.Node == node);
    }

    // Nodes freed without returning to the pool leave entries behind; drop
    // the long-finished ones once there are many.
    private void Prune(ulong nowMs)
    {
        if (_since.Count + _expired.Count < 256) return;
        foreach (var (card, start) in _since.ToList())
            if (nowMs - start >= _limitMs * 4) _since.Remove(card);
        if (_expired.Count >= 256) _expired.Clear();
    }
}
