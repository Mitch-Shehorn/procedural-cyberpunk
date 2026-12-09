using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

public enum RoadClass
{
    Local,
    Arterial,
    Highway,
}

/// <summary>One straight piece of a road's centerline; <see cref="YA"/> and <see cref="YB"/> are the surface heights at its ends.</summary>
public readonly record struct RoadSegment(
    Vector2 A, Vector2 B, float Width, RoadClass Class, ulong Id, int Index, float YA = 0f, float YB = 0f)
{
    public Vector2 Midpoint => (A + B) * 0.5f;

    public float Length => Vector2.Distance(A, B);

    public Rect2 Bounds => Rect2.Around(A, B, Width * 0.5f);

    /// <summary>The paved surface, extended past both ends so consecutive pieces and junctions join.</summary>
    public Obb2 Surface(float endExtension) => Obb2.AlongSegment(A, B, Width * 0.5f, endExtension);
}

/// <summary>A whole road between two intersections, sampled into a polyline.</summary>
public sealed class RoadEdge
{
    private readonly float[] _cumulative;

    /// <param name="heights">Surface height at each point; all zero when omitted.</param>
    public RoadEdge(ulong id, RoadClass roadClass, float width, DistrictType district, IReadOnlyList<Vector2> points,
        IReadOnlyList<float>? heights = null)
    {
        Id = id;
        Class = roadClass;
        Width = width;
        District = district;
        Points = points;
        Heights = heights ?? new float[points.Count];

        var segments = new RoadSegment[points.Count - 1];
        _cumulative = new float[points.Count];
        for (int k = 0; k < segments.Length; k++)
        {
            segments[k] = new RoadSegment(points[k], points[k + 1], width, roadClass, Hash(id, k), k, Heights[k], Heights[k + 1]);
            _cumulative[k + 1] = _cumulative[k] + segments[k].Length;
        }

        Segments = segments;
        Length = _cumulative[^1];

        var bounds = new Rect2(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        foreach (var p in points)
        {
            bounds = new Rect2(MathF.Min(bounds.MinX, p.X), MathF.Min(bounds.MinZ, p.Y),
                MathF.Max(bounds.MaxX, p.X), MathF.Max(bounds.MaxZ, p.Y));
        }

        Bounds = bounds.Expand(width * 0.5f);
    }

    public ulong Id { get; }
    public RoadClass Class { get; }
    public float Width { get; }
    public DistrictType District { get; }
    public IReadOnlyList<Vector2> Points { get; }
    public IReadOnlyList<float> Heights { get; }
    public IReadOnlyList<RoadSegment> Segments { get; }
    public float Length { get; }
    public Rect2 Bounds { get; }

    /// <summary>The point <paramref name="distance"/> meters along the road, and the road's direction there.</summary>
    public (Vector2 Point, Vector2 Tangent) Sample(float distance)
    {
        distance = Math.Clamp(distance, 0f, Length);
        int k = 0;
        while (k < Segments.Count - 1 && _cumulative[k + 1] < distance) k++;

        var segment = Segments[k];
        var direction = Vector2.Normalize(segment.B - segment.A);
        return (segment.A + direction * (distance - _cumulative[k]), direction);
    }
}

/// <summary>
/// The road network: three jittered lattices (local streets, arterials, highways).
/// Each lattice cell owns the roads leaving its intersection to the east and north,
/// plus at most one diagonal. Intersections wander from the grid, some roads are
/// missing, and roads bow between intersections; for local streets, how much depends
/// on the district. Everything derives from the seed and lattice coordinates, so any
/// chunk can rebuild exactly the roads that touch it.
///
/// Not thread-safe (edge cache), like <see cref="CityGenerator"/>.
/// </summary>
public sealed class RoadNetwork
{
    private const int MaxCachedEdges = 60_000;

    /// <summary>How far around a point the ground is averaged for the highway deck height.</summary>
    private const float HighwaySmoothingRadius = 48f;

    private readonly WorldConfig _config;
    private readonly ulong _seed;
    private readonly DistrictMap _districts;
    private readonly Heightfield _heightfield;
    private readonly ulong _warpSeedX;
    private readonly ulong _warpSeedZ;
    private readonly Dictionary<(RoadClass, int Dir, int I, int J), RoadEdge?> _edgeCache = new();

    public RoadNetwork(WorldConfig config, ulong seed, DistrictMap districts, Heightfield heightfield)
    {
        _config = config;
        _seed = seed;
        _districts = districts;
        _heightfield = heightfield;
        _warpSeedX = Hash(seed, Salt.StreetWarp, 0);
        _warpSeedZ = Hash(seed, Salt.StreetWarp, 1);
    }

