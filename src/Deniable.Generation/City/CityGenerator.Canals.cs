using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// Canals (<see cref="RoadNetwork.CanalsNear"/>): each a channel dug under the ground between concrete walls, water
/// at its level with a quay along either side just over it, steps down from the street level now and then, a parapet
/// along the top of each wall. Where canals meet, turn sharply, end or change level, a square basin at the node
/// (walled where no canal leaves it), a weir where the water steps down. Streets crossing a canal become bridges:
/// their slabs thin over the water, a soffit under them, railings along their sidewalks. Boats moored at the quays,
/// lamps and a paved promenade along the top, outfall pipes in the walls.
/// </summary>
public sealed partial class CityGenerator
{
    /// <summary>A street's slab over a canal: thin, so the towpaths pass under it.</summary>
    private const float BridgeSlab = 1f;

    /// <summary>A canal at a node runs straight on (no basin) if it turns by no more than this (radians) and keeps its level and width.</summary>
    private const float CanalStraightTurn = 0.45f;

    /// <summary>The concrete under a canal's (or basin's) water.</summary>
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

    /// <summary>Where a canal meets its node: a basin (square) or straight on into the next canal.</summary>
    /// <remarks>A node only one canal reaches is its <see cref="Terminus"/>: no basin, the canal stops short of the streets
    /// meeting there and ends in a wall.</remarks>
    private sealed record CanalNode(Vector2 Point, bool Basin, Obb2 Square, float Level, List<(RoadEdge Canal, Vector2 Out)> Canals)
    {
        public bool Terminus => Canals.Count == 1;

        /// <summary>Exactly two canals running straight on through the node: their pieces end on it, and the outside of
        /// the bend between them is filled by a wedge (<see cref="AddCanalJoint"/>).</summary>
        public bool Straight => !Basin && Canals.Count == 2;

        /// <summary>Half the turn from one canal into the other at a straight joint.</summary>
        public float HalfTurn => Straight ? MathF.Acos(Math.Clamp(Vector2.Dot(-Canals[0].Out, Canals[1].Out), -1f, 1f)) * 0.5f : 0f;

        /// <summary>Toward the outside of the bend at a straight joint.</summary>
        public Vector2 Outside
        {
            get
            {
                var sum = Canals[0].Out + Canals[1].Out;
                return sum.LengthSquared() < 1e-8f ? GeometryMath.Perpendicular(Canals[0].Out) : -Vector2.Normalize(sum);
            }
        }
    }

    /// <summary>A canal's pieces between its ends (trimmed at basins, run on at straight joints), and its ends' nodes.</summary>
    private sealed record CanalShape(RoadEdge Canal, float WaterHalf, float Half, float Level, CanalNode Start, CanalNode End,
        List<(Obb2 Frame, int Index)> Pieces)
    {
        /// <summary>Whether the piece on segment <paramref name="index"/> is the first. (A trim may take the whole of an
        /// end segment, so the first piece need not be on segment 0.)</summary>
        public bool IsFirst(int index) => Pieces.Count > 0 && index == Pieces[0].Index;

        /// <summary>Whether the piece on segment <paramref name="index"/> is the last.</summary>
        public bool IsLast(int index) => Pieces.Count > 0 && index == Pieces[^1].Index;

        public bool StartsAtTerminus(int index) => Start.Terminus && IsFirst(index);

        public bool EndsAtTerminus(int index) => End.Terminus && IsLast(index);

        /// <summary>Whether the piece on segment <paramref name="index"/> ends (at its start, or its end) on a basin lower
        /// than the canal, over a weir.</summary>
        public bool StepsDownAtStart(int index) => Start.Basin && Level > Start.Level + 0.01f && IsFirst(index);

        public bool StepsDownAtEnd(int index) => End.Basin && Level > End.Level + 0.01f && IsLast(index);
    }

    private readonly BoundedCache<ulong, CanalShape> _canalShapes = new(4_000);
    private readonly BoundedCache<(float, float), CanalNode> _canalNodes = new(4_000);

    /// <summary>A canal's water half width, from the width its plan gave it. (Equal to <see cref="RoadNetwork.CanalWaterHalf"/>
    /// of its district up to the last bit, but that bit decides which ground triangles its cut edges split: changing the
    /// formula changes the ground mesh.)</summary>
    private static float WaterHalfOf(RoadEdge canal) => canal.Width * 0.5f - 1f - RoadNetwork.CanalQuay - RoadNetwork.CanalWall;

    /// <summary>The canals meeting at a lattice node, and what the node is: a basin unless exactly two canals run
    /// straight through it at one level and width.</summary>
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
        // (A basin stands at the lowest level meeting it, so no quay is ever lower than its water; higher canals step down
        // into it over weirs.)
        float level = meeting.Min(m => m.Canal.Heights[0]);
        // A canal meeting the square at a slant must still pass out through the side it faces, not clip a corner, so the
        // square is wider by about the slant. It is turned to whichever canal, or halfway between two, needs it smallest.
        float yaw = 0f, half = float.MaxValue;
        foreach (float candidate in BasinYaws(meeting))
        {
            float need = BasinHalf(meeting, candidate);
            if (need < half - 1e-3f)
            {
                half = need;
                yaw = candidate;
            }
        }

