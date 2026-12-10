using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// The natural lie of the land: smooth hills over flat lowlands, before anything is built.
/// Heights are never below 0, so the undercity can live at fixed depths under street level.
/// Not thread-safe (it remembers the last noise squares it used), like <see cref="CityGenerator"/>.
/// </summary>
public sealed class Heightfield
{
    private readonly WorldConfig _config;
    private readonly ulong _hillSeed;
    private readonly ulong _ridgeSeed;
    private Noise.LatticeCache _hillCell, _ridgeCell;

    public Heightfield(WorldConfig config, ulong seed)
    {
        _config = config;
        _hillSeed = Hash(seed, Salt.Terrain, 0);
        _ridgeSeed = Hash(seed, Salt.Terrain, 1);
    }

    /// <summary>Continuous ground height at (x, z).</summary>
    public float Height(float x, float z)
    {
        float hills = 0.5f + 0.5f * Noise.Value(_hillSeed, x / _config.HillWavelength, z / _config.HillWavelength, ref _hillCell);
        float ridges = Noise.Value(_ridgeSeed, x / _config.RidgeWavelength, z / _config.RidgeWavelength, ref _ridgeCell);

        float h = (hills - _config.LowlandCutoff) * _config.HillAmplitude + ridges * _config.RidgeAmplitude;
        return SoftClamp(h, 0f, _config.TerrainMaxHeight, _config.TerrainEdgeSoftness);
    }

    /// <summary>
    /// Clamps to [low, high] but eases in over <paramref name="softness"/> on either side of each
    /// limit (a parabola meeting both lines with matching slope), so the result has no crease.
    /// </summary>
    public static float SoftClamp(float value, float low, float high, float softness)
    {
        if (softness <= 0f) return Math.Clamp(value, low, high);

        if (value < low + softness)
        {
            float t = value - low + softness;
            return t <= 0f ? low : low + t * t / (4f * softness);
        }

        if (value > high - softness)
        {
            float t = high + softness - value;
            return t <= 0f ? high : high - t * t / (4f * softness);
        }

        return value;
    }
}

/// <summary>
/// The ground as built on: the natural surface (<see cref="Heightfield"/>) lowered a few
/// centimeters, so it runs just under every sidewalk, plus a lattice of square site cells
/// (<see cref="CellSize"/>) that undercity entrances are laid out on, with which of them street
/// paving covers. Pure function of position; cached.
/// Not thread-safe, like <see cref="CityGenerator"/>.
/// </summary>
public sealed class TerrainMap
{
    private const int MaxCachedBlocks = 4_000;

    /// <summary>
    /// How far the ground sits below the natural surface streets are draped over: 5 cm under the
    /// sidewalks (which are 3 cm below it), a curb low enough to walk up. The ground mesh strays
    /// less than a centimeter from the surface (see <see cref="GroundMesh"/>), so it never shows
    /// through paving.
    /// </summary>
    public const float GroundDrop = 0.08f;

    private readonly WorldConfig _config;
    private readonly Heightfield _heightfield;
    private readonly RoadNetwork _roads;
    private readonly BoundedCache<(int, int), bool[]> _pavedBlocks = new(MaxCachedBlocks);

    public TerrainMap(WorldConfig config, Heightfield heightfield, RoadNetwork roads)
    {
        _config = config;
        _heightfield = heightfield;
        _roads = roads;
    }

    public float CellSize => _config.TerrainCellSize;

    public (int I, int J) CellAt(float x, float z) =>
        ((int)MathF.Floor(x / CellSize), (int)MathF.Floor(z / CellSize));

    public Rect2 CellRect(int i, int j) => new(i * CellSize, j * CellSize, (i + 1) * CellSize, (j + 1) * CellSize);

    /// <summary>The ground surface at (x, z), wherever nothing is dug into it.</summary>
    public float SurfaceAt(float x, float z) => _heightfield.Height(x, z) - GroundDrop;

    public float SurfaceAt(Vector2 p) => SurfaceAt(p.X, p.Y);

