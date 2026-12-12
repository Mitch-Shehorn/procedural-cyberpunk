using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// What goes along the canals: now and then a flight of steps down a wall to the quay (a landing at the top, the parapet
/// open beside it), boats moored at the quays, outfall pipes high in the walls, and along the top of the walls a paved
/// promenade with lamps. Steps, boats and pipes go only where the canal's own wall runs (on the outline, clear of
/// pools, bridges and each other).
/// </summary>
public sealed partial class CityGenerator
{
    /// <summary>A canal's measures across (from its centerline): water out to <see cref="Water"/>, quay to <see cref="Quay"/>,
    /// wall to <see cref="Wall"/>; heights of its bed, water and quays.</summary>
    private readonly record struct CanalSection(float Water, float Quay, float Wall, float Floor, float Bed, float Level, float QuayTop)
    {
        public static CanalSection Of(CanalPlan plan) => new(plan.WaterHalf, plan.WaterHalf + RoadNetwork.CanalQuay, plan.Half, plan.Floor,
            plan.Level - RoadNetwork.CanalDepth, plan.Level, plan.QuayTop);
    }

    /// <summary>A flight of steps down a canal's wall on segment <see cref="Segment"/>: from <see cref="X"/> along the
    /// segment's frame, on <see cref="Side"/>, <see cref="Run"/> long; <see cref="Landing"/> is the ground its landing and
    /// the open parapet beside it take.</summary>
    private readonly record struct CanalFlight(CanalPlan Plan, int Segment, Obb2 Frame, float X, float Side, float Run, Obb2 Landing);

    private static bool InCanalAreas(List<CanalArea> areas, Vector2 p) => areas.Any(a => a.Box.Contains(p));

    /// <summary>A canal segment's frame: local X along it (half its length either way), local Y across.</summary>
    private static Obb2 SegmentFrame(RoadSegment segment) => Obb2.AlongSegment(segment.A, segment.B, 1f, 0f);

    /// <summary>The flights of steps along a canal: now and then one per segment, on a side where the canal's own wall runs
    /// the whole way (the outline there), clear of bridges.</summary>
    private List<CanalFlight> PlanCanalSteps(CanalPlan plan, List<CanalArea> areas, StreetDecks decks)
    {
        var flights = new List<CanalFlight>();
        var cs = CanalSection.Of(plan);
        for (int index = 0; index < plan.Canal.Segments.Count; index++)
        {
            var rng = new Rng(Hash(plan.Canal.Id, Salt.Canals, 100 + index));
            if (!rng.Chance(0.45f)) continue;
            var frame = SegmentFrame(plan.Canal.Segments[index]);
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
            if (x0 + reach > hx + 0.5f) continue;
            bool clear = true;
            for (float x = x0 - 0.5f; x <= x0 + reach + 0.5f && clear; x += 0.5f)
            {
                var wallIn = frame.ToWorld(new Vector2(x, side * (cs.Wall - 0.3f)));
                var wallOut = frame.ToWorld(new Vector2(x, side * (cs.Wall + 0.3f)));
                var quay = frame.ToWorld(new Vector2(x, side * (cs.Quay - 1.5f)));
                clear = InCanalAreas(areas, wallIn) && !InCanalAreas(areas, wallOut) && InCanalAreas(areas, quay) && !decks.Over(wallIn, 1f)
                    && !areas.Any(a => a.Key.Kind == 1 && a.Box.Contains(quay));
            }

            if (!clear) continue;
            float y0 = side * (cs.Quay - 1.5f), y1 = side * cs.Wall;
            var landing = Local(frame, x0 + run - 0.2f, x0 + reach + 0.2f, MathF.Min(y0, y1), MathF.Max(y0, y1));
            flights.Add(new CanalFlight(plan, index, frame, x0, side, run, landing));
        }

        return flights;
    }

    /// <summary>The steps, boats and pipes on the segments this column owns, and the promenade and lamps along the
    /// outline cells it owns.</summary>
    private void AddCanalDressing(List<Block> blocks, Rect2 chunk, List<CanalPlan> plans, List<CanalArea> areas,
        List<(OutlinePiece Piece, int Previous, int Next)> outline, StreetDecks decks, List<CanalFlight> flights, List<RoadEdge> streets)
    {
        foreach (var flight in flights)
        {
            if (chunk.Contains(flight.Plan.Canal.Segments[flight.Segment].Midpoint)) AddCanalSteps(blocks, flight.Frame, CanalSection.Of(flight.Plan), flight);
        }

        foreach (var plan in plans)
        {
            var cs = CanalSection.Of(plan);
            for (int index = 0; index < plan.Canal.Segments.Count; index++)
            {
                var segment = plan.Canal.Segments[index];
                if (!chunk.Contains(segment.Midpoint)) continue;
                var rng = new Rng(Hash(plan.Canal.Id, Salt.Canals, 200 + index));
                var frame = SegmentFrame(segment);
                foreach (float side in new[] { -1f, 1f })
                {
                    AddOutfall(blocks, frame, cs, side, areas, decks, flights, ref rng);
                    AddMooredBoat(blocks, frame, cs, side, areas, ref rng);
                }
            }
        }

        AddPromenade(blocks, chunk, outline, streets);
    }