        bool straight = meeting.Count == 2
            && Vector2.Dot(meeting[0].Out, -meeting[1].Out) >= MathF.Cos(CanalStraightTurn)
            && meeting[0].Canal.Heights[0] == meeting[1].Canal.Heights[0]
            && meeting[0].Canal.Width == meeting[1].Canal.Width;
        var square = new Obb2(p, new Vector2(half), yaw);
        return _canalNodes.Set((p.X, p.Y), new CanalNode(p, !straight && meeting.Count > 1, square, level, meeting));
    }

    /// <summary>The ways a basin's square may be turned: to each canal meeting it, or halfway between two (square sides
    /// repeat every quarter turn).</summary>
    private static IEnumerable<float> BasinYaws(List<(RoadEdge Canal, Vector2 Out)> meeting)
    {
        var angles = meeting.Select(m => MathF.Atan2(m.Out.Y, m.Out.X)).ToList();
        foreach (float a in angles) yield return a;
        for (int i = 0; i < angles.Count; i++)
        for (int j = i + 1; j < angles.Count; j++)
        {
            float quarter = MathF.PI * 0.5f;
            float diff = angles[j] - angles[i];
            diff -= quarter * MathF.Round(diff / quarter);
            yield return angles[i] + diff * 0.5f;
        }
    }

    /// <summary>How big a basin's square turned to <paramref name="yaw"/> must be for every canal meeting it to pass out
    /// through the side it faces.</summary>
    private static float BasinHalf(List<(RoadEdge Canal, Vector2 Out)> meeting, float yaw)
    {
        var axis = new Vector2(MathF.Cos(yaw), MathF.Sin(yaw));
        var side = GeometryMath.Perpendicular(axis);
        float half = 0f;
        foreach (var m in meeting)
        {
            float own = RoadNetwork.CanalHalf(WaterHalfOf(m.Canal));
            float cos = MathF.Max(MathF.Abs(Vector2.Dot(m.Out, axis)), MathF.Abs(Vector2.Dot(m.Out, side)));
            float tan = MathF.Sqrt(MathF.Max(0f, 1f - cos * cos)) / cos;
            half = MathF.Max(half, tan < 1e-4f ? own : own * cos / MathF.Max(0.4f, 1f - tan) + 0.05f);
        }

        return half;
    }

    private CanalShape ShapeOf(RoadEdge canal)
    {
        if (_canalShapes.TryGetValue(canal.Id, out var cached)) return cached;

        float waterHalf = WaterHalfOf(canal), half = RoadNetwork.CanalHalf(waterHalf);
        var start = CanalNodeAt(canal.Points[0]);
        var end = CanalNodeAt(canal.Points[^1]);
        float Trim(CanalNode node)
        {
            if (node.Terminus) return TerminusRetreat(canal, node, half);
            if (node.Basin)
            {
                // Into the square as far as the nearer of the points where the canal's two edges leave it (through any side):
                // a canal meets the square at a slant, and a square end would leave a wedge of ground between the two.
                var own = node.Canals.First(m => m.Canal.Id == canal.Id).Out;
                var across = GeometryMath.Perpendicular(own);
                float exit = float.MaxValue;
                // (Measured from 2 cm inside its edges: the widest canal meeting the square is exactly as wide as it.)
                foreach (float y in new[] { -half + 0.02f, half - 0.02f }) exit = MathF.Min(exit, ExitDistance(node.Square, node.Point + across * y, own));
                return exit;
            }
            return 0f; // a straight joint: on the node (the outside of the bend is filled by a wedge)
        }

        // Trimmed (or run on) at both ends: a trim longer than the end segment carries on into the next one, so no gap is
        // left however the segments fall.
        var segments = canal.Segments;
        var cutA = new float[segments.Count];
        var cutB = new float[segments.Count];
        Cut(Trim(start), cutA, forward: true);
        Cut(Trim(end), cutB, forward: false);
        var pieces = new List<(Obb2, int)>();
        for (int k = 0; k < segments.Count; k++)
        {
            var d = Vector2.Normalize(segments[k].B - segments[k].A);
            var a = segments[k].A + d * cutA[k];
            var b = segments[k].B - d * cutB[k];
            if (Vector2.Dot(b - a, d) <= 0.01f) continue;
            pieces.Add((Obb2.AlongSegment(a, b, 1f, 0f), k));
        }

        void Cut(float trim, float[] cuts, bool forward)
        {
            if (trim <= 0f)
            {
                cuts[forward ? 0 : segments.Count - 1] = trim; // a run on: the end segment reaches further
                return;
            }

            for (int i = 0; i < segments.Count && trim > 0f; i++)
            {
                int k = forward ? i : segments.Count - 1 - i;
                float take = MathF.Min(trim, Vector2.Distance(segments[k].A, segments[k].B));
                cuts[k] = take;
                trim -= take;
            }
        }

        return _canalShapes.Set(canal.Id, new CanalShape(canal, waterHalf, half, canal.Heights[0], start, end, pieces));
    }

    /// <summary>Whether a footprint reaches into a basin at either end of the canal (its pieces run on into them).</summary>
    private static bool InBasin(CanalShape shape, Obb2 footprint) =>
        (shape.Start.Basin && shape.Start.Square.Overlaps(footprint, 0f)) || (shape.End.Basin && shape.End.Square.Overlaps(footprint, 0f));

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

    /// <summary>How far from <paramref name="p"/> along <paramref name="dir"/> the ray leaves the box (0 if it starts outside).</summary>
    private static float ExitDistance(Obb2 box, Vector2 p, Vector2 dir)
    {
        var rel = p - box.Center;
        float exit = float.MaxValue;
        foreach (var (axis, half) in new[] { (box.AxisX, box.HalfExtents.X), (box.AxisZ, box.HalfExtents.Y) })
        {
            float at = Vector2.Dot(rel, axis), d = Vector2.Dot(dir, axis);
            if (MathF.Abs(at) > half + 1e-4f) return 0f; // (outside: the ray may enter further on, but it does not leave)
            if (MathF.Abs(d) < 1e-5f) continue;
            exit = MathF.Min(exit, ((d > 0f ? half : -half) - at) / d);
        }

        return MathF.Max(0f, exit);
    }

    /// <summary>The ground a canal takes (out to its walls' outer faces): its pieces, and its basins.</summary>
    private IEnumerable<Obb2> CanalGround(RoadEdge canal)
    {
        var shape = ShapeOf(canal);
        foreach (var (frame, _) in shape.Pieces)
        {
            // (A centimeter longer at either end, so neighboring pieces overlap: cut out of the ground one after the other,
            // pieces meeting exactly would leave slivers of ground along their seams.)
            yield return Local(frame, -frame.HalfExtents.X - 0.01f, frame.HalfExtents.X + 0.01f, -shape.Half, shape.Half);
        }

        if (shape.Start.Basin) yield return shape.Start.Square;
        if (shape.End.Basin) yield return shape.End.Square;
        foreach (var node in new[] { shape.Start, shape.End })
        {
            if (node.Straight && JointBand(node, 0f, shape.Half + 0.01f) is { } wedge) yield return wedge;
        }
    }

    /// <summary>
    /// The part of the wedge on the outside of a straight joint's bend from <paramref name="from"/> to <paramref name="to"/>
    /// out from the node: a box from the chord across the bend at the one to the chord at the other. (Each corner falls in
    /// the same band of one canal or the other, so the boxes meet the pieces without gaps.) Null where the bend is too
    /// slight to open a gap.
    /// </summary>
    private static Obb2? JointBand(CanalNode node, float from, float to)
    {
        float ht = node.HalfTurn;
        if (to * MathF.Sin(ht) < 0.01f) return null;
        var outside = node.Outside;
        var along = GeometryMath.Perpendicular(outside);
        float cos = MathF.Cos(ht);
        return new Obb2(node.Point + outside * ((from + to) * 0.5f * cos), new Vector2(to * MathF.Sin(ht), (to - from) * 0.5f * cos), MathF.Atan2(along.Y, along.X));
    }

    /// <summary>The ground canals near <paramref name="area"/> take (out to their walls' outer faces): their pieces and basins.</summary>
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

    /// <summary>A street crossing a canal: where on the canal's centerline, the street's direction and half width (out to its sidewalks' edges).</summary>
    private readonly record struct CanalCrossing(Vector2 Point, Vector2 Along, float Half, float Sine, Vector2 From, Vector2 To);

    private static List<CanalCrossing> CrossingsOf(RoadEdge canal, List<RoadEdge> streets, float setback)
    {
        var found = new List<CanalCrossing>();
        foreach (var street in streets)
        {
            if (!street.Bounds.Overlaps(canal.Bounds)) continue;
            foreach (var s in street.Segments)
            foreach (var c in canal.Segments)
            {
                // (Streets meet canals at lattice nodes: a street ending on the canal's centerline crosses there too.)
                Vector2 p;
                if (GeometryMath.SegmentCrossing(s.A, s.B, c.A, c.B) is { } t) p = Vector2.Lerp(s.A, s.B, t);
                else if (GeometryMath.DistanceToSegment(s.A, c.A, c.B) < 0.05f) p = s.A;
                else if (GeometryMath.DistanceToSegment(s.B, c.A, c.B) < 0.05f) p = s.B;
                else continue;
                if (found.Any(f => Vector2.DistanceSquared(f.Point, p) < 1f)) continue;
                var along = Vector2.Normalize(s.B - s.A);
                var canalAlong = Vector2.Normalize(c.B - c.A);
                float sine = MathF.Max(0.35f, MathF.Abs(along.X * canalAlong.Y - along.Y * canalAlong.X));
                found.Add(new CanalCrossing(p, along, street.Width * 0.5f + setback, sine, s.A, s.B));
            }
        }

        return found;
    }

    /// <summary>Street slabs over a canal (any part of them) become thin, so the towpaths pass under the bridge.</summary>
    private void ThinStreetsOverCanals(List<Block> blocks, List<RoadEdge> canals)
    {
        if (canals.Count == 0) return;
        var ground = canals.SelectMany(CanalGround).Select(g => g.Shrink(0.2f)).ToList();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (!b.IsDraped || b.Kind is not (BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median)) continue;
            if (!ground.Any(g => g.Overlaps(b.Footprint, 0f))) continue;
            blocks[i] = Block.Draped(b.Footprint, b.Tops, BridgeSlab, b.Kind) with { Style = b.Style };
        }
    }

    /// <summary>Every canal piece and basin this column owns (pieces by their segment's middle, basins by their node), and
    /// the bridges over them.</summary>
    private void AddCanals(List<Block> blocks, Rect2 chunk, List<RoadEdge> canals, List<RoadEdge> streets)
    {
        var basins = new HashSet<(float, float)>();
        foreach (var canal in canals)
        {
            var shape = ShapeOf(canal);
            // (At a straight joint the pieces run on past the node, under the next canal's bridges too.)
            var crossings = CrossingsOf(canal, streets, Config.StreetSetback);
            foreach (var node in new[] { shape.Start, shape.End })
            {
                if (node.Basin) continue;
                foreach (var (other, _) in node.Canals)
                {
                    if (other.Id == canal.Id) continue;
                    crossings.AddRange(CrossingsOf(other, streets, Config.StreetSetback).Where(c => !crossings.Any(f => Vector2.DistanceSquared(f.Point, c.Point) < 1f)));
                }
            }

            foreach (var (frame, index) in shape.Pieces)
            {
                if (chunk.Contains(canal.Segments[index].Midpoint)) AddCanalPiece(blocks, shape, frame, index, crossings, streets);
            }

            foreach (var node in new[] { shape.Start, shape.End })
            {
                if (node.Basin && chunk.Contains(node.Point) && basins.Add((node.Point.X, node.Point.Y))) AddBasin(blocks, node, streets);
                // (A straight joint's wedge is built once, with the canal of the lower id.)
                if (node.Straight && chunk.Contains(node.Point) && node.Canals.All(m => m.Canal.Id >= canal.Id)) AddCanalJoint(blocks, node, shape, crossings);
            }

        }
    }

    /// <summary>A canal piece's measures across, in its frame: water out to <see cref="Water"/>, quay to <see cref="Quay"/>,
    /// wall to <see cref="Wall"/> (the canal's half width); heights of its bed, water and quays.</summary>
    private readonly record struct CanalSection(float Water, float Quay, float Wall, float Floor, float Bed, float Level, float QuayTop);

    /// <summary>Stretches along a piece (local X) kept clear: under bridges (<see cref="Bridges"/>), and wider out on
    /// the promenade where a skewed street crosses (<see cref="Promenade"/>).</summary>
    private readonly record struct CanalGaps(List<(float From, float To)> Bridges, List<(float From, float To)> Promenade);

    /// <summary>Steps down the wall to a quay: from <see cref="X"/> along the canal, on <see cref="Side"/>, <see cref="Run"/> long.</summary>
    private readonly record struct CanalSteps(float X, float Side, float Run);

    /// <summary>
    /// One piece of a canal: the bed, the water, a quay either side, the walls behind them (their tops following the
    /// ground, a parapet along them broken for bridges and steps).
    /// Then what goes along it: steps down, lamps and a promenade, outfalls, boats.
    /// </summary>
    private void AddCanalPiece(List<Block> blocks, CanalShape shape, Obb2 frame, int index, List<CanalCrossing> crossings, List<RoadEdge> streets)
    {
        // (One random stream for the piece, drawn in a fixed order: steps, then per side lamps, outfall, boat.)
        var rng = new Rng(Hash(shape.Canal.Id, Salt.Canals, 100 + index));
        float hx = frame.HalfExtents.X, level = shape.Level, bed = level - RoadNetwork.CanalDepth;
        var cs = new CanalSection(shape.WaterHalf, shape.WaterHalf + RoadNetwork.CanalQuay, shape.Half, bed - CanalBedThickness, bed, level,
            level + RoadNetwork.CanalQuayRise);

        var ends = PieceEnds(shape, frame, index);
        Add(blocks, Local(frame, -hx, hx, -cs.Water, cs.Water), cs.Floor, cs.Bed, BlockKind.Ledge);
        Add(blocks, Local(frame, -hx, hx, -cs.Water, cs.Water), cs.Bed, cs.Level, BlockKind.Water);
        foreach (float side in new[] { -1f, 1f })
        {
            float y0 = side > 0f ? cs.Water : -cs.Quay, y1 = side > 0f ? cs.Quay : -cs.Water;
            // (Where its ends are cut on a slant, in four strips side by side, each as long as its own lines run. A canal
            // stepping down into a basin keeps its quays out to the weir across its end, holding its water in.)
            int strips = shape.IsFirst(index) || shape.IsLast(index) ? 4 : 1;
            for (int k = 0; k < strips; k++)
            {
                float a = y0 + (y1 - y0) * k / strips, b = y0 + (y1 - y0) * (k + 1) / strips;
                float q0 = shape.StepsDownAtStart(index) ? -hx : ends.From(a, b), q1 = shape.StepsDownAtEnd(index) ? hx : ends.To(a, b);
                if (q1 - q0 > 0.02f) Add(blocks, Local(frame, q0, q1, a, b), cs.Floor, cs.QuayTop, BlockKind.RetainingWall);
            }
        }

        AddTerminusWalls(blocks, shape, frame, index, cs);
        AddCanalWeirs(blocks, shape, frame, index, cs);
        var gaps = GapsAlong(frame, crossings, cs);
        var steps = PlanSteps(shape, frame, cs, gaps, ref rng);

        foreach (float side in new[] { -1f, 1f })
        {
            float wallTop = AddCanalWall(blocks, shape, frame, index, cs, gaps, steps, ends, side);
            AddPromenade(blocks, frame, cs, gaps, streets, side, ref rng);
            AddOutfall(blocks, frame, cs, gaps, side, wallTop, ends, steps, ref rng);
            AddMooredBoat(blocks, shape, frame, cs, side, ref rng);
        }

        foreach (var flight in steps) AddCanalSteps(blocks, frame, cs, flight);
    }

    /// <summary>How far each line along a piece runs at either end, by its offset across the piece: to the piece's ends,
    /// except where the piece meets a basin (out of the square, the walls and quays stop where they leave it) or a
    /// straight joint (on the inside of the bend, where they meet the next canal's).</summary>
    private sealed class CanalEnds(Func<float, float> from, Func<float, float> to)
    {
        public float From(float y) => from(y);

        public float To(float y) => to(y);

        /// <summary>For a band between two lines: as far as the further of the two, so no gap is left.</summary>
        public float From(float y0, float y1) => MathF.Min(from(y0), from(y1));

        public float To(float y0, float y1) => MathF.Max(to(y0), to(y1));
    }

    private CanalEnds PieceEnds(CanalShape shape, Obb2 frame, int index)
    {
        float hx = frame.HalfExtents.X;
        Func<float, float> Limit(CanalNode node, float dir)
        {
            if (node.Basin)
            {
                // Back from the piece's end (in the square) to where the line leaves the square.
                return y => dir * hx - dir * MathF.Min(2f * hx, ExitDistance(node.Square, frame.ToWorld(new Vector2(dir * hx, y)), frame.AxisX * -dir));
            }

            if (node.Straight)
            {
                var other = node.Canals.First(m => m.Canal.Id != shape.Canal.Id).Out;
                float inner = Vector2.Dot(other, frame.AxisZ) > 0f ? 1f : -1f, tan = MathF.Tan(node.HalfTurn);
                return y => y * inner > 0f ? dir * hx - dir * MathF.Abs(y) * tan : dir * hx;
            }

            return _ => dir * hx;
        }

        return new CanalEnds(shape.IsFirst(index) ? Limit(shape.Start, -1f) : _ => -hx, shape.IsLast(index) ? Limit(shape.End, 1f) : _ => hx);
    }

    /// <summary>
    /// The outside of the bend at a straight joint, between the two canals' pieces (which end on the node): bed and
    /// water, quay, and the wall with its parapet, each band a box from chord to chord (<see cref="JointBand"/>). Under a
    /// bridge the wall stays under the slab and has no parapet.
    /// </summary>
    private void AddCanalJoint(List<Block> blocks, CanalNode node, CanalShape shape, List<CanalCrossing> crossings)
    {
        float level = shape.Level, bed = level - RoadNetwork.CanalDepth, floor = bed - CanalBedThickness, quayTop = level + RoadNetwork.CanalQuayRise;
        float water = shape.WaterHalf, quay = water + RoadNetwork.CanalQuay, wall = shape.Half;
        if (JointBand(node, 0f, water) is { } pool)
        {
            Add(blocks, pool, floor, bed, BlockKind.Ledge);
            Add(blocks, pool, bed, level, BlockKind.Water);
        }

        if (JointBand(node, water, quay) is { } towpath) Add(blocks, towpath, floor, quayTop, BlockKind.RetainingWall);
        if (JointBand(node, quay, wall) is not { } bank) return;

        bool bridged = crossings.Any(c => Vector2.Distance(c.Point, node.Point) < c.Half / c.Sine + 1f);
        float top = Terrain.RangeUnder(bank).High + 0.05f;
        AddDraped(blocks, bank, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, top - floor);
        if (bridged) return;

        // The parapet across, from one canal's parapet line to the other's.
        var ends = node.Canals.Select(m =>
        {
            var across = GeometryMath.Perpendicular(m.Out);
            if (Vector2.Dot(across, node.Outside) < 0f) across = -across;
            return node.Point + across * (wall - 0.35f);
        }).ToList();
        if (Vector2.Distance(ends[0], ends[1]) > 0.05f) AddDraped(blocks, Obb2.AlongSegment(ends[0], ends[1], 0.05f, 0f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
    }

    /// <summary>Where a canal stops short of its terminus: a wall across it, its top following the ground, with a parapet.</summary>
    private void AddTerminusWalls(List<Block> blocks, CanalShape shape, Obb2 frame, int index, CanalSection cs)
    {
        float hx = frame.HalfExtents.X, w = RoadNetwork.CanalWall;
        // (Reaching 5 cm past the piece's end, off the plane of the bed's and water's end faces.)
        foreach (var (terminus, x0, x1) in new[] { (shape.StartsAtTerminus(index), -hx - 0.05f, -hx + w), (shape.EndsAtTerminus(index), hx - w, hx + 0.05f) })
        {
            if (!terminus) continue;
            var wall = Local(frame, x0, x1, -cs.Wall, cs.Wall);
            float top = Terrain.RangeUnder(wall).High + 0.05f;
            AddDraped(blocks, wall, Terrain.SurfaceAt, 0.05f, BlockKind.RetainingWall, top - cs.Floor);
            float mid = (x0 + x1) * 0.5f;
            AddDraped(blocks, Local(frame, mid - 0.05f, mid + 0.05f, -cs.Wall + 0.35f, cs.Wall - 0.35f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
        }
    }

    /// <summary>
    /// Where a canal ends on a lower basin, a weir across its end holds its water back: from the basin's floor to just over
    /// the canal's water, between its walls (its quays stand over it). Reaching 5 cm past the piece's end, off the plane of
    /// the bed's and water's end faces.
    /// </summary>
    private static void AddCanalWeirs(List<Block> blocks, CanalShape shape, Obb2 frame, int index, CanalSection cs)
    {
        float hx = frame.HalfExtents.X, w = RoadNetwork.CanalWall;
        foreach (var (steps, basin, x0, x1) in new[] { (shape.StepsDownAtStart(index), shape.Start, -hx - 0.05f, -hx + w), (shape.StepsDownAtEnd(index), shape.End, hx - w, hx + 0.05f) })
        {
            if (!steps) continue;
            float floor = basin.Level - RoadNetwork.CanalDepth - CanalBedThickness;
            Add(blocks, Local(frame, x0, x1, -cs.Quay, cs.Quay), floor, cs.Level + CanalWeirLip, BlockKind.RetainingWall);
        }
    }

    /// <summary>Where streets cross along a piece (in its own frame). The promenade, out past the walls, keeps clear of
    /// a skewed street's whole width out there.</summary>
    private static CanalGaps GapsAlong(Obb2 frame, List<CanalCrossing> crossings, CanalSection cs)
    {
        float hx = frame.HalfExtents.X;
        var gaps = new CanalGaps(new List<(float, float)>(), new List<(float, float)>());
        var piece = Local(frame, -hx, hx, -cs.Wall, cs.Wall);
        foreach (var c in crossings)
        {
            // (Only a street piece actually over the piece: a dead end's streets meet beyond where it stops.)
            if (!Obb2.AlongSegment(c.From, c.To, c.Half, 0f).Overlaps(piece, 0f)) continue;
            float x = frame.ToLocal(c.Point).X;
            float reach = c.Half / c.Sine + 1f;
            float skew = (cs.Wall + PromenadeWidth) * MathF.Abs(Vector2.Dot(c.Along, frame.AxisX)) / c.Sine;
            if (x + reach > -hx - 2f && x - reach < hx + 2f) gaps.Bridges.Add((x - reach, x + reach));
            if (x + reach + skew > -hx - 2f && x - reach - skew < hx + 2f) gaps.Promenade.Add((x - reach - skew, x + reach + skew));
        }

        return gaps;
    }

    /// <summary>Now and then a flight of steps down the wall to a quay, clear of the bridges.</summary>
    private List<CanalSteps> PlanSteps(CanalShape shape, Obb2 frame, CanalSection cs, CanalGaps gaps, ref Rng rng)
    {
        var steps = new List<CanalSteps>();
        if (!rng.Chance(0.45f)) return steps;

        float hx = frame.HalfExtents.X;
        float side = rng.Chance(0.5f) ? 1f : -1f;
        float x0 = rng.Range(-hx + 1f, MathF.Max(-hx + 1.1f, hx - 7f));
        // (The flight's length from the height where it arrives, measured twice: the ground slopes along the wall.)
        float run = 6f;
        for (int pass = 0; pass < 2; pass++)
        {
            var top = frame.ToWorld(new Vector2(x0 + run, side * (cs.Quay + RoadNetwork.CanalWall * 0.5f)));
            run = Math.Max(1, (int)MathF.Round((Terrain.SurfaceAt(top) - cs.QuayTop) / StairRiser)) * StairTread;
        }

        float reach = run + CanalLanding;
        var flight = Local(frame, x0 - 0.5f, x0 + reach + 0.5f, side > 0f ? cs.Water : -cs.Quay, side > 0f ? cs.Quay : -cs.Water);
        if (x0 + reach <= hx + 0.5f && !gaps.Bridges.Any(b => x0 + reach + 1f > b.From && x0 - 1f < b.To) && !InBasin(shape, flight))
        {
            steps.Add(new CanalSteps(x0, side, run));
        }

        return steps;
    }

    /// <summary>
    /// The wall on one side, its top following the ground behind it (under a bridge, under its soffit), and the parapet on
    /// it, broken where streets cross and where steps come up. The parapet's ends reach past the wall's breaks and the
    /// piece's ends (5 cm back, 25 forward, so its tile joints never line up with the wall's either), never in the plane
    /// of the wall's end faces. Returns the wall's highest top.
    /// </summary>
    private float AddCanalWall(List<Block> blocks, CanalShape shape, Obb2 frame, int index, CanalSection cs, CanalGaps gaps, List<CanalSteps> steps, CanalEnds ends, float side)
    {
        float hx = frame.HalfExtents.X;
        float y0 = side > 0f ? cs.Quay : -cs.Wall, y1 = side > 0f ? cs.Wall : -cs.Quay;
        float w0 = ends.From(y0, y1), w1 = MathF.Max(w0, ends.To(y0, y1));
        float wallTop = Terrain.RangeUnder(Local(frame, -hx, hx, y0, y1)).High + 0.05f;
        float thickness = wallTop - cs.Floor;
        float wx = w0;
        foreach (var (b0, b1) in gaps.Bridges.OrderBy(b => b.From).Append((w1, w1)))
        {
            float to = Math.Clamp(b0, w0, w1), next = Math.Clamp(b1, w0, w1);
            if (to - wx > 0.02f) AddDraped(blocks, Local(frame, wx, to, y0, y1), Terrain.SurfaceAt, 0.05f, BlockKind.RetainingWall, thickness);
            if (next - to > 0.02f) AddDraped(blocks, Local(frame, to, next, y0, y1), Terrain.SurfaceAt, -BridgeSlab - 0.1f, BlockKind.RetainingWall, thickness);
            wx = MathF.Max(wx, next);
        }

        var breaks = gaps.Bridges.Concat(steps.Where(s => s.Side == side).Select(s => (s.X + s.Run - 0.2f, s.X + s.Run + CanalLanding + 0.2f))).OrderBy(g => g.Item1);
        float ra = side > 0f ? cs.Wall - 0.4f : -cs.Wall + 0.3f;
        // (At a terminus the parapet stops inside the end wall; at a basin or a joint, where its line leaves the square or
        // meets the next canal's, 5 cm on.)
        float line = ra + 0.05f;
        float start = !shape.IsFirst(index) ? -hx - 0.05f : shape.Start.Terminus ? -hx + 0.35f : ends.From(line) - 0.05f;
        float end = !shape.IsLast(index) ? hx + 0.25f : shape.End.Terminus ? hx - 0.35f : ends.To(line) + 0.05f;
        float from = start;
        foreach (var (g0, g1) in breaks.Append((hx, hx)))
        {
            float to = g0 >= end ? end : g0 + 0.25f;
            if (to - from > 0.3f) AddDraped(blocks, Local(frame, from, to, ra, ra + 0.1f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
            from = MathF.Max(from, g1 - 0.05f);
        }

        return wallTop;
    }

    /// <summary>Lamps along the top of one wall, and a paved promenade (in tiles of at most 4 m, each left out where it
    /// would touch a street's sidewalk or junction, or reach into a canal: near a basin or a joint, the next one).</summary>
    private void AddPromenade(List<Block> blocks, Obb2 frame, CanalSection cs, CanalGaps gaps, List<RoadEdge> streets, float side, ref Rng rng)
    {
        float hx = frame.HalfExtents.X;
        for (float x = -hx + (side > 0f ? 4f : 14f); x < hx - 1f; x += 20f)
        {
            var at = frame.ToWorld(new Vector2(x, side * (cs.Wall + 0.7f)));
            var foot = new Obb2(at, new Vector2(0.5f), frame.Yaw);
            if (gaps.Promenade.Any(b => x > b.From - 2f && x < b.To + 2f) || TouchesStreet(foot, streets) || OnCanal(foot)) continue;
            AddLamp(blocks, at, frame.Yaw, rng.Chance(0.5f) ? WarmLight : ColdLight, 4.5f);
        }

        float y0 = side > 0f ? cs.Wall : -cs.Wall - PromenadeWidth, y1 = side > 0f ? cs.Wall + PromenadeWidth : -cs.Wall;
        float pa = -hx;
        foreach (var (g0, g1) in gaps.Promenade.OrderBy(b => b.From).Append((hx, hx)))
        {
            float to = MathF.Min(g0, hx);
            int tiles = (int)MathF.Ceiling((to - pa) / 4f);
            for (int k = 0; k < tiles && to - pa > 1f; k++)
            {
                var tile = Local(frame, pa + (to - pa) * k / tiles, pa + (to - pa) * (k + 1) / tiles, y0, y1);
                if (!TouchesStreet(tile, streets) && !OnCanal(tile.Shrink(0.05f))) Pave(blocks, tile, StonePaving);
            }

            pa = MathF.Max(pa, g1);
        }
    }

    /// <summary>An outfall pipe in one wall now and then, high over the quay.</summary>
    private static void AddOutfall(List<Block> blocks, Obb2 frame, CanalSection cs, CanalGaps gaps, float side, float wallTop, CanalEnds ends, List<CanalSteps> steps, ref Rng rng)
    {
        if (!rng.Chance(0.3f)) return;
        float hx = frame.HalfExtents.X;
        float x = rng.Range(-hx + 1f, hx - 1f);
        // (On the wall, where it runs: clear of a basin or the inside of a bend.)
        float face = side * cs.Quay;
        if (hx < 1.5f || gaps.Bridges.Any(b => x > b.From && x < b.To) || wallTop <= cs.QuayTop + 3.4f) return;
        if (x < ends.From(face) + 1f || x > ends.To(face) - 1f) return;
        if (steps.Any(f => f.Side == side && x > f.X - 1.5f && x < f.X + f.Run + CanalLanding + 1f)) return; // (nor over a flight of steps)
        Add(blocks, Local(frame, x - 0.5f, x + 0.5f, MathF.Min(face, face - side * 0.8f), MathF.Max(face, face - side * 0.8f)),
            cs.QuayTop + 2.2f, cs.QuayTop + 3f, BlockKind.Machine, 1);
    }

    /// <summary>Now and then a boat moored along one quay: a hull, a cabin, sometimes a lit window.</summary>
    private static void AddMooredBoat(List<Block> blocks, CanalShape shape, Obb2 frame, CanalSection cs, float side, ref Rng rng)
    {
        float hx = frame.HalfExtents.X;
        if (hx <= 5f || !rng.Chance(0.35f)) return;
        float length = MathF.Min(rng.Range(5f, 8f), hx * 2f - 2f) * 0.5f, x = rng.Range(-hx + length + 0.5f, hx - length - 0.5f);
        float y = side * (cs.Water - 1.4f), beam = 1.1f;
        if (InBasin(shape, Local(frame, x - length, x + length, y - beam, y + beam))) return; // (moored along the quays, not in a basin)
        Add(blocks, Local(frame, x - length, x + length, y - beam, y + beam), cs.Level - 0.5f, cs.Level + 0.6f, BlockKind.Machine, (byte)(rng.Range(0, 3) * 2));
        Add(blocks, Local(frame, x - length * 0.5f, x + length * 0.25f, y - beam * 0.75f, y + beam * 0.75f), cs.Level + 0.6f, cs.Level + 1.8f, BlockKind.Machine, 2);
        if (!rng.Chance(0.6f)) return;
        float wy = y - side * beam * 0.75f;
        Add(blocks, Local(frame, x - length * 0.35f, x + length * 0.1f, MathF.Min(wy, wy - side * 0.05f), MathF.Max(wy, wy - side * 0.05f)),
            cs.Level + 1f, cs.Level + 1.5f, BlockKind.Sign, WarmLight);
    }

    /// <summary>A flight of steps from the top down to a quay, against the wall.</summary>
    private void AddCanalSteps(List<Block> blocks, Obb2 frame, CanalSection cs, CanalSteps steps)
    {
        var (x0, side, run) = steps;
        var d = frame.AxisX;
        var flight = new Obb2(frame.ToWorld(new Vector2(x0, 0f)), Vector2.One, MathF.Atan2(-d.X, d.Y)); // local +Z along the canal, local X = -(canal's local Y)
        float ya = side * (cs.Quay - 1.5f), yb = side * (cs.Quay - 0.05f);
        var top = frame.ToWorld(new Vector2(x0 + run, side * (cs.Quay + RoadNetwork.CanalWall * 0.5f)));
        float high = Terrain.SurfaceAt(top) + 0.05f;
        AddStairsIn(blocks, flight, MathF.Min(-ya, -yb), MathF.Max(-ya, -yb), 0f, run, cs.QuayTop, high, towardPositiveZ: true);

        // A landing at the top, level with the wall's top (the parapet is open beside it), railed on its open sides, and
        // a handrail up the flight's open side.
        float y0 = MathF.Min(ya, yb), y1 = MathF.Max(ya, yb), edge = ya - side * 0.05f;
        Add(blocks, Local(frame, x0 + run, x0 + run + CanalLanding, y0, y1), cs.QuayTop, high, BlockKind.RetainingWall);
        Add(blocks, Local(frame, x0 + run + CanalLanding - 0.1f, x0 + run + CanalLanding, y0, y1), high, high + 1.05f, BlockKind.Railing);
        Add(blocks, Local(frame, x0 + run, x0 + run + CanalLanding - 0.1f, MathF.Min(edge, ya), MathF.Max(edge, ya)), high, high + 1.05f, BlockKind.Railing);
        float rise = high - cs.QuayTop;
        AddDraped(blocks, Local(frame, x0 + 0.2f, x0 + run, MathF.Min(edge, ya), MathF.Max(edge, ya)), p => cs.QuayTop + rise * Math.Clamp((frame.ToLocal(p).X - x0) / run, 0f, 1f), 1f, BlockKind.Railing, 1.05f);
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

    /// <summary>A basin where canals meet, turn, end or change level: bed and water at the node's level (the lowest meeting
    /// it: higher canals end in weirs), walled on every side, or part of a side, that no canal leaves through.</summary>
    private void AddBasin(List<Block> blocks, CanalNode node, List<RoadEdge> streets)
    {
        var sq = node.Square;
        float h = sq.HalfExtents.X, inner = h - RoadNetwork.CanalWall;
        float bed = node.Level - RoadNetwork.CanalDepth, floor = bed - CanalBedThickness;
        Add(blocks, Local(sq, -inner, inner, -inner, inner), floor, bed, BlockKind.Ledge);
        Add(blocks, Local(sq, -inner, inner, -inner, inner), bed, node.Level, BlockKind.Water);

        // Each side: open where a canal leaves through it, walled elsewhere.
        var crossings = node.Canals.SelectMany(m => CrossingsOf(m.Canal, streets, Config.StreetSetback)).ToList();
        var channels = new BasinChannels(node);
        for (int k = 0; k < 4; k++)
        {
            var normal = k switch { 0 => sq.AxisX, 1 => -sq.AxisX, 2 => sq.AxisZ, _ => -sq.AxisZ };
            var tangent = new Vector2(-normal.Y, normal.X);
            float d = h - RoadNetwork.CanalWall * 0.5f;
            var side = new Obb2(node.Point + normal * d, new Vector2(h, RoadNetwork.CanalWall * 0.5f), MathF.Atan2(tangent.Y, tangent.X));

            // Where each canal leaving through this side crosses it (canals meet a basin at a slant, so off its middle
            // and wider than they are), between the canal's walls.
            var openings = new List<(float From, float To)>();
            foreach (var m in node.Canals)
            {
                float cos = Vector2.Dot(m.Out, normal);
                if (cos <= 0.7071f) continue;
                float at = d * Vector2.Dot(m.Out, tangent) / cos, open = (RoadNetwork.CanalHalf(WaterHalfOf(m.Canal)) - RoadNetwork.CanalWall) / cos;
                // (Kept off the corners, which the next side's wall turns: a slanted canal may cross the side partly past
                // its end, where the canal's own walls, run on into the square, close the corner.)
                // (5 cm narrower than the canal's water and quays either side, its ends tucked into the quays' walls rather
                // than in the plane of their faces.)
                float o0 = MathF.Max(at - open + 0.05f, -inner), o1 = MathF.Min(at + open - 0.05f, inner);
                if (o1 - o0 < 0.1f) continue;
                openings.Add((o0, o1));
                // The water and bed run out to the square's edge to meet the canal's (a higher canal holds its water back
                // with a weir across its own end: see AddCanalWeirs).
                // (Reaching 5 cm out of the square, off the plane of the canal's quays' ends there: the side's local +Y is inward.)
                var strip = Local(side, o0, o1, -RoadNetwork.CanalWall * 0.5f - 0.05f, RoadNetwork.CanalWall * 0.5f);
                Add(blocks, strip, floor, bed, BlockKind.Ledge);
                Add(blocks, strip, bed, node.Level, BlockKind.Water);
            }

            // The wall along the rest of the side.
            var walls = new List<(float, float)>();
            float from = -h;
            foreach (var (o0, o1) in openings.OrderBy(o => o.From))
            {
                if (o0 > from) walls.Add((from, MathF.Min(o0, h)));
                from = MathF.Max(from, o1);
            }

            if (from < h) walls.Add((from, h));
            foreach (var (t0, t1) in walls)
            {
                if (t1 - t0 < 0.05f) continue;
                var wall = Local(side, t0, t1, -RoadNetwork.CanalWall * 0.5f, RoadNetwork.CanalWall * 0.5f);
                float wallTop = Terrain.RangeUnder(wall).High + 0.05f;
                bool crossed = crossings.Any(c => wall.IntersectsSegment(c.Point - c.Along * 40f, c.Point + c.Along * 40f, c.Half));
                AddDraped(blocks, wall, Terrain.SurfaceAt, crossed ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, wallTop - floor);
                // The parapet: from corner to corner it meets the next side's at its middle line; at an opening it
                // reaches 5 cm past the wall's end, off the plane of the wall's end face.
                // (Only where there is water inside it: behind a corner's fill it is just a curb.)
                float r0 = t0 <= -h + 0.01f ? -h + RoadNetwork.CanalWall * 0.5f : t0 - 0.05f;
                float r1 = t1 >= h - 0.01f ? h - RoadNetwork.CanalWall * 0.5f : t1 + 0.05f;
                if (crossed || r1 - r0 <= 0.3f) continue;
                foreach (var (a, b) in Runs(r1 - r0, t => !channels.Corner(node.Point + normal * (d - 1f) + tangent * (r0 + t), 0f) && !channels.OnWallBand(node.Point + normal * d + tangent * (r0 + t)), 0.25f))
                {
                    if (b - a > 0.3f) AddDraped(blocks, Local(side, r0 + a, r0 + b, -0.05f, 0.05f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
                }
            }
        }

        AddBasinCorners(blocks, node, channels, crossings, floor);
    }

    /// <summary>
    /// Where the canals meeting a basin run through it: each canal's channel (its water and quays, out to its walls' inner
    /// faces) from its side of the square in to the node. Where three canals or more meet, each runs on past the node as far
    /// as the widest other canal reaches, so a T junction is the through canal with a branch. Where two meet, like a
    /// mitered pipe, each runs to the line halving the angle between them (<see cref="Split"/>), so a bend has its corners
    /// on that line, and a change of width a step there.
    /// </summary>
    private sealed class BasinChannels
    {
        private readonly CanalNode _node;
        private readonly float[] _inner;   // each canal's half width out to its walls' inner faces
        private readonly float[] _water;   // each canal's water half width (its quays' inner edges)
        private readonly float[] _overrun; // how far past the node each channel runs (three canals or more)

        public BasinChannels(CanalNode node)
        {
            _node = node;
            _water = node.Canals.Select(m => WaterHalfOf(m.Canal)).ToArray();
            _inner = node.Canals.Select(m => RoadNetwork.CanalHalf(WaterHalfOf(m.Canal)) - RoadNetwork.CanalWall).ToArray();
            _overrun = Enumerable.Range(0, _inner.Length).Select(i => Enumerable.Range(0, _inner.Length).Where(j => j != i).Select(j => _inner[j]).DefaultIfEmpty(0f).Max()).ToArray();
            if (Miter) Split = Vector2.Normalize(node.Canals[0].Out - node.Canals[1].Out);
        }

        public int Count => _inner.Length;

        /// <summary>Two canals: mitered on the line through the node across <see cref="Split"/>.</summary>
        public bool Miter => _inner.Length == 2;

        /// <summary>Where two canals meet: the normal of the line halving the angle between them, toward canal 0.</summary>
        public Vector2 Split { get; }

        public float Inner(int i) => _inner[i];

        public float WaterHalf(int i) => _water[i];

        public float Overrun(int i) => _overrun[i];

        /// <summary>Which side of canal <paramref name="i"/> (+1 to its left) faces the other, where two meet.</summary>
        public float InnerSide(int i) => Vector2.Dot(_node.Canals[1 - i].Out, GeometryMath.Perpendicular(_node.Canals[i].Out)) > 0f ? 1f : -1f;

        /// <summary>Where two meet: whether <paramref name="p"/> is on canal <paramref name="i"/>'s side of the miter.</summary>
        private bool OnSide(int i, Vector2 p, float grow) => !Miter || Vector2.Dot(p - _node.Point, i == 0 ? Split : -Split) >= -grow;

        /// <summary>Whether <paramref name="p"/> is in canal <paramref name="i"/>'s channel, widened by <paramref name="grow"/>
        /// (or, with <paramref name="core"/>, in its water, short of its quays).</summary>
        public bool In(int i, Vector2 p, float grow, bool core = false)
        {
            var d = p - _node.Point;
            var o = _node.Canals[i].Out;
            float half = core ? _water[i] : _inner[i];
            bool along = Miter ? OnSide(i, p, grow) : Vector2.Dot(d, o) >= -_overrun[i] - grow;
            return along && MathF.Abs(d.X * o.Y - d.Y * o.X) <= half + grow;
        }

        /// <summary>Whether <paramref name="p"/> is in any canal's channel but <paramref name="except"/>'s.</summary>
        public bool Water(Vector2 p, float grow, int except = -1, bool core = false)
        {
            for (int i = 0; i < _inner.Length; i++)
            {
                if (i != except && In(i, p, grow, core)) return true;
            }

            return false;
        }

        /// <summary>Whether <paramref name="p"/> is in a corner to fill: outside every channel.</summary>
        public bool Corner(Vector2 p, float grow) => !Water(p, grow);

        /// <summary>Whether <paramref name="p"/> is on the band of some canal's wall where it runs out of the square
        /// (beside its channel, on its own side of the node), which carries the canal's own parapet.</summary>
        public bool OnWallBand(Vector2 p)
        {
            for (int i = 0; i < _inner.Length; i++)
            {
                var d = p - _node.Point;
                var o = _node.Canals[i].Out;
                float lat = MathF.Abs(d.X * o.Y - d.Y * o.X);
                if (Vector2.Dot(d, o) > 0f && lat > _inner[i] - 0.05f && lat < _inner[i] + RoadNetwork.CanalWall + 0.05f) return true;
            }

            return false;
        }

        /// <summary>Whether <paramref name="p"/> is on the line of canal <paramref name="i"/>'s walls, beside its channel.</summary>
        public bool NearWall(int i, Vector2 p)
        {
            var d = p - _node.Point;
            var o = _node.Canals[i].Out;
            return Vector2.Dot(d, o) >= -_overrun[i] - 0.6f && MathF.Abs(MathF.Abs(d.X * o.Y - d.Y * o.X) - _inner[i] - 0.3f) < 0.45f;
        }

        /// <summary>Where two meet: how far along canal <paramref name="i"/> from the node its line <paramref name="y"/>
        /// across (signed, +1 to its left) crosses the miter.</summary>
        public float ToMiter(int i, float y)
        {
            var o = _node.Canals[i].Out;
            var n = i == 0 ? Split : -Split;
            return -y * Vector2.Dot(GeometryMath.Perpendicular(o), n) / MathF.Max(1e-3f, Vector2.Dot(o, n));
        }
    }

    /// <summary>
    /// The corners of a basin outside its canals' channels. Each canal's walls and quays run on into the square from where
    /// its pieces stop at the square's edge. Where three canals or more meet, they run on as long as there is water on
    /// their inner side and they have not reached another canal's channel: there they meet the next canal's walls in a
    /// corner. Where two meet, they run to the miter (on the outside of the bend just past it, so the two meet without a
    /// gap), and a short wall closes the step on the miter where the two differ in width. The corners behind are filled
    /// in solid, up to the ground (in half-meter cells, under a wall's back where they meet it), and the walls carry the
    /// parapet. Under a bridge the walls and fill stay under the slab.
    /// </summary>
    private void AddBasinCorners(List<Block> blocks, CanalNode node, BasinChannels channels, List<CanalCrossing> crossings, float floor)
    {
        var sq = node.Square;
        float h = sq.HalfExtents.X, inner = h - RoadNetwork.CanalWall, wall = RoadNetwork.CanalWall;
        float quayTop = node.Level + RoadNetwork.CanalQuayRise;
        bool UnderBridge(Vector2 p, float margin) => crossings.Any(c => MathF.Abs((p.X - c.Point.X) * c.Along.Y - (p.Y - c.Point.Y) * c.Along.X) < c.Half + margin);

        for (int i = 0; i < channels.Count; i++)
        {
            var o = node.Canals[i].Out;
            var across = GeometryMath.Perpendicular(o);
            float qo = channels.Inner(i), wh = channels.WaterHalf(i);
            foreach (float side in new[] { -1f, 1f })
            {
                Vector2 At(float s, float y) => node.Point + o * s + across * (side * y);
                float ExitAt(float y) => ExitDistance(sq, At(0f, y), o);
                float back = ExitDistance(sq, At(0f, qo + wall * 0.5f), -o);
                float end = MathF.Max(ExitAt(qo), ExitAt(qo + wall)), backEnd = MathF.Min(ExitAt(qo + wall), ExitAt(qo + 2f * wall));
                float quayEnd = MathF.Max(ExitAt(wh), ExitAt(qo));
                float M(float y) => channels.ToMiter(i, side * y);
                float stop, behindStop, railStop, quayStop;
                bool outside = channels.Miter && side != channels.InnerSide(i);
                if (outside)
                {
                    // The outside of a bend: to the miter, each band as far as its further line reaches.
                    stop = MathF.Min(M(qo), M(qo + wall));
                    behindStop = MathF.Min(M(qo + wall), M(qo + 2f * wall));
                    railStop = M(qo + 0.25f) - 0.05f;
                    quayStop = MathF.Min(M(wh), M(qo));
                }
                else
                {
                    stop = end;
                    for (float s = end; s > -back; s -= 0.1f)
                    {
                        if (channels.Water(At(s, qo + wall * 0.5f), 0f, except: i) || !channels.Water(At(s, qo - 0.3f), 0f)) break;
                        stop = s;
                    }

                    behindStop = stop;
                    railStop = stop - 0.3f; // (reaching 30 cm on at the corner, to meet the other wall's parapet line)
                    if (channels.Miter)
                    {
                        quayStop = MathF.Max(M(wh), M(qo)); // (the inside of a bend: short of the other canal's water)
                    }
                    else
                    {
                        quayStop = quayEnd;
                        for (float s = quayEnd; s > -back; s -= 0.1f)
                        {
                            if (channels.Water(At(s, wh + 0.05f), 0f, except: i, core: true)) break;
                            quayStop = s;
                        }
                    }
                }

                stop = MathF.Max(stop, -back);
                behindStop = MathF.Max(behindStop, -back);

                // The quay, on round the corner at the basin's level. (Reaching 5 cm into the wall, off the plane of the
                // bed's sides where the canal runs square to the basin.)
                if (quayEnd - quayStop > 0.1f) Add(blocks, Obb2.AlongSegment(At(quayStop, (wh + qo + 0.05f) * 0.5f), At(quayEnd, (wh + qo + 0.05f) * 0.5f), (qo + 0.05f - wh) * 0.5f, 0f), floor, quayTop, BlockKind.RetainingWall);

                // The wall in pieces of at most 2 m (each under a bridge or not), a second band behind it to meet the
                // fill's cells, and the parapet.
                void Band(float s0, float s1, float y, float half, bool rail)
                {
                    int pieces = Math.Max(1, (int)MathF.Ceiling((s1 - s0) / 2f));
                    for (int k = 0; k < pieces; k++)
                    {
                        float a0 = s0 + (s1 - s0) * k / pieces, a1 = s0 + (s1 - s0) * (k + 1) / pieces;
                        bool bridged = UnderBridge(At((a0 + a1) * 0.5f, qo + wall), 0.5f);
                        if (rail)
                        {
                            if (!bridged) AddDraped(blocks, Obb2.AlongSegment(At(a0, y), At(a1, y), half, 0f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
                            continue;
                        }

                        var piece = Obb2.AlongSegment(At(a0, y), At(a1, y), half, 0f);
                        AddDraped(blocks, piece, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, Terrain.RangeUnder(piece).High + 0.05f - floor);
                    }
                }

                if (end - stop > 0.1f) Band(stop, end, qo + wall * 0.5f, wall * 0.5f, rail: false);
                if (backEnd - behindStop > 0.1f) Band(behindStop, backEnd, qo + wall * 1.5f, wall * 0.5f, rail: false);
                if (end + 0.05f - railStop > 0.3f) Band(railStop, end + 0.05f, qo + 0.25f, 0.05f, rail: true);
            }
        }

        if (channels.Miter)
        {
            // Where two canals of different widths meet, a wall on the miter across the step, on the narrower one's side.
            int narrow = channels.Inner(0) <= channels.Inner(1) ? 0 : 1, wide = 1 - narrow;
            if (channels.Inner(wide) - channels.Inner(narrow) > 0.05f)
            {
                var toNarrow = narrow == 0 ? channels.Split : -channels.Split;
                var miter = GeometryMath.Perpendicular(channels.Split);
                foreach (float innerSide in new[] { 1f, -1f })
                {
                    Vector2 OnMiter(int i)
                    {
                        float side = innerSide * channels.InnerSide(i), y = side * channels.Inner(i);
                        return node.Point + node.Canals[i].Out * channels.ToMiter(i, y) + GeometryMath.Perpendicular(node.Canals[i].Out) * y;
                    }

                    Vector2 a = OnMiter(narrow), b = OnMiter(wide);
                    if (Vector2.Distance(a, b) < 0.1f || !sq.Contains(a) || !sq.Contains(b)) continue;
                    var dir = Vector2.Normalize(b - a);
                    bool bridged = UnderBridge((a + b) * 0.5f, 0.5f);
                    var riser = Obb2.AlongSegment(a + toNarrow * wall, b + toNarrow * wall, wall, 0f);
                    AddDraped(blocks, riser, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, Terrain.RangeUnder(riser).High + 0.05f - floor);
                    if (!bridged) AddDraped(blocks, Obb2.AlongSegment(a + toNarrow * 0.25f - dir * 0.05f, b + toNarrow * 0.25f + dir * 0.05f, 0.05f, 0f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
                }
            }
        }
        else
        {
            // Where a channel runs past the node into ground no other channel takes (a narrower canal meeting wider ones),
            // a wall across its end.
            for (int i = 0; i < channels.Count; i++)
            {
                var o = node.Canals[i].Out;
                var across = GeometryMath.Perpendicular(o);
                float qo = channels.Inner(i), a = -channels.Overrun(i);
                Vector2 At(float s, float y) => node.Point + o * s + across * y;
                float reach = qo + wall;
                // (Not where another canal's wall already runs along it.)
                bool AlongWall(Vector2 p) => Enumerable.Range(0, channels.Count).Any(j => j != i && channels.NearWall(j, p));
                foreach (var (t0, t1) in Runs(2f * reach, t => !channels.Water(At(a - 0.3f, t - reach), 0f) && channels.Water(At(a + 0.3f, t - reach), 0f) && !AlongWall(At(a - 0.3f, t - reach)), 0.1f))
                {
                    float y0 = t0 - reach, y1 = t1 - reach;
                    if (y1 - y0 < 0.1f || !sq.Contains(At(a - wall, (y0 + y1) * 0.5f))) continue;
                    bool bridged = UnderBridge(At(a - wall, (y0 + y1) * 0.5f), 0.5f);
                    var band = Obb2.AlongSegment(At(a - wall, y0), At(a - wall, y1), wall, 0f);
                    AddDraped(blocks, band, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, Terrain.RangeUnder(band).High + 0.05f - floor);
                    if (!bridged) AddDraped(blocks, Obb2.AlongSegment(At(a - 0.25f, y0 - 0.05f), At(a - 0.25f, y1 + 0.05f), 0.05f, 0f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
                }
            }
        }

        // The fill: half-meter cells wholly outside every channel (by their corners), joined in runs along each row.
        // (Reaching 5 cm into the side walls, off the plane of the bed's sides.)
        const float Cell = 0.5f;
        float edge = inner + 0.05f;
        int n = (int)MathF.Ceiling(2f * edge / Cell);
        float step = 2f * edge / n;
        for (int row = 0; row < n; row++)
        {
            float z0 = -edge + row * step, z1 = z0 + step;
            int? first = null;
            for (int col = 0; col <= n; col++)
            {
                bool solid = false;
                if (col < n)
                {
                    float x0 = -edge + col * step;
                    var center = sq.ToWorld(new Vector2(x0 + step * 0.5f, (z0 + z1) * 0.5f));
                    solid = channels.Corner(center, step * 0.72f) && !UnderBridge(center, 0.5f);
                }

                if (solid)
                {
                    first ??= col;
                    continue;
                }

                if (first is { } c0)
                {
                    var run = Local(sq, -edge + c0 * step, -edge + col * step, z0, z1);
                    AddDraped(blocks, run, Terrain.SurfaceAt, -0.02f, BlockKind.RetainingWall, Terrain.RangeUnder(run).High - floor);
                    first = null;
                }
            }
        }
    }

    /// <summary>
    /// The bridges: wherever a street's slab reaches over canal ground (a canal or a basin), a concrete soffit under it and
    /// railings along the outer edges of its sidewalks, following the street piece by piece (half a meter past the canal
    /// either way). Each street is worked out alone, so a street crossing two canals or a basin gets one bridge; a piece is
    /// built by the column holding its middle. Where streets meet over a canal, their railings stop at the junction's
    /// round pad and railings run round the pad's rim over the water instead.
    /// </summary>
    private void AddBridges(List<Block> blocks, Rect2 chunk, List<RoadEdge> canals)
    {
        if (canals.Count == 0) return;
        var ground = canals.SelectMany(CanalGround).ToList();
        var bounds = ground.Select(g => g.Bounds()).ToList();
        bool OverCanal(Vector2 p) => ground.Any(g => g.Contains(p));

        // (Streets from well beyond the column: which of them a railing runs into must not depend on which column asks.)
        var near = chunk.Expand(48f);
        var streets = Roads.EdgesNear(near, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(near, RoadClass.Arterial));

        // Every junction's pad (one per street end, as wide as the widest street meeting there; see AddStreets).
        var pads = new Dictionary<Vector2, float>();
        foreach (var e in streets)
        foreach (var end in new[] { e.Points[0], e.Points[^1] })
        {
            pads[end] = MathF.Max(pads.GetValueOrDefault(end), e.Width * 0.5f + Config.StreetSetback);
        }

        // (Inside a street's pieces as laid, square-ended: a round end would take in the junction's pad, whose rim is railed.)
        static bool InPiece(Vector2 p, Vector2 a, Vector2 b, float half)
        {
            var d = b - a;
            float length = d.Length();
            if (length < 1e-4f) return false;
            d /= length;
            var r = p - a;
            float t = Vector2.Dot(r, d);
            return t > 0f && t < length && MathF.Abs(r.X * d.Y - r.Y * d.X) < half;
        }

        bool InEdge(RoadEdge e, Vector2 p, float margin) => e.Bounds.Expand(e.Width * 0.5f + Config.StreetSetback + margin).Contains(p)
            && e.Segments.Any(sg => InPiece(p, sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback + margin));
        bool InStreet(Vector2 p, float margin) => streets.Any(e => InEdge(e, p, margin));
        bool InPad(Vector2 p, Vector2? except = null) => pads.Any(kv => kv.Key != except && Vector2.Distance(p, kv.Key) < kv.Value - 0.3f);

        foreach (var street in streets)
        {
            float half = street.Width * 0.5f + Config.StreetSetback;
            bool InOtherStreet(Vector2 p) => streets.Any(e => !ReferenceEquals(e, street) && InEdge(e, p, -0.3f));
            for (int k = 0; k < street.Segments.Count; k++)
            {
                var s = street.Segments[k];
                var reach = s.Bounds.Expand(half);
                if (!bounds.Any(b => b.Overlaps(reach))) continue;
                float length = Vector2.Distance(s.A, s.B);
                if (length < 0.05f) continue;
                var along = (s.B - s.A) / length;
                var across = GeometryMath.Perpendicular(along);
                bool Over(float t)
                {
                    var p = s.A + along * t;
                    return OverCanal(p) || OverCanal(p + across * half) || OverCanal(p - across * half);
                }

                foreach (var (a, b) in Runs(length, Over)) AddBridgeSoffit(blocks, chunk, s.A + along * a, s.A + along * b, half);

                // Railings along each edge of the deck wherever it is over canal ground, except where it runs into another
                // street or a junction's pad (whose rim then takes the railings over).
                foreach (float side in new[] { -1f, 1f })
                {
                    var offset = across * (side * (half - 0.2f));
                    bool Railed(float t)
                    {
                        var p = s.A + along * t + offset;
                        return OverCanal(p) && !InStreet(p, -0.3f) && !InPad(p);
                    }

                    foreach (var (a, b) in Runs(length, Railed, 0.25f)) AddBridgeRailing(blocks, chunk, s.A + along * a + offset, s.A + along * b + offset, Roads.StreetHeight);
                }

                // Where the street bends, the outside of the bend: its soffit (the road's bevel piece, see AddStreets), and
                // the railing across from one piece's edge to the next.
                if (k == 0) continue;
                var before = street.Segments[k - 1];
                var turnFrom = Vector2.Normalize(before.B - before.A);
                if (Obb2.Joint(before.A, s.A, s.B, half) is not { } joint) continue;
                if (chunk.Contains(s.A) && joint.Corners().Append(joint.Center).Any(OverCanal) && Obb2.Joint(before.A, s.A, s.B, half + 0.03f) is { } under)
                {
                    AddDraped(blocks, under, Roads.StreetHeight, SoffitLift, BlockKind.Ledge, 0.6f);
                }

                float outside = turnFrom.X * along.Y - turnFrom.Y * along.X > 0f ? -1f : 1f;
                var from = s.A + GeometryMath.Perpendicular(turnFrom) * (outside * (half - 0.2f));
                var to = s.A + across * (outside * (half - 0.2f));
                float chord = Vector2.Distance(from, to);
                if (chord < 0.05f) continue;
                var dir = (to - from) / chord;
                bool RailedAcross(float t)
                {
                    var p = from + dir * t;
                    return OverCanal(p) && !InOtherStreet(p) && !InPad(p);
                }

                foreach (var (a, b) in Runs(chord, RailedAcross, 0.1f)) AddBridgeRailing(blocks, chunk, from + dir * a, from + dir * b, Roads.StreetHeight);
            }
        }

        foreach (var (center, radius) in pads)
        {
            if (!chunk.Contains(center) || !bounds.Any(b => b.Overlaps(Rect2.Around(center, center, radius)))) continue;
            // A pad over the water gets a soffit under it like the streets', and railings round its rim.
            bool padOver = OverCanal(center) || Enumerable.Range(0, 16).Any(k => OverCanal(center + new Vector2(MathF.Cos(k * MathF.PI / 8f), MathF.Sin(k * MathF.PI / 8f)) * radius));
            if (padOver) AddRoundPad(blocks, center, Roads.StreetHeight, SoffitLift, radius + 0.03f, BlockKind.Ledge, 0.6f);
            AddPadRailings(blocks, center, radius, p => OverCanal(p) && !InStreet(p, 0.05f) && !InPad(p, center));
        }
    }

    /// <summary>The stretches of a segment <paramref name="length"/> long, sampled every <paramref name="step"/>, where
    /// <paramref name="over"/> holds, each a step longer either way (within the segment).</summary>
    private static IEnumerable<(float From, float To)> Runs(float length, Func<float, bool> over, float step = 0.5f)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(length / step));
        float? first = null;
        float last = 0f;
        for (int k = 0; k <= steps; k++)
        {
            float t = length * k / steps;
            bool on = over(t);
            if (on)
            {
                first ??= t;
                last = t;
            }

            if ((!on || k == steps) && first is { } from)
            {
                yield return (MathF.Max(0f, from - step), MathF.Min(length, last + step));
                first = null;
            }
        }
    }

    /// <summary>Railings round a junction pad, 20 cm in from its rim, wherever <paramref name="railed"/> holds (over canal
    /// ground, not where a street leaves the junction).</summary>
    private void AddPadRailings(List<Block> blocks, Vector2 center, float radius, Func<Vector2, bool> railed)
    {
        const int Sides = 16;
        float r = radius - 0.2f, halfSide = r * MathF.Tan(MathF.PI / Sides);
        for (int k = 0; k < Sides; k++)
        {
            float angle = k * 2f * MathF.PI / Sides;
            var normal = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var tangent = GeometryMath.Perpendicular(normal);
            var start = center + normal * r - tangent * halfSide;
            foreach (var (a, b) in Runs(halfSide * 2f, t => railed(start + tangent * t), 0.25f))
            {
                AddRailing(blocks, start + tangent * a, start + tangent * b, Roads.StreetHeight);
            }
        }
    }

    /// <summary>One piece of a bridge's soffit along a street from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private void AddBridgeSoffit(List<Block> blocks, Rect2 chunk, Vector2 a, Vector2 b, float half)
    {
        if (Vector2.Distance(a, b) < 0.3f || !chunk.Contains((a + b) * 0.5f)) return;
        // (3 cm wider and longer than the slab, so the slab's sides stand inside it rather than in the plane of its own.)
        AddDraped(blocks, Obb2.AlongSegment(a, b, half + 0.03f, 0.03f), Roads.StreetHeight, SoffitLift, BlockKind.Ledge, 0.6f);
    }

    /// <summary>One piece of a bridge's railings, owned by the column holding its middle.</summary>
    private void AddBridgeRailing(List<Block> blocks, Rect2 chunk, Vector2 a, Vector2 b, Func<Vector2, float> height)
    {
        if (chunk.Contains((a + b) * 0.5f)) AddRailing(blocks, a, b, height);
    }

    /// <summary>A railing 10 cm thick from <paramref name="a"/> to <paramref name="b"/>, draped over a height surface.</summary>
    private void AddRailing(List<Block> blocks, Vector2 a, Vector2 b, Func<Vector2, float> height)
    {
        if (Vector2.Distance(a, b) < 0.3f) return;
        AddDraped(blocks, Obb2.AlongSegment(a, b, 0.05f, 0f), height, 1.02f, BlockKind.Railing, 1.05f);
    }
}
