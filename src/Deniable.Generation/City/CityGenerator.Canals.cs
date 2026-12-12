using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// Canals (<see cref="RoadNetwork.CanalsNear"/>): channels dug under the ground. Each is a straight strip from node to
/// node, and wherever two or more meet there is a round pool, like a street junction's pad. A canal that no other meets
/// at a node stops short of the streets there. The ground they take together, strips and pools, has one outline, and
/// everything along its edge follows it (.Canals.Outline.cs): the walls, the towpath quays at their feet, the parapets.
/// Water and bed fill the whole of it at each canal's level; a pool stands at the lowest level meeting it, and higher
/// canals end in a weir. Steps, boats, outfalls, the promenade and lamps are in .Canals.Dressing.cs, bridges in
/// .Bridges.cs.
/// </summary>
public sealed partial class CityGenerator
{
    /// <summary>A street's slab over a canal: thin, so the towpaths pass under it.</summary>
    private const float BridgeSlab = 1f;

    /// <summary>The concrete under a canal's (or pool's) water.</summary>
    private const float CanalBedThickness = 0.6f;

    /// <summary>A weir's top stands this far over the water it holds back.</summary>
    private const float CanalWeirLip = 0.06f;

    /// <summary>A bridge's soffit top, from the street surface: a centimeter up into the slab's underside (paving 3 cm
    /// under the surface, then <see cref="BridgeSlab"/> thick), so the two share no more than that of their sides.</summary>
    private const float SoffitLift = -BridgeSlab - 0.02f;

    /// <summary>The landing at the top of a flight of steps up a canal wall.</summary>
    private const float CanalLanding = 1.6f;

    /// <summary>The paved promenade along the top of each wall.</summary>
    private const float PromenadeWidth = 3.4f;

    /// <summary>Sides of a junction pool's polygon (within half a percent of a circle).</summary>
    private const int PoolSides = 32;

    /// <summary>Where canals end: a pool where two or more meet (as wide as the widest, at the lowest level of them, its
    /// polygon turned to the first), or the terminus of one.</summary>
    private sealed record CanalNode(Vector2 Point, List<(RoadEdge Canal, Vector2 Out)> Canals, float Radius, float Level, float Yaw)
    {
        public bool Terminus => Canals.Count == 1;

        public bool Pool => Canals.Count > 1;

        public float Floor => Level - RoadNetwork.CanalDepth - CanalBedThickness;
    }

    /// <summary>A canal as dug: its strip from <see cref="Start"/> to <see cref="End"/> (stopped short at a terminus), out
    /// to its walls' outer faces (<see cref="Half"/>), its water level and its end nodes.</summary>
    private sealed record CanalPlan(RoadEdge Canal, Vector2 Start, Vector2 End, float WaterHalf, float Half, float Level, CanalNode From, CanalNode To)
    {
        public Vector2 Along => Vector2.Normalize(End - Start);

        public Obb2 Strip => Obb2.AlongSegment(Start, End, Half, 0f);

        public float Floor => Level - RoadNetwork.CanalDepth - CanalBedThickness;

        public float QuayTop => Level + RoadNetwork.CanalQuayRise;

        /// <summary>Whether the canal ends at <paramref name="node"/> above the pool there, behind a weir.</summary>
        public bool StepsDownAt(CanalNode node) => node.Pool && Level > node.Level + 0.01f;

        /// <summary>How far from a pool's center the canal's strip leaves it (where a weir stands).</summary>
        public float LeavesPool(CanalNode node) => MathF.Sqrt(MathF.Max(0f, node.Radius * node.Radius - Half * Half));
    }

    /// <summary>One of the shapes the canals' ground is made of: a canal's strip or one strip of a pool's polygon, with
    /// its water level. Ordered by <see cref="Key"/>, so every column lists them alike.</summary>
    private readonly record struct CanalArea(Obb2 Box, float Level, (int Kind, ulong Id, int Part) Key);

    private readonly BoundedCache<ulong, CanalPlan?> _canalPlans = new(4_000);
    private readonly BoundedCache<(float, float), CanalNode> _canalNodes = new(4_000);

    /// <summary>A canal's water half width, from the width its plan gave it. (Equal to <see cref="RoadNetwork.CanalWaterHalf"/>
    /// of its district up to the last bit, but that bit decides which ground triangles its cut edges split: changing the
    /// formula changes the ground mesh.)</summary>
    private static float WaterHalfOf(RoadEdge canal) => canal.Width * 0.5f - 1f - RoadNetwork.CanalQuay - RoadNetwork.CanalWall;

