using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Canals, planned on the street lattice like local streets (see CanalsNear), and the rules streets follow where they
// meet them (RunsOnAcross, StopShortOfCanals). Their geometry is built in CityGenerator.Canals.cs.
public sealed partial class RoadNetwork
{
    private readonly BoundedCache<(int Dir, int I, int J), RoadEdge?> _canals = new(MaxCachedEdges);
    private readonly BoundedCache<(int Dir, int I, int J), RoadEdge?> _canalCandidates = new(MaxCachedEdges);

    /// <summary>Two canals meeting at a node at less than this angle between them make a thin spit of land between
    /// tall walls: the weaker of the two is left out (<see cref="TooSharp"/>).</summary>
    private static readonly float CanalMinMeetingCos = MathF.Cos(55f * MathF.PI / 180f);

    private readonly ulong _waterSeed;

    /// <summary>Canal cross-section: water half width by district, quays either side, and the walls behind them.</summary>
    public const float CanalQuay = 2.4f, CanalWall = 0.6f;

    /// <summary>The water lies this far under the lowest ground along a canal (rounded down to a meter): room for a quay
    /// 0.9 m over the water and over 2 m of headroom under the bridges.</summary>
    public const float CanalDrop = 4.8f;

    /// <summary>The quays stand this far over the water; the water is this deep.</summary>
    public const float CanalQuayRise = 0.9f, CanalDepth = 1.2f;

    /// <summary>Chance a lattice row or column is a canal line where the waterfront quarters are.</summary>
    private const float CanalLineChance = 0.5f;

    /// <summary>How big the waterfront quarters are (the wavelength of their noise).</summary>
    private const float CanalQuarterScale = 1400f;

    /// <summary>Canals keep to low ground, and to edges whose ends differ by no more than this.</summary>
    private const float CanalMaxGround = 18f, CanalMaxRise = 6f;

    /// <summary>How far back from a canal node a street that dead-ends there stops.</summary>
    private const float CanalReach = 14f;

    /// <summary>A canal's water half width in a district (the Market's are narrowest, the Industrial docks widest).</summary>
    public static float CanalWaterHalf(DistrictType district) => district switch
    {
        DistrictType.Market => 4.5f,
        DistrictType.Industrial => 7.5f,
        DistrictType.CorpCore => 6.5f,
        _ => 5.5f,
    };

    /// <summary>From a canal's centerline to the outside of its walls.</summary>
    public static float CanalHalf(float waterHalf) => waterHalf + CanalQuay + CanalWall;

    /// <summary>
    /// Canals touching <paramref name="area"/>. A canal takes the line of a local street (row or column of the
    /// lattice, node to node, straight) in a waterfront quarter: a low-frequency noise over the city, more of it in
    /// the Market and the Industrial docks, less in Corp Core. Only some lines in a quarter are canals, only over
    /// low ground, never alongside an arterial. Its <see cref="RoadEdge.Width"/> is its full width, walls and a meter
    /// more; its <see cref="RoadEdge.Heights"/> hold its water level.
    /// </summary>
    public List<RoadEdge> CanalsNear(Rect2 area)
    {
        float cell = _config.LocalCellSize;
        float margin = cell * 1.5f;
        int i0 = (int)MathF.Floor((area.MinX - margin) / cell), i1 = (int)MathF.Floor((area.MaxX + margin) / cell);
        int j0 = (int)MathF.Floor((area.MinZ - margin) / cell), j1 = (int)MathF.Floor((area.MaxZ + margin) / cell);
        var canals = new List<RoadEdge>();
        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
        for (int dir = 0; dir < 2; dir++)
        {
            if (Canal(dir, i, j) is { } canal && canal.Bounds.Overlaps(area)) canals.Add(canal);
        }

        return canals;
    }

