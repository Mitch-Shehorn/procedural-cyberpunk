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

    /// <summary>Ground height snapped down to a whole terrace.</summary>
    public float Level(float x, float z)
    {
        float step = _config.TerraceStep;
        return MathF.Floor(Height(x, z) / step) * step;
    }
}

/// <summary>
/// The built ground: square cells, each flat at a terrace level, so neighboring cells at
/// different levels meet at retaining walls. Where a street passes, the cells under it and
/// its sidewalks are cut or filled to sit just below the smooth surface the street is draped
/// over, so streets run through cuttings on hillsides and over fill in dips. Pure function
/// of position; cached.
/// Not thread-safe, like <see cref="CityGenerator"/>.
/// </summary>
public sealed class TerrainMap
{
    private const int MaxCachedBlocks = 4_000;

    /// <summary>
    /// How far below the street surface a cell beside or under a street sits. Just under the
    /// sidewalks (3 cm below the road), so the verge reads as one paved surface with them.
    /// </summary>
    public const float VergeDrop = 0.06f;

    private readonly WorldConfig _config;
    private readonly Heightfield _heightfield;
    private readonly RoadNetwork _roads;
    private readonly BoundedCache<(int, int), TerrainCell[]> _blocks = new(MaxCachedBlocks);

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

    /// <summary>The ground surface under (x, z).</summary>
    public float SurfaceAt(float x, float z)
    {
        var (i, j) = CellAt(x, z);
        return Cell(i, j).Top;
    }

    public TerrainCell Cell(int i, int j)
    {
        int perChunk = CellsPerChunk;
        int bi = FloorDiv(i, perChunk), bj = FloorDiv(j, perChunk);
        if (!_blocks.TryGetValue((bi, bj), out var block))
        {
            block = _blocks.Set((bi, bj), ComputeBlock(bi, bj));
        }

        return block[(j - bj * perChunk) * perChunk + (i - bi * perChunk)];
    }

    private int CellsPerChunk => (int)(_config.ChunkSize / CellSize);

    /// <summary>
    /// All cells of one chunk-sized block at once (one road lookup for the whole block).
    /// Where a street (with its sidewalks) covers a cell, the ground meets the street's
    /// lowest point within the cell: cut down on a hillside, filled up over a dip.
    /// </summary>
    private TerrainCell[] ComputeBlock(int bi, int bj)
    {
        int n = CellsPerChunk;
        int i0 = bi * n, j0 = bj * n;
        var area = new Rect2(i0 * CellSize, j0 * CellSize, (i0 + n) * CellSize, (j0 + n) * CellSize);
        var underStreet = new bool[n * n];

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

        void MarkPaved(Obb2 paved)
        {
            var bounds = paved.Bounds();
            if (!bounds.Overlaps(area)) return;

            int ci0 = Math.Max(i0, (int)MathF.Floor(bounds.MinX / CellSize)), ci1 = Math.Min(i0 + n - 1, (int)MathF.Floor(bounds.MaxX / CellSize));
            int cj0 = Math.Max(j0, (int)MathF.Floor(bounds.MinZ / CellSize)), cj1 = Math.Min(j0 + n - 1, (int)MathF.Floor(bounds.MaxZ / CellSize));
            for (int cj = cj0; cj <= cj1; cj++)
            for (int ci = ci0; ci <= ci1; ci++)
            {
                var cellBox = new Obb2(CellRect(ci, cj).Center, new Vector2(CellSize * 0.5f), 0f);
                if (paved.Overlaps(cellBox, tolerance: 0f)) underStreet[(cj - j0) * n + (ci - i0)] = true;
            }
        }

        var cells = new TerrainCell[n * n];
        for (int dj = 0; dj < n; dj++)
        for (int di = 0; di < n; di++)
        {
            int k = dj * n + di;
            var rect = CellRect(i0 + di, j0 + dj);
            var center = rect.Center;
            bool underRoad = underStreet[k];

            // Streets are draped over the smooth ground, so under one the cell's recorded top is just
            // below the lowest point of that surface within the cell. (It is drawn draped too, as a
            // paved verge following the street: see CityGenerator.AddTerrain.)
            float top = underRoad
                ? MathF.Min(MathF.Min(_roads.StreetHeight(new Vector2(rect.MinX, rect.MinZ)), _roads.StreetHeight(new Vector2(rect.MaxX, rect.MinZ))),
                      MathF.Min(_roads.StreetHeight(new Vector2(rect.MinX, rect.MaxZ)), _roads.StreetHeight(new Vector2(rect.MaxX, rect.MaxZ)))) - VergeDrop
                : _heightfield.Level(center.X, center.Y);
            cells[k] = new TerrainCell(i0 + di, j0 + dj, top, underRoad);
        }

        return cells;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>Lowest and highest ground under a footprint.</summary>
    public (float Low, float High) RangeUnder(Obb2 footprint)
    {
        var bounds = footprint.Bounds();
        var (i0, j0) = CellAt(bounds.MinX, bounds.MinZ);
        var (i1, j1) = CellAt(bounds.MaxX, bounds.MaxZ);
        float low = float.MaxValue, high = float.MinValue;

        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
        {
            var rect = CellRect(i, j);
            var cellBox = new Obb2(rect.Center, new Vector2(CellSize * 0.5f), 0f);
            if (!cellBox.Overlaps(footprint, tolerance: 0f)) continue;

            float top = Cell(i, j).Top;
            low = MathF.Min(low, top);
            high = MathF.Max(high, top);
        }

        if (low == float.MaxValue) low = high = SurfaceAt(footprint.Center.X, footprint.Center.Y);
        return (low, high);
    }

    /// <summary>
    /// The highest point of the street surface over any street cell (paved verge) under the
    /// footprint, or null if none: paving there rises toward this, above the cell's recorded top.
    /// </summary>
    public float? StreetSurfaceMaxUnder(Obb2 footprint)
    {
        var bounds = footprint.Bounds();
        var (i0, j0) = CellAt(bounds.MinX, bounds.MinZ);
        var (i1, j1) = CellAt(bounds.MaxX, bounds.MaxZ);
        float? high = null;

        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
        {
            var rect = CellRect(i, j);
            var cellBox = new Obb2(rect.Center, new Vector2(CellSize * 0.5f), 0f);
            if (!Cell(i, j).UnderRoad || !cellBox.Overlaps(footprint, tolerance: 0f)) continue;

            foreach (var corner in cellBox.Corners())
            {
                float h = _roads.StreetHeight(corner);
                if (high is null || h > high) high = h;
            }
        }

        return high;
    }
}

/// <summary>One terrain cell: flat at <see cref="Top"/>; <see cref="UnderRoad"/> if a street was cut through it.</summary>
public readonly record struct TerrainCell(int I, int J, float Top, bool UnderRoad);
