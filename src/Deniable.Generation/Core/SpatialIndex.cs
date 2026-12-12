namespace Deniable.Generation;

/// <summary>
/// Bucket grid over rectangles, for "what is near here" queries. Results come back in
/// no particular order; callers only ever ask "is there any", so order cannot leak
/// into the world.
/// </summary>
internal sealed class SpatialIndex
{
    private const float Cell = 32f;
    private readonly Dictionary<(int, int), List<int>> _cells = new();
    private readonly List<Rect2> _bounds;
    private readonly int[] _seenStamp;
    private int _stamp;

    public SpatialIndex(IEnumerable<Rect2> bounds)
    {
        _bounds = bounds.ToList();
        _seenStamp = new int[_bounds.Count];
        for (int k = 0; k < _bounds.Count; k++)
        {
            var (x0, z0, x1, z1) = CellRange(_bounds[k]);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!_cells.TryGetValue((x, z), out var list)) _cells[(x, z)] = list = new List<int>();
                list.Add(k);
            }
        }
    }

    /// <summary>Indices of entries whose bounds overlap <paramref name="area"/>, each once.</summary>
    public List<int> Near(Rect2 area)
    {
        _stamp++;
        var found = new List<int>();
        var (x0, z0, x1, z1) = CellRange(area);
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
        {
            if (!_cells.TryGetValue((x, z), out var list)) continue;
            foreach (int k in list)
            {
                if (_seenStamp[k] == _stamp) continue;
                _seenStamp[k] = _stamp;
                if (_bounds[k].Overlaps(area)) found.Add(k);
            }
        }

        return found;
    }

    private static (int X0, int Z0, int X1, int Z1) CellRange(Rect2 r) => (
        (int)MathF.Floor(r.MinX / Cell), (int)MathF.Floor(r.MinZ / Cell),
        (int)MathF.Floor(r.MaxX / Cell), (int)MathF.Floor(r.MaxZ / Cell));
}