    /// <summary>Every road of one class whose paved area touches <paramref name="area"/>.</summary>
    public List<RoadEdge> EdgesNear(Rect2 area, RoadClass roadClass)
    {
        float cell = CellSize(roadClass);
        float margin = cell * 1.5f;
        int i0 = (int)MathF.Floor((area.MinX - margin) / cell), i1 = (int)MathF.Floor((area.MaxX + margin) / cell);
        int j0 = (int)MathF.Floor((area.MinZ - margin) / cell), j1 = (int)MathF.Floor((area.MaxZ + margin) / cell);

        var edges = new List<RoadEdge>();
        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
        for (int dir = 0; dir < 3; dir++)
        {
            var edge = Edge(roadClass, dir, i, j);
            if (edge is not null && edge.Bounds.Overlaps(area)) edges.Add(edge);
        }

        return edges;
    }

    private RoadEdge? Edge(RoadClass roadClass, int dir, int i, int j)
    {
        var key = (roadClass, dir, i, j);
        if (_edgeCache.TryGetValue(key, out var cached)) return cached;

        var edge = BuildEdge(roadClass, dir, i, j);
        if (_edgeCache.Count >= MaxCachedEdges) _edgeCache.Clear();
        _edgeCache[key] = edge;
        return edge;
    }

    private RoadEdge? BuildEdge(RoadClass roadClass, int dir, int i, int j)
    {
        (int I, int J) from, to;
        switch (dir)
        {
            case 0:
                (from, to) = ((i, j), (i + 1, j));
                break;
            case 1:
                (from, to) = ((i, j), (i, j + 1));
                break;
            default:
                if (!TryDiagonal(roadClass, i, j, out from, out to)) return null;
                break;
        }

        var a = Node(roadClass, from.I, from.J);
        var b = Node(roadClass, to.I, to.J);
        var mid = (a + b) * 0.5f;
        var district = _districts.GetDistrict(mid.X, mid.Y);
        var (width, dropChance, curvature) = EdgeRules(roadClass, district);

        ulong id = EdgeId(roadClass, dir, i, j);
        var rng = new Rng(id);
        bool dropped = rng.Chance(dropChance);
        float bow = (rng.NextFloat() - 0.5f) * 2f * curvature;

        // Highways and arterials never dead-end: a link stays if dropping it would strand either end.
        if (dropped && roadClass != RoadClass.Local && dir != 2)
        {
            dropped = OpenLinks(roadClass, from.I, from.J) >= 2 && OpenLinks(roadClass, to.I, to.J) >= 2;
        }

        if (dropped && dir != 2) return null;

        // Local streets that would run alongside an arterial are left out; the arterial serves that frontage.
        if (roadClass == RoadClass.Local && NearArterial(mid, width)) return null;

        float length = Vector2.Distance(a, b);
        var control = mid + Vector2.Normalize(GeometryMath.Perpendicular(b - a)) * (bow * length);
        int pieces = Math.Max(1, (int)MathF.Ceiling(length / SegmentLength(roadClass)));

        var points = new Vector2[pieces + 1];
        var along = new float[pieces + 1];
        for (int k = 0; k <= pieces; k++)
        {
            float t = k / (float)pieces, u = 1f - t;
            points[k] = u * u * a + 2f * u * t * control + t * t * b;
            if (k > 0) along[k] = along[k - 1] + Vector2.Distance(points[k - 1], points[k]);
        }

        var heights = new float[pieces + 1];
        // Height is a function of position alone (one surface for streets, one for highways),
        // so roads that cross or meet always agree on the height where they touch.
        for (int k = 0; k <= pieces; k++)
        {
            heights[k] = roadClass == RoadClass.Highway ? HighwayHeight(points[k]) : StreetHeight(points[k]);
        }

        return new RoadEdge(id, roadClass, width, district, points, heights);
    }

    /// <summary>The street surface height at any point: the natural ground, before terracing.</summary>
    public float StreetHeight(Vector2 point) => _heightfield.Height(point.X, point.Y);

    /// <summary>
    /// The highway deck height at any point: <see cref="WorldConfig.HighwayDeckHeight"/> above the
    /// ground averaged over a wide cross, which smooths out ridges so decks climb gently.
    /// </summary>
    public float HighwayHeight(Vector2 point)
    {
        const float Spread = HighwaySmoothingRadius;
        float sum = _heightfield.Height(point.X, point.Y)
                    + _heightfield.Height(point.X + Spread, point.Y) + _heightfield.Height(point.X - Spread, point.Y)
                    + _heightfield.Height(point.X, point.Y + Spread) + _heightfield.Height(point.X, point.Y - Spread);
        return sum / 5f + _config.HighwayDeckHeight;
    }

