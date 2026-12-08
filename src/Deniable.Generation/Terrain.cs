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
/// different levels meet at retaining walls. Where a road passes, the cells under it are
/// cut down below the road surface, so the road runs in a cutting through higher ground
/// (or on an embankment over lower ground). Pure function of position; cached.
/// Not thread-safe, like <see cref="CityGenerator"/>.
/// </summary>
public sealed class TerrainMap
{
    private const int MaxCachedCells = 200_000;

    /// <summary>How far below the road surface a cut-down cell sits.</summary>
    private const float RoadBedDepth = 0.3f;

    private readonly WorldConfig _config;
    private readonly Heightfield _heightfield;
    private readonly RoadNetwork _roads;
    private readonly Dictionary<(int, int), TerrainCell> _cells = new();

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
        if (_cells.TryGetValue((i, j), out var cached)) return cached;

        var rect = CellRect(i, j);
        var center = rect.Center;
        float top = _heightfield.Level(center.X, center.Y);
        bool underRoad = false;

        // Cut the cell down under any street crossing it, to just below the street's lowest point there.
        var cellBox = new Obb2(center, new Vector2(CellSize * 0.5f), 0f);
        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        {
            foreach (var edge in _roads.EdgesNear(rect, roadClass))
            {
                foreach (var s in edge.Segments)
                {
                    if (!s.Bounds.Overlaps(rect) || !cellBox.IntersectsSegment(s.A, s.B, s.Width * 0.5f)) continue;

                    underRoad = true;
                    top = MathF.Min(top, MathF.Min(s.YA, s.YB) - RoadBedDepth);
                }
            }
        }

        var cell = new TerrainCell(i, j, top, underRoad);
        if (_cells.Count >= MaxCachedCells) _cells.Clear();
        _cells[(i, j)] = cell;
        return cell;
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
