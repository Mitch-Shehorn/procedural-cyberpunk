using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// The natural lie of the land: smooth hills over flat lowlands, before anything is built.
/// Heights are never below 0, so the undercity can live at fixed depths under street level.
/// </summary>
public sealed class Heightfield
{
    private readonly WorldConfig _config;
    private readonly ulong _hillSeed;
    private readonly ulong _ridgeSeed;

    public Heightfield(WorldConfig config, ulong seed)
    {
        _config = config;
        _hillSeed = Hash(seed, Salt.Terrain, 0);
        _ridgeSeed = Hash(seed, Salt.Terrain, 1);
    }

    /// <summary>Continuous ground height at (x, z).</summary>
    public float Height(float x, float z)
    {
        float hills = 0.5f + 0.5f * Noise.Value(_hillSeed, x / _config.HillWavelength, z / _config.HillWavelength);
        float ridges = Noise.Value(_ridgeSeed, x / _config.RidgeWavelength, z / _config.RidgeWavelength);

        float h = (hills - _config.LowlandCutoff) * _config.HillAmplitude + ridges * _config.RidgeAmplitude;
        return Math.Clamp(h, 0f, _config.TerrainMaxHeight);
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
/// its sidewalks are cut or filled to meet it, so streets run through cuttings on hillsides
/// and over fill in dips. Pure function of position; cached.
/// Not thread-safe, like <see cref="CityGenerator"/>.
/// </summary>
public sealed class TerrainMap
{
    private const int MaxCachedBlocks = 4_000;

    /// <summary>How far below the road surface a cut-down cell sits.</summary>
    private const float RoadBedDepth = 0.3f;

    private readonly WorldConfig _config;
    private readonly Heightfield _heightfield;
    private readonly RoadNetwork _roads;
    private readonly Dictionary<(int, int), TerrainCell[]> _blocks = new();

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
            block = ComputeBlock(bi, bj);
            if (_blocks.Count >= MaxCachedBlocks) _blocks.Clear();
            _blocks[(bi, bj)] = block;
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
        var streetLow = new float[n * n];
        Array.Fill(streetLow, float.MaxValue);

        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        {
            foreach (var edge in _roads.EdgesNear(area.Expand(16f), roadClass))
            {
                float reach = edge.Width * 0.5f + _config.StreetSetback;
                foreach (var s in edge.Segments)
                {
                    // End pieces also cover the round pad at their intersection (its corners reach 2% past its radius).
                    bool atJunction = s.Index == 0 || s.Index == edge.Segments.Count - 1;
                    var paved = atJunction
                        ? Obb2.AlongSegment(s.A, s.B, reach * 1.03f, reach * 1.03f)
                        : Obb2.AlongSegment(s.A, s.B, reach, 0f);

                    var bounds = paved.Bounds();
                    if (!bounds.Overlaps(area)) continue;

                    int ci0 = Math.Max(i0, (int)MathF.Floor(bounds.MinX / CellSize)), ci1 = Math.Min(i0 + n - 1, (int)MathF.Floor(bounds.MaxX / CellSize));
                    int cj0 = Math.Max(j0, (int)MathF.Floor(bounds.MinZ / CellSize)), cj1 = Math.Min(j0 + n - 1, (int)MathF.Floor(bounds.MaxZ / CellSize));
                    for (int cj = cj0; cj <= cj1; cj++)
                    for (int ci = ci0; ci <= ci1; ci++)
                    {
                        var cellBox = new Obb2(CellRect(ci, cj).Center, new Vector2(CellSize * 0.5f), 0f);
                        if (!paved.Overlaps(cellBox, tolerance: 0f)) continue;

                        int k = (cj - j0) * n + (ci - i0);
                        streetLow[k] = MathF.Min(streetLow[k], LowestAlong(s, cellBox));
                    }
                }
            }
        }

        var cells = new TerrainCell[n * n];
        for (int dj = 0; dj < n; dj++)
        for (int di = 0; di < n; di++)
        {
            int k = dj * n + di;
            var center = CellRect(i0 + di, j0 + dj).Center;
            bool underRoad = streetLow[k] < float.MaxValue;
            float top = underRoad ? streetLow[k] - RoadBedDepth : _heightfield.Level(center.X, center.Y);
            cells[k] = new TerrainCell(i0 + di, j0 + dj, top, underRoad);
        }

        return cells;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>The street's lowest surface height over the stretch of it that runs alongside the cell.</summary>
    private static float LowestAlong(RoadSegment s, Obb2 cell)
    {
        var axis = s.B - s.A;
        float lengthSquared = axis.LengthSquared();
        if (lengthSquared < 1e-6f) return MathF.Min(s.YA, s.YB);

        float tMin = 1f, tMax = 0f;
        foreach (var corner in cell.Corners())
        {
            float t = Math.Clamp(Vector2.Dot(corner - s.A, axis) / lengthSquared, 0f, 1f);
            tMin = MathF.Min(tMin, t);
            tMax = MathF.Max(tMax, t);
        }

        // Heights vary linearly along the piece, so the lowest is at one end of that stretch.
        float hMin = s.YA + (s.YB - s.YA) * tMin, hMax = s.YA + (s.YB - s.YA) * tMax;
        return MathF.Min(hMin, hMax);
    }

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
}

/// <summary>One terrain cell: flat at <see cref="Top"/>; <see cref="UnderRoad"/> if a street was cut through it.</summary>
public readonly record struct TerrainCell(int I, int J, float Top, bool UnderRoad);