    /// <summary>The canal on lattice edge (dir, i, j) (dir 0 east, 1 north), or null.</summary>
    public RoadEdge? Canal(int dir, int i, int j)
    {
        var key = (dir, i, j);
        if (_canals.TryGetValue(key, out var cached)) return cached;
        var candidate = CanalCandidate(dir, i, j);
        return _canals.Set(key, candidate is null || TooSharp(dir, i, j, candidate) ? null : candidate);
    }

    /// <summary>The canal lattice edge (dir, i, j) would carry, before canals meeting too sharply are thinned out.</summary>
    private RoadEdge? CanalCandidate(int dir, int i, int j)
    {
        var key = (dir, i, j);
        if (_canalCandidates.TryGetValue(key, out var cached)) return cached;
        return _canalCandidates.Set(key, PlanCanal(dir, i, j));
    }

    /// <summary>
    /// Whether a candidate canal meets another candidate at either end at less than 55° and is the weaker of the two (by
    /// its own roll). Decided from candidates only, never from which canals survive, so there is no cycle.
    /// </summary>
    private bool TooSharp(int dir, int i, int j, RoadEdge canal)
    {
        float weight = new Rng(Hash(_seed, Salt.Canals, 30 + dir, i, j)).NextFloat();
        var to = dir == 0 ? (i + 1, j) : (i, j + 1);
        foreach (var (ni, nj) in new[] { (i, j), to })
        {
            var node = Node(RoadClass.Local, ni, nj);
            var mine = canal.Points[0] == node ? canal.Points[^1] - node : canal.Points[0] - node;
            mine = Vector2.Normalize(mine);
            foreach (var (od, oi, oj) in new[] { (0, ni, nj), (0, ni - 1, nj), (1, ni, nj), (1, ni, nj - 1) })
            {
                if (od == dir && oi == i && oj == j) continue;
                if (CanalCandidate(od, oi, oj) is not { } other) continue;
                var theirs = Vector2.Normalize(other.Points[0] == node ? other.Points[^1] - node : other.Points[0] - node);
                if (Vector2.Dot(mine, theirs) <= CanalMinMeetingCos) continue;
                float rival = new Rng(Hash(_seed, Salt.Canals, 30 + od, oi, oj)).NextFloat();
                if (weight < rival || (weight == rival && (dir, i, j).CompareTo((od, oi, oj)) < 0)) return true;
            }
        }

        return false;
    }

