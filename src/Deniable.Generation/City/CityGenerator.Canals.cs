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

    /// <summary>The paved promenade along the top of each wall.</summary>
    private const float PromenadeWidth = 3.4f;

    /// <summary>Where a canal meets its node: a basin (square) or straight on into the next canal.</summary>
    private sealed record CanalNode(Vector2 Point, bool Basin, Obb2 Square, float Level, List<(RoadEdge Canal, Vector2 Out)> Canals);

    /// <summary>A canal's pieces between its ends (trimmed at basins, run on at straight joints), and its ends' nodes.</summary>
    private sealed record CanalShape(RoadEdge Canal, float WaterHalf, float Half, float Level, CanalNode Start, CanalNode End,
        List<(Obb2 Frame, int Index)> Pieces);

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
        float level = meeting.Max(m => m.Canal.Heights[0]);
        float half = meeting.Max(m => RoadNetwork.CanalHalf(WaterHalfOf(m.Canal)));
        bool straight = meeting.Count == 2
            && Vector2.Dot(meeting[0].Out, -meeting[1].Out) >= MathF.Cos(CanalStraightTurn)
            && meeting[0].Canal.Heights[0] == meeting[1].Canal.Heights[0]
            && meeting[0].Canal.Width == meeting[1].Canal.Width;
        var first = meeting[0].Out;
        var square = new Obb2(p, new Vector2(half), MathF.Atan2(first.Y, first.X));
        return _canalNodes.Set((p.X, p.Y), new CanalNode(p, !straight, square, level, meeting));
    }

    private CanalShape ShapeOf(RoadEdge canal)
    {
        if (_canalShapes.TryGetValue(canal.Id, out var cached)) return cached;

        float waterHalf = WaterHalfOf(canal), half = RoadNetwork.CanalHalf(waterHalf);
        var start = CanalNodeAt(canal.Points[0]);
        var end = CanalNodeAt(canal.Points[^1]);
        float Trim(CanalNode node)
        {
            if (node.Basin) return node.Square.HalfExtents.X;
            var other = node.Canals.First(m => m.Canal.Id != canal.Id);
            var mine = node.Canals.First(m => m.Canal.Id == canal.Id);
            float turn = MathF.Acos(Math.Clamp(Vector2.Dot(mine.Out, -other.Out), -1f, 1f));
            return -(half * MathF.Tan(turn * 0.5f) + 0.2f);
        }

        float t0 = Trim(start), t1 = Trim(end);
        var pieces = new List<(Obb2, int)>();
        var segments = canal.Segments;
        for (int k = 0; k < segments.Count; k++)
        {
            var a = segments[k].A;
            var b = segments[k].B;
            var d = Vector2.Normalize(b - a);
            if (k == 0) a += d * t0;
            if (k == segments.Count - 1) b -= d * t1;
            if (Vector2.Dot(b - a, d) <= 0.5f) continue;
            pieces.Add((Obb2.AlongSegment(a, b, 1f, 0f), k));
        }

        return _canalShapes.Set(canal.Id, new CanalShape(canal, waterHalf, half, canal.Heights[0], start, end, pieces));
    }

    /// <summary>The ground a canal takes (out to its walls' outer faces): its pieces, and its basins.</summary>
    private IEnumerable<Obb2> CanalGround(RoadEdge canal)
    {
        var shape = ShapeOf(canal);
        foreach (var (frame, _) in shape.Pieces)
        {
            yield return Local(frame, -frame.HalfExtents.X, frame.HalfExtents.X, -shape.Half, shape.Half);
        }

        if (shape.Start.Basin) yield return shape.Start.Square;
        if (shape.End.Basin) yield return shape.End.Square;
    }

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
    private readonly record struct CanalCrossing(Vector2 Point, Vector2 Along, float Half, float Sine);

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
                found.Add(new CanalCrossing(p, along, street.Width * 0.5f + setback, sine));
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

    /// <summary>Every canal piece and basin this column owns (pieces by their segment's middle, basins by their node), and the bridges over them.</summary>
    private void AddCanals(List<Block> blocks, Rect2 chunk, List<RoadEdge> canals, List<RoadEdge> streets)
    {
        var basins = new HashSet<(float, float)>();
        foreach (var canal in canals)
        {
            var shape = ShapeOf(canal);
            // (At a straight joint the pieces run on past the node, under the next canal's bridges too.)
            var own = CrossingsOf(canal, streets, Config.StreetSetback);
            var crossings = own.ToList();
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
            }

            foreach (var crossing in own)
            {
                if (chunk.Contains(crossing.Point)) AddBridge(blocks, shape, crossing);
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
    /// ground, a parapet along them broken for bridges and steps), a weir where the water at an end stands higher.
    /// Then what goes along it: steps down, lamps and a promenade, outfalls, boats.
    /// </summary>
    private void AddCanalPiece(List<Block> blocks, CanalShape shape, Obb2 frame, int index, List<CanalCrossing> crossings, List<RoadEdge> streets)
    {
        // (One random stream for the piece, drawn in a fixed order: steps, then per side lamps, outfall, boat.)
        var rng = new Rng(Hash(shape.Canal.Id, Salt.Canals, 100 + index));
        float hx = frame.HalfExtents.X, level = shape.Level, bed = level - RoadNetwork.CanalDepth;
        var cs = new CanalSection(shape.WaterHalf, shape.WaterHalf + RoadNetwork.CanalQuay, shape.Half, bed - CanalBedThickness, bed, level,
            level + RoadNetwork.CanalQuayRise);

        Add(blocks, Local(frame, -hx, hx, -cs.Water, cs.Water), cs.Floor, cs.Bed, BlockKind.Ledge);
        Add(blocks, Local(frame, -hx, hx, -cs.Water, cs.Water), cs.Bed, cs.Level, BlockKind.Water);
        foreach (float side in new[] { -1f, 1f })
        {
            Add(blocks, Local(frame, -hx, hx, side > 0f ? cs.Water : -cs.Quay, side > 0f ? cs.Quay : -cs.Water), cs.Floor, cs.QuayTop, BlockKind.RetainingWall);
        }

        AddWeirs(blocks, shape, frame, index, cs);
        var gaps = GapsAlong(frame, crossings, cs);
        var steps = PlanSteps(frame, cs, gaps, ref rng);

        foreach (float side in new[] { -1f, 1f })
        {
            float wallTop = AddCanalWall(blocks, frame, cs, gaps, steps, side);
            AddPromenade(blocks, frame, cs, gaps, streets, side, ref rng);
            AddOutfall(blocks, frame, cs, gaps, side, wallTop, ref rng);
            AddMooredBoat(blocks, frame, cs, side, ref rng);
        }

        foreach (var flight in steps) AddCanalSteps(blocks, frame, cs, flight);
    }

    /// <summary>Weirs at a piece's ends where the basin's water stands higher (set 5 cm in from the water's end and 10 cm
    /// into the walls, off the planes of the water's faces).</summary>
    private static void AddWeirs(List<Block> blocks, CanalShape shape, Obb2 frame, int index, CanalSection cs)
    {
        float hx = frame.HalfExtents.X, w = cs.Water + 0.1f;
        if (index == 0 && shape.Start.Basin && shape.Start.Level > cs.Level + 0.01f)
        {
            Add(blocks, Local(frame, -hx + 0.05f, -hx + 0.65f, -w, w), cs.Bed, shape.Start.Level - 0.05f, BlockKind.Ledge);
        }

        if (index == shape.Canal.Segments.Count - 1 && shape.End.Basin && shape.End.Level > cs.Level + 0.01f)
        {
            Add(blocks, Local(frame, hx - 0.65f, hx - 0.05f, -w, w), cs.Bed, shape.End.Level - 0.05f, BlockKind.Ledge);
        }
    }

    /// <summary>Where streets cross along a piece (in its own frame). The promenade, out past the walls, keeps clear of
    /// a skewed street's whole width out there.</summary>
    private static CanalGaps GapsAlong(Obb2 frame, List<CanalCrossing> crossings, CanalSection cs)
    {
        float hx = frame.HalfExtents.X;
        var gaps = new CanalGaps(new List<(float, float)>(), new List<(float, float)>());
        foreach (var c in crossings)
        {
            float x = frame.ToLocal(c.Point).X;
            float reach = c.Half / c.Sine + 1f;
            float skew = (cs.Wall + PromenadeWidth) * MathF.Abs(Vector2.Dot(c.Along, frame.AxisX)) / c.Sine;
            if (x + reach > -hx - 2f && x - reach < hx + 2f) gaps.Bridges.Add((x - reach, x + reach));
            if (x + reach + skew > -hx - 2f && x - reach - skew < hx + 2f) gaps.Promenade.Add((x - reach - skew, x + reach + skew));
        }

        return gaps;
    }

    /// <summary>Now and then a flight of steps down the wall to a quay, clear of the bridges.</summary>
    private List<CanalSteps> PlanSteps(Obb2 frame, CanalSection cs, CanalGaps gaps, ref Rng rng)
    {
        var steps = new List<CanalSteps>();
        if (!rng.Chance(0.45f)) return steps;

        float hx = frame.HalfExtents.X;
        float side = rng.Chance(0.5f) ? 1f : -1f;
        float x0 = rng.Range(-hx + 1f, MathF.Max(-hx + 1.1f, hx - 7f));
        var top = frame.ToWorld(new Vector2(x0 + 6f, side * (cs.Quay + RoadNetwork.CanalWall * 0.5f)));
        int count = Math.Max(1, (int)MathF.Round((Terrain.SurfaceAt(top) - cs.QuayTop) / StairRiser));
        float run = count * StairTread;
        if (x0 + run <= hx + 0.5f && !gaps.Bridges.Any(b => x0 + run + 1f > b.From && x0 - 1f < b.To)) steps.Add(new CanalSteps(x0, side, run));
        return steps;
    }

    /// <summary>
    /// The wall on one side, its top following the ground behind it (under a bridge, under its soffit), and the parapet on
    /// it, broken where streets cross and where steps come up. The parapet's ends reach past the wall's breaks and the
    /// piece's ends (5 cm back, 25 forward, so its tile joints never line up with the wall's either), never in the plane
    /// of the wall's end faces. Returns the wall's highest top.
    /// </summary>
    private float AddCanalWall(List<Block> blocks, Obb2 frame, CanalSection cs, CanalGaps gaps, List<CanalSteps> steps, float side)
    {
        float hx = frame.HalfExtents.X;
        float y0 = side > 0f ? cs.Quay : -cs.Wall, y1 = side > 0f ? cs.Wall : -cs.Quay;
        float wallTop = Terrain.RangeUnder(Local(frame, -hx, hx, y0, y1)).High + 0.05f;
        float thickness = wallTop - cs.Floor;
        float wx = -hx;
        foreach (var (b0, b1) in gaps.Bridges.OrderBy(b => b.From).Append((hx, hx)))
        {
            float to = Math.Clamp(b0, -hx, hx), next = Math.Clamp(b1, -hx, hx);
            if (to - wx > 0.02f) AddDraped(blocks, Local(frame, wx, to, y0, y1), Terrain.SurfaceAt, 0.05f, BlockKind.RetainingWall, thickness);
            if (next - to > 0.02f) AddDraped(blocks, Local(frame, to, next, y0, y1), Terrain.SurfaceAt, -BridgeSlab - 0.1f, BlockKind.RetainingWall, thickness);
            wx = MathF.Max(wx, next);
        }

        var breaks = gaps.Bridges.Concat(steps.Where(s => s.Side == side).Select(s => (s.X + s.Run - 0.9f, s.X + s.Run + 0.9f))).OrderBy(g => g.Item1);
        float ra = side > 0f ? cs.Wall - 0.4f : -cs.Wall + 0.3f;
        float from = -hx - 0.05f;
        foreach (var (g0, g1) in breaks.Append((hx, hx)))
        {
            float to = MathF.Min(g0, hx) + 0.25f;
            if (to - from > 0.3f) AddDraped(blocks, Local(frame, from, to, ra, ra + 0.1f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
            from = MathF.Max(from, g1 - 0.05f);
        }

        return wallTop;
    }

    /// <summary>Lamps along the top of one wall, and a paved promenade (in tiles of at most 4 m, each left out where it
    /// would touch a street's sidewalk or junction).</summary>
    private void AddPromenade(List<Block> blocks, Obb2 frame, CanalSection cs, CanalGaps gaps, List<RoadEdge> streets, float side, ref Rng rng)
    {
        float hx = frame.HalfExtents.X;
        for (float x = -hx + (side > 0f ? 4f : 14f); x < hx - 1f; x += 20f)
        {
            var at = frame.ToWorld(new Vector2(x, side * (cs.Wall + 0.7f)));
            if (gaps.Promenade.Any(b => x > b.From - 2f && x < b.To + 2f) || TouchesStreet(new Obb2(at, new Vector2(0.5f), frame.Yaw), streets)) continue;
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
                if (!TouchesStreet(tile, streets)) Pave(blocks, tile, StonePaving);
            }

            pa = MathF.Max(pa, g1);
        }
    }

    /// <summary>An outfall pipe in one wall now and then, high over the quay.</summary>
    private static void AddOutfall(List<Block> blocks, Obb2 frame, CanalSection cs, CanalGaps gaps, float side, float wallTop, ref Rng rng)
    {
        if (!rng.Chance(0.3f)) return;
        float hx = frame.HalfExtents.X;
        float x = rng.Range(-hx + 1f, hx - 1f);
        if (gaps.Bridges.Any(b => x > b.From && x < b.To) || wallTop <= cs.QuayTop + 3.4f) return;
        float face = side * cs.Quay;
        Add(blocks, Local(frame, x - 0.5f, x + 0.5f, MathF.Min(face, face - side * 0.8f), MathF.Max(face, face - side * 0.8f)),
            cs.QuayTop + 2.2f, cs.QuayTop + 3f, BlockKind.Machine, 1);
    }

    /// <summary>Now and then a boat moored along one quay: a hull, a cabin, sometimes a lit window.</summary>
    private static void AddMooredBoat(List<Block> blocks, Obb2 frame, CanalSection cs, float side, ref Rng rng)
    {
        float hx = frame.HalfExtents.X;
        if (hx <= 5f || !rng.Chance(0.35f)) return;
        float length = MathF.Min(rng.Range(5f, 8f), hx * 2f - 2f) * 0.5f, x = rng.Range(-hx + length + 0.5f, hx - length - 0.5f);
        float y = side * (cs.Water - 1.4f), beam = 1.1f;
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
        AddStairsIn(blocks, flight, MathF.Min(-ya, -yb), MathF.Max(-ya, -yb), 0f, run, cs.QuayTop, Terrain.SurfaceAt(top) + 0.05f, towardPositiveZ: true);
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

    /// <summary>A basin where canals meet, turn, end or change level: bed and water at the node's (highest) level, walled
    /// on every side, or part of a side, that no canal leaves through.</summary>
    private void AddBasin(List<Block> blocks, CanalNode node, List<RoadEdge> streets)
    {
        var sq = node.Square;
        float h = sq.HalfExtents.X, inner = h - RoadNetwork.CanalWall;
        float bed = node.Level - RoadNetwork.CanalDepth, floor = bed - CanalBedThickness;
        Add(blocks, Local(sq, -inner, inner, -inner, inner), floor, bed, BlockKind.Ledge);
        Add(blocks, Local(sq, -inner, inner, -inner, inner), bed, node.Level, BlockKind.Water);

        // Each side: open where a canal leaves through it (as wide as that canal), walled elsewhere.
        var crossings = node.Canals.SelectMany(m => CrossingsOf(m.Canal, streets, Config.StreetSetback)).ToList();
        for (int k = 0; k < 4; k++)
        {
            var normal = k switch { 0 => sq.AxisX, 1 => -sq.AxisX, 2 => sq.AxisZ, _ => -sq.AxisZ };
            var tangent = new Vector2(-normal.Y, normal.X);
            var openings = node.Canals.Where(m => Vector2.Dot(m.Out, normal) > 0.7071f)
                .Select(m => RoadNetwork.CanalHalf(WaterHalfOf(m.Canal)) - RoadNetwork.CanalWall).ToList();
            float open = openings.Count > 0 ? openings.Max() : 0f;
            var side = new Obb2(node.Point + normal * (h - RoadNetwork.CanalWall * 0.5f), new Vector2(h, RoadNetwork.CanalWall * 0.5f), MathF.Atan2(tangent.Y, tangent.X));
            // Through an opening, the water and bed run out to the square's edge to meet the canal's.
            if (open > 0f)
            {
                var strip = Local(side, -open, open, -RoadNetwork.CanalWall * 0.5f, RoadNetwork.CanalWall * 0.5f);
                Add(blocks, strip, floor, bed, BlockKind.Ledge);
                Add(blocks, strip, bed, node.Level, BlockKind.Water);
            }

            foreach (var (t0, t1) in open > 0f ? new[] { (-h, -open), (open, h) } : new[] { (-h, h) })
            {
                if (t1 - t0 < 0.05f) continue;
                var wall = Local(side, t0, t1, -RoadNetwork.CanalWall * 0.5f, RoadNetwork.CanalWall * 0.5f);
                float wallTop = Terrain.RangeUnder(wall).High + 0.05f;
                bool crossed = crossings.Any(c => wall.IntersectsSegment(c.Point - c.Along * 40f, c.Point + c.Along * 40f, c.Half));
                AddDraped(blocks, wall, Terrain.SurfaceAt, crossed ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, wallTop - floor);
                // The parapet: from corner to corner it meets the next side's at its middle line; at an opening it
                // reaches 5 cm past the wall's end, off the plane of the wall's end face.
                float r0 = t0 <= -h + 0.01f ? -h + RoadNetwork.CanalWall * 0.5f : t0 - 0.05f;
                float r1 = t1 >= h - 0.01f ? h - RoadNetwork.CanalWall * 0.5f : t1 + 0.05f;
                if (!crossed && r1 - r0 > 0.3f) AddDraped(blocks, Local(side, r0, r1, -0.05f, 0.05f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
            }
        }
    }

    /// <summary>
    /// A bridge where a street crosses a canal: a concrete soffit under the street's (thinned) slab across the canal and
    /// its walls, and railings along the outer edges of its sidewalks.
    /// </summary>
    private void AddBridge(List<Block> blocks, CanalShape shape, CanalCrossing c)
    {
        float span = MathF.Min(40f, (shape.Half + 1f) / c.Sine + 1f);
        var deck = new Obb2(c.Point, new Vector2(span, c.Half), MathF.Atan2(c.Along.Y, c.Along.X));
        AddDraped(blocks, deck, Roads.StreetHeight, -BridgeSlab + 0.05f, BlockKind.Ledge, 0.6f);
        foreach (float side in new[] { -1f, 1f })
        {
            float y = side * (c.Half - 0.2f);
            AddDraped(blocks, Local(deck, -span, span, y - 0.05f, y + 0.05f), Roads.StreetHeight, 1.02f, BlockKind.Railing, 1.05f);
        }
    }
}