    /// <summary>Whether street paving (a street, its sidewalks or a junction pad) covers any of site cell (i, j).</summary>
    public bool IsPaved(int i, int j)
    {
        int perChunk = CellsPerChunk;
        int bi = FloorDiv(i, perChunk), bj = FloorDiv(j, perChunk);

        // Most lookups land in the same block as the one before; skip the cache for those.
        if (_lastBlock is null || _lastBlockKey != (bi, bj))
        {
            if (!_pavedBlocks.TryGetValue((bi, bj), out var block))
            {
                block = _pavedBlocks.Set((bi, bj), ComputePaved(bi, bj));
            }

            _lastBlock = block;
            _lastBlockKey = (bi, bj);
        }

        return _lastBlock[(j - bj * perChunk) * perChunk + (i - bi * perChunk)];
    }

    private bool[]? _lastBlock;
    private (int, int) _lastBlockKey;

    private int CellsPerChunk => (int)(_config.ChunkSize / CellSize);

    /// <summary>Which cells of one chunk-sized block street paving touches (one road lookup for the whole block).</summary>
    private bool[] ComputePaved(int bi, int bj)
    {
        int n = CellsPerChunk;
        int i0 = bi * n, j0 = bj * n;
        var area = new Rect2(i0 * CellSize, j0 * CellSize, (i0 + n) * CellSize, (j0 + n) * CellSize);
        var paved = new bool[n * n];

        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        {
            foreach (var edge in _roads.EdgesNear(area.Expand(16f), roadClass))
            {
                float reach = edge.Width * 0.5f + _config.StreetSetback;
                foreach (var s in edge.Segments)
                {
                    // End pieces also cover the round pad at their intersection (its corners reach 2% past its radius).
                    bool atJunction = s.Index == 0 || s.Index == edge.Segments.Count - 1;
                    MarkPaved(atJunction
                        ? Obb2.AlongSegment(s.A, s.B, reach * 1.03f, reach * 1.03f)
                        : Obb2.AlongSegment(s.A, s.B, reach, 0f));

                    // The outside of a bend is paved by a joint piece.
                    if (s.Index > 0 && Obb2.Joint(edge.Segments[s.Index - 1].A, s.A, s.B, reach) is { } joint) MarkPaved(joint);
                }
            }
        }

        return paved;

        void MarkPaved(Obb2 piece)
        {
            var bounds = piece.Bounds();
            if (!bounds.Overlaps(area)) return;

            int ci0 = Math.Max(i0, (int)MathF.Floor(bounds.MinX / CellSize)), ci1 = Math.Min(i0 + n - 1, (int)MathF.Floor(bounds.MaxX / CellSize));
            int cj0 = Math.Max(j0, (int)MathF.Floor(bounds.MinZ / CellSize)), cj1 = Math.Min(j0 + n - 1, (int)MathF.Floor(bounds.MaxZ / CellSize));
            for (int cj = cj0; cj <= cj1; cj++)
            for (int ci = ci0; ci <= ci1; ci++)
            {
                var cellBox = new Obb2(CellRect(ci, cj).Center, new Vector2(CellSize * 0.5f), 0f);
                if (piece.Overlaps(cellBox, tolerance: 0f)) paved[(cj - j0) * n + (ci - i0)] = true;
            }
        }
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>
    /// Lowest and highest ground under a footprint: sampled at its corners, every couple of meters
    /// along its edges and on a 2 m lattice inside, closer than the ground mesh's own points.
    /// </summary>
    public (float Low, float High) RangeUnder(Obb2 footprint)
    {
        const float Step = 2f;
        float low = float.MaxValue, high = float.MinValue;
        var c = footprint.Corners();
        for (int k = 0; k < 4; k++)
        {
            var a = c[k];
            var b = c[(k + 1) % 4];
            int pieces = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / Step));
            for (int t = 0; t < pieces; t++) Note(Vector2.Lerp(a, b, t / (float)pieces));
        }

        var bounds = footprint.Bounds();
        for (float z = MathF.Ceiling(bounds.MinZ / Step) * Step; z <= bounds.MaxZ; z += Step)
        for (float x = MathF.Ceiling(bounds.MinX / Step) * Step; x <= bounds.MaxX; x += Step)
        {
            if (footprint.Contains(new Vector2(x, z))) Note(new Vector2(x, z));
        }

        return (low, high);

        void Note(Vector2 p)
        {
            float h = SurfaceAt(p);
            low = MathF.Min(low, h);
            high = MathF.Max(high, h);
        }
    }
}
