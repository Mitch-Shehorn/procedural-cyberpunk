using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Deniable.Generation.Tests")]

namespace Deniable.Generation;

/// <summary>
/// A size-bounded cache that keeps what was used recently. It holds two generations: when
/// the current one fills up it becomes the previous one, and the oldest generation is
/// dropped. An entry found in the previous generation moves back to the current one, so
/// whatever the player is near stays cached while far-away entries age out. (Clearing
/// everything at the limit, as before, threw away the neighbors of the very chunks being
/// built and made them regenerate.)
///
/// Caches never change results: everything cached here is a pure function of its key.
/// Not thread-safe; each <see cref="CityGenerator"/> belongs to one thread.
/// </summary>
internal sealed class BoundedCache<TKey, TValue> where TKey : notnull
{
    private readonly int _generationSize;
    private Dictionary<TKey, TValue> _current = new();
    private Dictionary<TKey, TValue> _previous = new();

    /// <param name="capacity">Roughly the most entries kept (two generations of half this).</param>
    public BoundedCache(int capacity) => _generationSize = Math.Max(1, capacity / 2);

    public int Count => _current.Count + _previous.Count;

    public bool TryGetValue(TKey key, out TValue value)
    {
        if (_current.TryGetValue(key, out value!)) return true;
        if (!_previous.TryGetValue(key, out value!)) return false;

        Set(key, value);
        return true;
    }

    public TValue Set(TKey key, TValue value)
    {
        if (_current.Count >= _generationSize)
        {
            _previous = _current;
            _current = new Dictionary<TKey, TValue>(_generationSize);
        }

        _current[key] = value;
        return value;
    }
}