    private ulong EdgeId(RoadClass roadClass, int dir, int i, int j) => Hash(_seed, Salt.RoadEdge, (long)roadClass * 4 + dir, i, j);

    /// <summary>How many of the four grid links at an intersection survive the random drop (before any are restored).</summary>
    private int OpenLinks(RoadClass roadClass, int i, int j)
    {
        float dropChance = EdgeRules(roadClass, DistrictType.Slag).DropChance; // constant for highways and arterials
        int open = 0;
        foreach (var (dir, ei, ej) in new[] { (0, i, j), (1, i, j), (0, i - 1, j), (1, i, j - 1) })
        {
            if (!new Rng(EdgeId(roadClass, dir, ei, ej)).Chance(dropChance)) open++;
        }

        return open;
    }


    /// <summary>A cell's optional diagonal, from its southwest to northeast corner or southeast to northwest.</summary>
    private bool TryDiagonal(RoadClass roadClass, int i, int j, out (int I, int J) from, out (int I, int J) to)
    {
        from = to = default;
        float chance = roadClass switch
        {
            RoadClass.Highway => 0f,
            RoadClass.Arterial => 0.15f,
            _ => DiagonalChanceNear(i, j),
        };

        float roll = new Rng(Hash(_seed, Salt.RoadDiagonal, (long)roadClass, i, j)).NextFloat();
        if (roll >= chance) return false;

        (from, to) = roll < chance * 0.5f ? ((i, j), (i + 1, j + 1)) : ((i + 1, j), (i, j + 1));
        return true;
    }

    private float DiagonalChanceNear(int i, int j)
    {
        float cell = _config.LocalCellSize;
        return _districts.GetProfile((i + 1f) * cell, (j + 1f) * cell).DiagonalChance;
    }

    private bool NearArterial(Vector2 point, float localWidth)
    {
        foreach (var arterial in EdgesNear(Rect2.Around(point, point, 40f), RoadClass.Arterial))
        {
            float limit = arterial.Width * 0.5f + localWidth * 0.5f + 8f;
            foreach (var segment in arterial.Segments)
            {
                if (GeometryMath.DistanceToSegment(point, segment.A, segment.B) < limit) return true;
            }
        }

        return false;
    }

    private Vector2 Node(RoadClass roadClass, int i, int j)
    {
        float cell = CellSize(roadClass);
        var basePosition = new Vector2((i + 0.5f) * cell, (j + 0.5f) * cell);
        float jitter = roadClass switch
        {
            RoadClass.Highway => 0.25f,
            RoadClass.Arterial => 0.3f,
            _ => _districts.GetProfile(basePosition.X, basePosition.Y).NodeJitter,
        };

        var rng = new Rng(Hash(_seed, Salt.RoadNode, (long)roadClass, i, j));
        var offset = new Vector2(rng.NextFloat() - 0.5f, rng.NextFloat() - 0.5f) * (2f * jitter * cell);
        var position = basePosition + offset;

        if (roadClass == RoadClass.Local)
        {
            // Bend the whole street grid gently over long distances, so even regular districts drift.
            float w = _config.StreetWarpWavelength, s = _config.StreetWarpStrength;
            position += new Vector2(
                Noise.Value(_warpSeedX, position.X / w, position.Y / w),
                Noise.Value(_warpSeedZ, position.X / w, position.Y / w)) * s;
        }

        return position;
    }

    private (float Width, float DropChance, float Curvature) EdgeRules(RoadClass roadClass, DistrictType district)
    {
        switch (roadClass)
        {
            case RoadClass.Highway:
                return (16f, 0.4f, 0.25f);
            case RoadClass.Arterial:
                return (14f, 0.08f, 0.18f);
            default:
                var profile = DistrictProfile.For(district);
                return (profile.StreetWidth, profile.EdgeDropChance, profile.Curvature);
        }
    }

    private float CellSize(RoadClass roadClass) => roadClass switch
    {
        RoadClass.Highway => _config.HighwayCellSize,
        RoadClass.Arterial => _config.ArterialCellSize,
        _ => _config.LocalCellSize,
    };

    private static float SegmentLength(RoadClass roadClass) => roadClass switch
    {
        RoadClass.Highway => 24f,
        RoadClass.Arterial => 16f,
        _ => 12f,
    };
}