    /// <summary>The canals meeting at a lattice node.</summary>
    private CanalNode CanalNodeAt(Vector2 p)
    {
        if (_canalNodes.TryGetValue((p.X, p.Y), out var cached)) return cached;

        var meeting = new List<(RoadEdge Canal, Vector2 Out)>();
        foreach (var c in Roads.CanalsNear(Rect2.Around(p, p, 1f)))
        {
            if (c.Points[0] == p) meeting.Add((c, Vector2.Normalize(c.Points[1] - p)));
            else if (c.Points[^1] == p) meeting.Add((c, Vector2.Normalize(c.Points[^2] - p)));
        }

        meeting.Sort((x, y) => x.Canal.Id.CompareTo(y.Canal.Id));
        float level = meeting.Min(m => m.Canal.Heights[0]);
        float radius = RoadNetwork.CanalPoolRadius(meeting);
        float yaw = MathF.Atan2(meeting[0].Out.Y, meeting[0].Out.X);
        return _canalNodes.Set((p.X, p.Y), new CanalNode(p, meeting, radius, level, yaw));
    }

    /// <summary>A canal's plan, or null where stopping short of the streets at its termini leaves too little of it.</summary>
    private CanalPlan? PlanOf(RoadEdge canal)
    {
        if (_canalPlans.TryGetValue(canal.Id, out var cached)) return cached;

        float waterHalf = WaterHalfOf(canal), half = RoadNetwork.CanalHalf(waterHalf);
        var from = CanalNodeAt(canal.Points[0]);
        var to = CanalNodeAt(canal.Points[^1]);
        float length = Vector2.Distance(canal.Points[0], canal.Points[^1]);
        var along = (canal.Points[^1] - canal.Points[0]) / length;
        float a = from.Terminus ? TerminusRetreat(canal, from, half) : 0f;
        float b = length - (to.Terminus ? TerminusRetreat(canal, to, half) : 0f);
        var plan = b - a < 4f
            ? null
            : new CanalPlan(canal, canal.Points[0] + along * a, canal.Points[0] + along * b, waterHalf, half, canal.Heights[0], from, to);
        return _canalPlans.Set(canal.Id, plan);
    }

    /// <summary>
    /// How far back from its terminus a canal stops: until a 2 m slice of it, full width, is clear of every street there
    /// (with its sidewalks and half a meter), so the junction at the node stays on solid ground.
    /// </summary>
    private float TerminusRetreat(RoadEdge canal, CanalNode node, float half)
    {
        var own = node.Canals[0].Out;
        var yaw = MathF.Atan2(own.Y, own.X);
        var near = Rect2.Around(node.Point, node.Point, 60f);
        var streets = Roads.EdgesNear(near, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(near, RoadClass.Arterial));
        float length = Vector2.Distance(canal.Points[0], canal.Points[^1]);
        for (float t = 1f; t < length - 2f; t += 1f)
        {
            var slice = new Obb2(node.Point + own * (t + 1f), new Vector2(1f, half), yaw);
            if (!TouchesStreet(slice, streets)) return t;
        }

        return length; // no room left: no canal
    }

    /// <summary>A pool's polygon: <see cref="PoolSides"/>/2 strips turned in equal steps from its yaw, each as long as
    /// the given (inner) radius either way and as wide as one side, covering exactly the polygon.</summary>
    private static IEnumerable<Obb2> PoolStrips(CanalNode node, float radius)
    {
        float halfSide = radius * MathF.Tan(MathF.PI / PoolSides);
        for (int k = 0; k < PoolSides / 2; k++) yield return new Obb2(node.Point, new Vector2(radius, halfSide), node.Yaw + k * 2f * MathF.PI / PoolSides);
    }

    /// <summary>The canals' shapes near <paramref name="area"/>: each canal's strip and each pool's strips, in a fixed order.</summary>
    private List<CanalArea> CanalAreasNear(Rect2 area)
    {
        var areas = new List<CanalArea>();
        var pools = new HashSet<(float, float)>();
        foreach (var canal in Roads.CanalsNear(area))
        {
            if (PlanOf(canal) is not { } plan) continue;
            areas.Add(new CanalArea(plan.Strip, plan.Level, (0, canal.Id, 0)));
            foreach (var node in new[] { plan.From, plan.To })
            {
                if (!node.Pool || !pools.Add((node.Point.X, node.Point.Y))) continue;
                ulong id = ((ulong)BitConverter.SingleToUInt32Bits(node.Point.X) << 32) | BitConverter.SingleToUInt32Bits(node.Point.Y);
                int part = 0;
                foreach (var strip in PoolStrips(node, node.Radius)) areas.Add(new CanalArea(strip, node.Level, (1, id, part++)));
            }
        }

        areas.Sort((x, y) => x.Key.CompareTo(y.Key));
        return areas;
    }