    /// <summary>A flight of steps from the top down to a quay, against the wall.</summary>
    private void AddCanalSteps(List<Block> blocks, Obb2 frame, CanalSection cs, CanalFlight flight)
    {
        float x0 = flight.X, side = flight.Side, run = flight.Run;
        var d = frame.AxisX;
        var steps = new Obb2(frame.ToWorld(new Vector2(x0, 0f)), Vector2.One, MathF.Atan2(-d.X, d.Y)); // local +Z along the canal, local X = -(canal's local Y)
        float ya = side * (cs.Quay - 1.5f), yb = side * (cs.Quay - 0.05f);
        var top = frame.ToWorld(new Vector2(x0 + run, side * (cs.Quay + RoadNetwork.CanalWall * 0.5f)));
        float high = Terrain.SurfaceAt(top) + 0.05f;
        AddStairsIn(blocks, steps, MathF.Min(-ya, -yb), MathF.Max(-ya, -yb), 0f, run, cs.QuayTop, high, towardPositiveZ: true);

        // A landing at the top, level with the wall's top (the parapet is open beside it), railed on its open sides, and
        // a handrail up the flight's open side.
        float y0 = MathF.Min(ya, yb), y1 = MathF.Max(ya, yb), edge = ya - side * 0.05f;
        Add(blocks, Local(frame, x0 + run, x0 + run + CanalLanding, y0, y1), cs.QuayTop, high, BlockKind.RetainingWall);
        Add(blocks, Local(frame, x0 + run + CanalLanding - 0.1f, x0 + run + CanalLanding, y0, y1), high, high + 1.05f, BlockKind.Railing);
        Add(blocks, Local(frame, x0 + run, x0 + run + CanalLanding - 0.1f, MathF.Min(edge, ya), MathF.Max(edge, ya)), high, high + 1.05f, BlockKind.Railing);
        float rise = high - cs.QuayTop;
        AddDraped(blocks, Local(frame, x0 + 0.2f, x0 + run, MathF.Min(edge, ya), MathF.Max(edge, ya)), p => cs.QuayTop + rise * Math.Clamp((frame.ToLocal(p).X - x0) / run, 0f, 1f), 1f, BlockKind.Railing, 1.05f);
    }

    /// <summary>An outfall pipe in one wall now and then, high over the quay, where the canal's own wall runs (clear of
    /// bridges and flights of steps).</summary>
    private void AddOutfall(List<Block> blocks, Obb2 frame, CanalSection cs, float side, List<CanalArea> areas, StreetDecks decks, List<CanalFlight> flights, ref Rng rng)
    {
        if (!rng.Chance(0.3f)) return;
        float hx = frame.HalfExtents.X;
        float x = rng.Range(-hx + 1f, hx - 1f);
        if (hx < 1.5f) return;
        foreach (float dx in new[] { -0.6f, 0f, 0.6f })
        {
            var wallIn = frame.ToWorld(new Vector2(x + dx, side * (cs.Quay + 0.3f)));
            var wallOut = frame.ToWorld(new Vector2(x + dx, side * (cs.Wall + 0.3f)));
            if (!InCanalAreas(areas, wallIn) || InCanalAreas(areas, wallOut) || decks.Over(wallIn, 1f)) return;
            if (areas.Any(a => a.Key.Kind == 1 && a.Box.Contains(frame.ToWorld(new Vector2(x + dx, side * (cs.Quay - 0.3f)))))) return;
        }

        var at = frame.ToWorld(new Vector2(x, side * cs.Quay));
        if (Terrain.SurfaceAt(at) <= cs.QuayTop + 3.4f) return;
        if (flights.Any(f => f.Frame.Center == frame.Center && f.Side == side && x > f.X - 1.5f && x < f.X + f.Run + CanalLanding + 1f)) return; // (nor over a flight of steps)
        float face = side * cs.Quay;
        Add(blocks, Local(frame, x - 0.5f, x + 0.5f, MathF.Min(face, face - side * 0.8f), MathF.Max(face, face - side * 0.8f)),
            cs.QuayTop + 2.2f, cs.QuayTop + 3f, BlockKind.Machine, 1);
    }