    private RoadEdge? PlanCanal(int dir, int i, int j)
    {
        int line = dir == 0 ? j : i;
        if (!new Rng(Hash(_seed, Salt.Canals, dir + 1, line)).Chance(CanalLineChance)) return null;

        var from = (i, j);
        var to = dir == 0 ? (i + 1, j) : (i, j + 1);
        var a = Node(RoadClass.Local, from.Item1, from.Item2);
        var b = Node(RoadClass.Local, to.Item1, to.Item2);
        var mid = (a + b) * 0.5f;
        var district = _districts.GetDistrict(mid.X, mid.Y);
        float threshold = district switch
        {
            DistrictType.Market or DistrictType.Industrial => 0.05f,
            DistrictType.CorpCore => 0.3f,
            DistrictType.Slag => 0.2f,
            _ => 0.15f,
        };
        if (Noise.Value(_waterSeed, mid.X / CanalQuarterScale, mid.Y / CanalQuarterScale) < threshold) return null;

        float ha = _heightfield.Height(a.X, a.Y), hb = _heightfield.Height(b.X, b.Y);
        if (MathF.Max(ha, hb) > CanalMaxGround || MathF.Abs(ha - hb) > CanalMaxRise) return null;

        float waterHalf = CanalWaterHalf(district);
        float half = CanalHalf(waterHalf);
        // Not along an arterial, and its ends (where streets stop short of it or bridge it) well clear of them, so no
        // street ever meets an arterial over a canal.
        if (NearArterial(mid, half * 2f) || NearArterial(a, half * 2f + 16f) || NearArterial(b, half * 2f + 16f)) return null;
        // Like local streets, canals give way to landmarks (whose plans never read canals).
        if (LocalBlocked?.Invoke(a, b) == true) return null;

        // The water: under the lowest ground along it and round both its ends.
        float low = float.MaxValue;
        float length = Vector2.Distance(a, b);
        var along = (b - a) / length;
        var side = new Vector2(-along.Y, along.X);
        int steps = Math.Max(2, (int)MathF.Ceiling(length / 6f));
        for (int k = 0; k <= steps; k++)
        {
            var p = Vector2.Lerp(a, b, k / (float)steps);
            foreach (float s in new[] { -half - 1f, 0f, half + 1f }) low = MathF.Min(low, _heightfield.Height(p.X + side.X * s, p.Y + side.Y * s));
        }

        foreach (var node in new[] { a, b })
        for (int k = 0; k < 8; k++)
        {
            float t = k * MathF.PI / 4f;
            low = MathF.Min(low, _heightfield.Height(node.X + MathF.Cos(t) * (half + 2f), node.Y + MathF.Sin(t) * (half + 2f)));
        }

        float level = MathF.Floor(low) - CanalDrop;

        int pieces = Math.Max(1, (int)MathF.Ceiling(length / 16f));
        var points = new List<Vector2>(pieces + 1);
        for (int k = 0; k <= pieces; k++) points.Add(Vector2.Lerp(a, b, k / (float)pieces));
        var levels = Enumerable.Repeat(level, points.Count).ToArray();
        return new RoadEdge(Hash(_seed, Salt.Canals, 10 + dir, i, j), RoadClass.Canal, (half + 1f) * 2f, district, points, levels);
    }

    /// <summary>
    /// Whether the local street along lattice direction <paramref name="dir"/> carries on straight past
    /// <paramref name="node"/> (the next street on its line, beyond the node, exists). Diagonals never do.
    /// </summary>
    private bool RunsOnAcross(int dir, (int I, int J) node, bool forward)
    {
        if (dir == 2) return false;
        var (i, j) = node;
        if (!forward)
        {
            if (dir == 0) i--;
            else j--;
        }

        return LocalPlan(dir, i, j) is not null;
    }

    /// <summary>
    /// Cuts a street ending at a canal node back until its end (with its sidewalks and a meter to spare) is clear of
    /// every canal meeting there: at least <see cref="CanalReach"/>, more where it meets them at a slant.
    /// </summary>
    private void StopShortOfCanals(List<Vector2> points, (int I, int J) node, float width)
    {
        var (i, j) = node;
        var canals = new[] { Canal(0, i, j), Canal(0, i - 1, j), Canal(1, i, j), Canal(1, i, j - 1) }.OfType<RoadEdge>().ToList();
        TrimEnd(points, CanalReach);
        for (int k = 0; k < 20 && points.Count > 1; k++)
        {
            var end = points[^1];
            bool clear = canals.All(c => c.Segments.All(sg =>
                GeometryMath.DistanceToSegment(end, sg.A, sg.B) >= c.Width * 0.5f + width * 0.5f + 4f)); // (its 3 m sidewalks and a meter)
            if (clear) break;
            TrimEnd(points, 2f);
        }
    }

    /// <summary>Whether canals meet at lattice node (i, j): two or more. (Where only one ends, it stops short of the streets
    /// there, which meet as usual.)</summary>
    private bool IsCanalNode((int I, int J) node)
    {
        var (i, j) = node;
        int count = (Canal(0, i, j) is null ? 0 : 1) + (Canal(0, i - 1, j) is null ? 0 : 1) + (Canal(1, i, j) is null ? 0 : 1) + (Canal(1, i, j - 1) is null ? 0 : 1);
        return count >= 2;
    }

    /// <summary>Removes <paramref name="distance"/> meters from the polyline's end (keeping at least its first point and a little).</summary>
}
