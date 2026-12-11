using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

public enum RoadClass
{
    Local,
    Arterial,
    Highway,

    /// <summary>A canal: not paved, never driven; it takes a local street's line through a waterfront quarter (see <see cref="RoadNetwork.CanalsNear"/>).</summary>
    Canal,
}

/// <summary>One straight piece of a road's centerline; <see cref="YA"/> and <see cref="YB"/> are the surface heights at its ends.</summary>
public readonly record struct RoadSegment(
    Vector2 A, Vector2 B, float Width, RoadClass Class, ulong Id, int Index, float YA = 0f, float YB = 0f)
{
    public Vector2 Midpoint => (A + B) * 0.5f;

    public float Length => Vector2.Distance(A, B);

    public Rect2 Bounds => Rect2.Around(A, B, Width * 0.5f);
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
public sealed partial class RoadNetwork
{
    private const int MaxCachedEdges = 60_000;

    /// <summary>How far around a point the ground is averaged for the highway deck height.</summary>
    private const float HighwaySmoothingRadius = 48f;

    /// <summary>A dead-end street within this distance ahead of an arterial's centerline runs on to meet it.</summary>
    private const float ArterialReach = 40f;

    /// <summary>A dead-end street that crossed an arterial no more than this far back stops at the crossing instead.</summary>
    private const float StubReach = 40f;

    /// <summary>A dead-end street running beside an arterial, this close to its edge, turns to meet it.</summary>
    private const float SideReach = 24f;

    /// <summary>A street runs on into an arterial only if it meets it at 35° or more (the sine of that).</summary>
    private const float MinMeetingSine = 0.57f;

    /// <summary>Shorter streets (after meeting an arterial) are left out.</summary>
    private const float MinStreetLength = 6f;

    private readonly WorldConfig _config;
    private readonly ulong _seed;
    private readonly DistrictMap _districts;
    private readonly Heightfield _heightfield;
    private readonly ulong _warpSeedX;
    private readonly ulong _warpSeedZ;
    private readonly BoundedCache<(RoadClass, int Dir, int I, int J), RoadEdge?> _edgeCache = new(MaxCachedEdges);
    private readonly BoundedCache<(int Dir, int I, int J), EdgePlan?> _localPlans = new(MaxCachedEdges);
    /// <summary>
    /// Whether a local street running straight from one lattice node to the other is left out (a landmark's ground).
    /// Must not read local streets itself; it is asked while they are being planned.
    /// </summary>
    public Func<Vector2, Vector2, bool>? LocalBlocked { get; set; }

    public RoadNetwork(WorldConfig config, ulong seed, DistrictMap districts, Heightfield heightfield)
    {
        _config = config;
        _seed = seed;
        _districts = districts;
        _heightfield = heightfield;
        _warpSeedX = Hash(seed, Salt.StreetWarp, 0);
        _warpSeedZ = Hash(seed, Salt.StreetWarp, 1);
        _waterSeed = Hash(seed, Salt.Canals, 0);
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

        return _edgeCache.Set(key, BuildEdge(roadClass, dir, i, j));
    }

    /// <summary>The decisions that make an edge exist or not, and its endpoints: everything but its exact shape.</summary>
    private readonly record struct EdgePlan(
        ulong Id, (int I, int J) From, (int I, int J) To, Vector2 A, Vector2 B, DistrictType District, float Width, float Bow);

    private EdgePlan? PlanEdge(RoadClass roadClass, int dir, int i, int j)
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

        // A local street whose line a canal takes is left out: the canal runs there instead.
        if (roadClass == RoadClass.Local && dir != 2 && Canal(dir, i, j) is not null) return null;

        // Local streets that would run alongside an arterial are left out; the arterial serves that frontage.
        if (roadClass == RoadClass.Local && NearArterial(mid, width)) return null;

        // So are those crossing a landmark's ground.
        if (roadClass == RoadClass.Local && LocalBlocked?.Invoke(a, b) == true) return null;

        return new EdgePlan(id, from, to, a, b, district, width, bow);
    }

    private RoadEdge? BuildEdge(RoadClass roadClass, int dir, int i, int j)
    {
        if (PlanEdge(roadClass, dir, i, j) is not { } plan) return null;

        var (a, b) = (plan.A, plan.B);
        float length = Vector2.Distance(a, b);
        var control = (a + b) * 0.5f + Vector2.Normalize(GeometryMath.Perpendicular(b - a)) * (plan.Bow * length);
        int pieces = Math.Max(1, (int)MathF.Ceiling(length / SegmentLength(roadClass)));

        var points = new List<Vector2>(pieces + 1);
        for (int k = 0; k <= pieces; k++)
        {
            float t = k / (float)pieces, u = 1f - t;
            points.Add(u * u * a + 2f * u * t * control + t * t * b);
        }

        // A local street that dead-ends beside an arterial runs on to meet it; one that crosses an
        // arterial and dead-ends just beyond stops at it. Either way it ends in a T on the arterial.
        if (roadClass == RoadClass.Local)
        {
            var lastBefore = points[^1];
            var firstBefore = points[0];
            if (LocalDegree(plan.To) == 1) MeetArterial(points);
            if (LocalDegree(plan.From) == 1)
            {
                points.Reverse();
                MeetArterial(points);
                points.Reverse();
            }

            // A street ending where a canal runs (and not gone on to an arterial) stops short of the canal's wall,
            // unless it runs straight on across it: a bridge. No junction stands in a canal.
            if (points[^1] == lastBefore && IsCanalNode(plan.To) && !RunsOnAcross(dir, plan.To, forward: true)) StopShortOfCanals(points, plan.To, plan.Width);
            if (points[0] == firstBefore && IsCanalNode(plan.From) && !RunsOnAcross(dir, plan.From, forward: false))
            {
                points.Reverse();
                StopShortOfCanals(points, plan.From, plan.Width);
                points.Reverse();
            }

            if (PolylineLength(points) < MinStreetLength) return null;
        }

        var heights = new float[points.Count];
        // Height is a function of position alone (one surface for streets, one for highways),
        // so roads that cross or meet always agree on the height where they touch.
        for (int k = 0; k < points.Count; k++)
        {
            heights[k] = roadClass == RoadClass.Highway ? HighwayHeight(points[k]) : StreetHeight(points[k]);
        }

        return new RoadEdge(plan.Id, roadClass, plan.Width, plan.District, points, heights);
    }

    /// <summary>
    /// How many local streets meet at lattice node (i, j), counting only whether each exists
    /// (never its final shape), so asking never depends on another street's adjustments.
    /// </summary>
    private int LocalDegree((int I, int J) node)
    {
        var (i, j) = node;
        int degree = 0;
        foreach (var (dir, ci, cj) in IncidentLocalEdges(i, j))
        {
            if (LocalPlan(dir, ci, cj) is { } plan && (plan.From == node || plan.To == node)) degree++;
        }

        return degree;
    }

    private static (int Dir, int I, int J)[] IncidentLocalEdges(int i, int j) => new[]
    {
        (0, i, j), (0, i - 1, j), (1, i, j), (1, i, j - 1),
        (2, i, j), (2, i - 1, j - 1), (2, i - 1, j), (2, i, j - 1),
    };

    private EdgePlan? LocalPlan(int dir, int i, int j)
    {
        var key = (dir, i, j);
        if (_localPlans.TryGetValue(key, out var plan)) return plan;
        return _localPlans.Set(key, PlanEdge(RoadClass.Local, dir, i, j));
    }

    /// <summary>
    /// Ends the polyline (at its last point, a dead end) on an arterial's centerline, if one is
    /// close: cut back to where it last crossed one, or else run on straight ahead to one, or
    /// else turn to the nearest one beside it. Left as it is when no arterial is close.
    /// </summary>
    private void MeetArterial(List<Vector2> points)
    {
        var end = points[^1];
        var arterials = EdgesNear(Rect2.Around(end, end, ArterialReach + 16f), RoadClass.Arterial);
        if (arterials.Count == 0) return;

        // 1. Crossed an arterial just before dead-ending: stop at the crossing.
        float limit = MathF.Min(StubReach, PolylineLength(points) * 0.6f), walked = 0f;
        for (int k = points.Count - 1; k > 0 && walked < limit; k--)
        {
            float? cut = null;
            foreach (var arterial in arterials)
            foreach (var s in arterial.Segments)
            {
                if (GeometryMath.SegmentCrossing(points[k - 1], points[k], s.A, s.B) is { } t && (cut is null || t > cut)) cut = t;
            }

            if (cut is { } at)
            {
                var crossing = Vector2.Lerp(points[k - 1], points[k], at);
                if (walked + Vector2.Distance(crossing, points[k]) > limit) return;

                points.RemoveRange(k, points.Count - k);
                points.Add(crossing);
                return;
            }

            walked += Vector2.Distance(points[k - 1], points[k]);
        }

        // 2. Heading for an arterial: run on straight ahead to its centerline, unless it would
        //    meet it at a glancing angle and leave a long sliver of ground between the two.
        var heading = Vector2.Normalize(end - points[^2]);
        var ray = end + heading * ArterialReach;
        float? nearest = null;
        float nearestSine = 0f;
        foreach (var arterial in arterials)
        foreach (var s in arterial.Segments)
        {
            if (GeometryMath.SegmentCrossing(end, ray, s.A, s.B) is not { } t || (nearest is not null && t >= nearest)) continue;

            var along = Vector2.Normalize(s.B - s.A);
            nearest = t;
            nearestSine = MathF.Abs(heading.X * along.Y - heading.Y * along.X);
        }

        if (nearest is { } ahead && nearestSine >= MinMeetingSine)
        {
            ExtendTo(points, Vector2.Lerp(end, ray, ahead));
            return;
        }

        // 3. Beside an arterial (heading along it, not away from it): turn to meet it.
        Vector2? target = null;
        float best = float.MaxValue;
        foreach (var arterial in arterials)
        foreach (var s in arterial.Segments)
        {
            var p = GeometryMath.ClosestOnSegment(end, s.A, s.B);
            float gap = Vector2.Distance(end, p) - arterial.Width * 0.5f;
            if (gap < best)
            {
                best = gap;
                target = p;
            }
        }

        if (target is { } side && best <= SideReach && Vector2.Dot(Vector2.Normalize(side - end), heading) > -0.2f)
        {
            ExtendTo(points, side);
        }
    }

    private static void TrimEnd(List<Vector2> points, float distance)
    {
        while (points.Count > 1 && distance > 0f)
        {
            float last = Vector2.Distance(points[^2], points[^1]);
            if (last > distance)
            {
                points[^1] = Vector2.Lerp(points[^1], points[^2], distance / last);
                return;
            }

            distance -= last;
            points.RemoveAt(points.Count - 1);
        }
    }

    /// <summary>Adds a straight run from the polyline's last point to <paramref name="target"/>, in local-street-sized pieces.</summary>
    private static void ExtendTo(List<Vector2> points, Vector2 target)
    {
        var end = points[^1];
        float length = Vector2.Distance(end, target);
        if (length < 0.05f) return;

        int pieces = Math.Max(1, (int)MathF.Ceiling(length / SegmentLength(RoadClass.Local)));
        for (int k = 1; k <= pieces; k++) points.Add(Vector2.Lerp(end, target, k / (float)pieces));
    }

    private static float PolylineLength(List<Vector2> points)
    {
        float length = 0f;
        for (int k = 1; k < points.Count; k++) length += Vector2.Distance(points[k - 1], points[k]);
        return length;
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
                return (26f, 0.4f, 0.25f);
            case RoadClass.Arterial:
                return (22f, 0.08f, 0.18f);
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