    /// <summary>Now and then a boat moored along one quay of a canal (not in a pool): a hull, a cabin, sometimes a lit window.</summary>
    private static void AddMooredBoat(List<Block> blocks, Obb2 frame, CanalSection cs, float side, List<CanalArea> areas, ref Rng rng)
    {
        float hx = frame.HalfExtents.X;
        if (hx <= 5f || !rng.Chance(0.35f)) return;
        float length = MathF.Min(rng.Range(5f, 8f), hx * 2f - 2f) * 0.5f, x = rng.Range(-hx + length + 0.5f, hx - length - 0.5f);
        float y = side * (cs.Water - 1.4f), beam = 1.1f;
        var hull = Local(frame, x - length, x + length, y - beam, y + beam);
        bool afloat = hull.Corners().All(c => InCanalAreas(areas, c)) && !areas.Any(a => a.Key.Kind == 1 && a.Box.Overlaps(hull, 0f));
        bool lit = rng.Chance(0.6f);
        byte color = (byte)(rng.Range(0, 3) * 2);
        if (!afloat) return;
        Add(blocks, hull, cs.Level - 0.5f, cs.Level + 0.6f, BlockKind.Machine, color);
        Add(blocks, Local(frame, x - length * 0.5f, x + length * 0.25f, y - beam * 0.75f, y + beam * 0.75f), cs.Level + 0.6f, cs.Level + 1.8f, BlockKind.Machine, 2);
        if (!lit) return;
        float wy = y - side * beam * 0.75f;
        Add(blocks, Local(frame, x - length * 0.35f, x + length * 0.1f, MathF.Min(wy, wy - side * 0.05f), MathF.Max(wy, wy - side * 0.05f)),
            cs.Level + 1f, cs.Level + 1.5f, BlockKind.Sign, WarmLight);
    }

    /// <summary>
    /// The promenade along the top of the walls, out from the outline, cell by cell (each tile left out where it would touch
    /// a street's sidewalk or reach into canal ground), and every fifth cell a lamp.
    /// </summary>
    private void AddPromenade(List<Block> blocks, Rect2 chunk, List<(OutlinePiece Piece, int Previous, int Next)> outline, List<RoadEdge> streets)
    {
        foreach (var (piece, _, next) in outline)
        {
            // Where the outline turns toward the water, the paving's bevel piece fills the outside of the corner.
            if (next >= 0 && chunk.Contains(piece.End))
            {
                var after = outline[next].Piece;
                float turn = piece.Along.X * after.Along.Y - piece.Along.Y * after.Along.X;
                if (turn > 1e-3f && Obb2.Joint(piece.End - piece.Along, piece.End, piece.End + after.Along, PromenadeWidth) is { } corner
                    && !TouchesStreet(corner, streets) && !OnCanal(corner.Shrink(0.05f)))
                {
                    Pave(blocks, corner, StonePaving);
                }
            }

            for (int m = piece.CellOf(piece.From); m <= piece.CellOf(piece.To); m++)
            {
                float c0 = piece.CellStart(m), c1 = c0 + OutlineCell, mid = c0 + OutlineCell * 0.5f;
                if (!chunk.Contains(piece.At(mid))) continue;
                float s0 = MathF.Max(c0, piece.From), s1 = MathF.Min(c1, piece.To);
                if (s1 - s0 > 0.05f)
                {
                    var tile = piece.Band(s0, s1, -PromenadeWidth, 0f);
                    if (!TouchesStreet(tile, streets) && !OnCanal(tile.Shrink(0.05f))) Pave(blocks, tile, StonePaving);
                }

                if ((m % 5 + 5) % 5 != 2 || mid < piece.From + 1f || mid > piece.To - 1f) continue;
                var at = piece.At(mid) - piece.Inward * 0.7f;
                var foot = new Obb2(at, new Vector2(0.5f), MathF.Atan2(piece.Along.Y, piece.Along.X));
                if (TouchesStreet(foot, streets) || OnCanal(foot)) continue;
                ulong hash = Hash(BitConverter.SingleToUInt32Bits(piece.Origin.X), BitConverter.SingleToUInt32Bits(piece.Origin.Y), m);
                AddLamp(blocks, at, foot.Yaw, (hash & 1) == 0 ? WarmLight : ColdLight, 4.5f);
            }
        }
    }
}