    /// <summary>The ground a canal takes (out to its walls' outer faces): its strip, and the pools at its ends.</summary>
    private IEnumerable<Obb2> CanalGround(RoadEdge canal)
    {
        if (PlanOf(canal) is not { } plan) yield break;
        yield return plan.Strip;
        foreach (var node in new[] { plan.From, plan.To })
        {
            if (!node.Pool) continue;
            foreach (var strip in PoolStrips(node, node.Radius)) yield return strip;
        }
    }

    /// <summary>The ground canals near <paramref name="area"/> take (out to their walls' outer faces): their strips and pools.</summary>
    public List<Obb2> CanalGroundNear(Rect2 area) => Roads.CanalsNear(area).SelectMany(CanalGround).ToList();

    /// <summary>Whether a footprint reaches into a canal (its water, quays or walls).</summary>
    private bool OnCanal(Obb2 footprint)
    {
        foreach (var canal in Roads.CanalsNear(footprint.Bounds()))
        foreach (var ground in CanalGround(canal))
        {
            if (ground.Overlaps(footprint, 0f)) return true;
        }

        return false;
    }

    /// <summary>Street slabs over a canal (any part of them, as the soffits under them see it) become thin, so the towpaths
    /// pass under the bridge.</summary>
    private void ThinStreetsOverCanals(List<Block> blocks, List<RoadEdge> canals)
    {
        if (canals.Count == 0) return;
        var ground = canals.SelectMany(CanalGround).Select(g => g.Shrink(0.01f)).ToList();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (!b.IsDraped || b.Kind is not (BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median)) continue;
            if (!ground.Any(g => g.Overlaps(b.Footprint, 0f))) continue;
            blocks[i] = Block.Draped(b.Footprint, b.Tops, BridgeSlab, b.Kind) with { Style = b.Style };
        }
    }

    /// <summary>
    /// The street decks near a column (streets as laid, square-ended, and their junctions' pads), queried well beyond it
    /// so which of them covers a point never depends on which column asks.
    /// </summary>
    private sealed class StreetDecks
    {
        private readonly List<RoadEdge> _streets;
        private readonly List<(Vector2 Center, float Radius)> _pads;
        private readonly float _setback;

        public StreetDecks(RoadNetwork roads, Rect2 chunk, float setback)
        {
            var near = chunk.Expand(48f);
            _streets = roads.EdgesNear(near, RoadClass.Local);
            _streets.AddRange(roads.EdgesNear(near, RoadClass.Arterial));
            _setback = setback;
            var pads = new Dictionary<Vector2, float>();
            foreach (var e in _streets)
            foreach (var end in new[] { e.Points[0], e.Points[^1] })
            {
                pads[end] = MathF.Max(pads.GetValueOrDefault(end), e.Width * 0.5f + setback);
            }

            _pads = pads.Select(kv => (kv.Key, kv.Value)).ToList();
        }

        public List<RoadEdge> Streets => _streets;

        /// <summary>Whether a street's deck (out to its sidewalks' edges, plus <paramref name="margin"/>) covers <paramref name="p"/>.</summary>
        public bool Over(Vector2 p, float margin)
        {
            foreach (var e in _streets)
            {
                float half = e.Width * 0.5f + _setback + margin;
                if (!e.Bounds.Expand(half).Contains(p)) continue;
                foreach (var s in e.Segments)
                {
                    var d = s.B - s.A;
                    float length = d.Length();
                    if (length < 1e-4f) continue;
                    d /= length;
                    var r = p - s.A;
                    float t = Vector2.Dot(r, d);
                    if (t >= 0f && t <= length && MathF.Abs(r.X * d.Y - r.Y * d.X) <= half) return true;
                }
            }

            foreach (var (center, radius) in _pads)
            {
                if (Vector2.DistanceSquared(p, center) <= (radius + margin) * (radius + margin)) return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Every canal's water and bed this column owns (a canal's in pieces as long as the outline's cells, each by its
    /// middle; a pool's by its node), the weirs, and the outline's walls, quays and parapets, then the dressing along them.
    /// </summary>
    private void AddCanals(List<Block> blocks, Rect2 chunk, List<RoadEdge> canals, List<RoadEdge> streets)
    {
        var areas = CanalAreasNear(chunk.Expand(32f));
        if (areas.Count == 0) return;
        var decks = new StreetDecks(Roads, chunk, Config.StreetSetback);
        var plans = Roads.CanalsNear(chunk.Expand(32f)).Select(PlanOf).OfType<CanalPlan>().ToList();
        var pools = new HashSet<(float, float)>();
        foreach (var plan in plans)
        {
            AddCanalWater(blocks, chunk, plan);
            foreach (var node in new[] { plan.From, plan.To })
            {
                if (node.Pool && chunk.Contains(node.Point) && pools.Add((node.Point.X, node.Point.Y))) AddPoolWater(blocks, node);
            }
        }

        var steps = plans.SelectMany(p => PlanCanalSteps(p, areas, decks)).ToList();
        var outline = CanalOutline(areas);
        AddCanalEdges(blocks, chunk, outline, decks, steps);
        AddCanalDressing(blocks, chunk, plans, areas, outline, decks, steps, streets);
    }

    /// <summary>
    /// A canal's water and bed, in pieces as long as the outline's cells, cut half a cell off them (inside its walls: 5 cm in from the outline, off the plane of the walls'
    /// outer faces), from where it leaves the pool at either end if it stands higher than the pool (a weir across it
    /// there), else from the node, or from just inside the wall at a terminus.
    /// </summary>
    private void AddCanalWater(List<Block> blocks, Rect2 chunk, CanalPlan plan)
    {
        var canal = plan.Canal;
        var origin = canal.Points[0];
        float length = Vector2.Distance(origin, canal.Points[^1]);
        var along = (canal.Points[^1] - origin) / length;
        float startAt = Vector2.Dot(plan.Start - origin, along), endAt = Vector2.Dot(plan.End - origin, along);
        // (Behind a weir the water starts 2.5 cm inside it: off the plane of the weir's face and of the pool's quays, which
        // end where the canal leaves the pool. Into a pool at its level, it runs 3 cm past the node: the pool's sides are cut
        // into cells there.)
        float from = plan.From.Terminus ? startAt + 0.05f : plan.StepsDownAt(plan.From) ? plan.LeavesPool(plan.From) - 0.025f : -0.03f;
        float to = plan.To.Terminus ? endAt - 0.05f : plan.StepsDownAt(plan.To) ? length - plan.LeavesPool(plan.To) + 0.025f : length + 0.03f;
        float bed = plan.Level - RoadNetwork.CanalDepth;
        float grid = Vector2.Dot((plan.Start + plan.End) * 0.5f - origin, along) + OutlineCell * 0.5f; // (half a cell off the quays' cells)
        for (int k = (int)MathF.Floor((from - grid) / OutlineCell); grid + k * OutlineCell < to; k++)
        {
            float s0 = MathF.Max(grid + k * OutlineCell, from), s1 = MathF.Min(grid + (k + 1) * OutlineCell, to);
            if (s1 - s0 < 0.01f || !chunk.Contains(origin + along * ((s0 + s1) * 0.5f))) continue;
            var water = Obb2.AlongSegment(origin + along * s0, origin + along * s1, plan.Half - 0.05f, 0f);
            Add(blocks, water, plan.Floor, bed, BlockKind.Ledge);
            Add(blocks, water, bed, plan.Level, BlockKind.Water);
        }

        // Weirs: from the pool's floor to just over the canal's water, across between its walls (its quays stand on it).
        foreach (var (node, dir) in new[] { (plan.From, 1f), (plan.To, -1f) })
        {
            if (!plan.StepsDownAt(node)) continue;
            var start = dir > 0f ? origin : canal.Points[^1];
            float d = plan.LeavesPool(node);
            var weir = Obb2.AlongSegment(start + along * (dir * (d - 0.05f)), start + along * (dir * (d + RoadNetwork.CanalWall)), plan.Half - RoadNetwork.CanalWall, 0f);
            if (chunk.Contains(weir.Center)) Add(blocks, weir, node.Floor, plan.Level + CanalWeirLip, BlockKind.RetainingWall);
        }
    }

    /// <summary>A pool's water and bed, 5 cm in from its outline.</summary>
    private static void AddPoolWater(List<Block> blocks, CanalNode node)
    {
        float bed = node.Level - RoadNetwork.CanalDepth;
        foreach (var strip in PoolStrips(node, node.Radius - 0.05f))
        {
            Add(blocks, strip, node.Floor, bed, BlockKind.Ledge);
            Add(blocks, strip, bed, node.Level, BlockKind.Water);
        }
    }

    /// <summary>Whether any part of an area comes within a street's sidewalks (with half a meter to spare).</summary>
    private bool TouchesStreet(Obb2 area, List<RoadEdge> streets)
    {
        var points = area.Corners().Append(area.Center).ToArray();
        foreach (var e in streets)
        {
            if (!e.Bounds.Expand(e.Width + 30f).Contains(area.Center)) continue;
            float keep = e.Width * 0.5f + Config.StreetSetback + 0.5f;
            foreach (var sg in e.Segments)
            foreach (var p in points)
            {
                if (GeometryMath.DistanceToSegment(p, sg.A, sg.B) < keep) return true;
            }
        }

        return false;
    }
}
