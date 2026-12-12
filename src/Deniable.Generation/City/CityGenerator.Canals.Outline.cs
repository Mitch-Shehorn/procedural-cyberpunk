using System.Numerics;

namespace Deniable.Generation;

/// <summary>
/// The canals' outline: the edge of the ground the canals take together, strips and pools as one shape, found exactly
/// (each shape's edges with the parts inside any other shape taken out). Everything along the edge follows it, the same
/// way at every junction, bend and end: the wall (its outer face on the outline, its top following the ground, under a
/// bridge kept under the slab), the quay at its foot at the water's level, the parapet along its top (mitered where the
/// outline turns), and where the outline turns into the water, bevel pieces filling the corner (like a road's bevel).
/// </summary>
public sealed partial class CityGenerator
{
    /// <summary>The outline is built in cells this long along each shape's edge, counted from the shape's center (so both
    /// sides of a canal are cut alike, and its water half a cell off them), and a cell is built by the column holding its
    /// middle: every column cuts it alike.</summary>
    private const float OutlineCell = 4f;

    /// <summary>The quay's width out from the wall's inner face to the water.</summary>
    private const float QuayBand = RoadNetwork.CanalQuay;

    /// <summary>
    /// One stretch of the outline: the part of a shape's edge from <see cref="From"/> to <see cref="To"/> (meters along it
    /// from <see cref="Origin"/>, the edge's start), the canal ground on its <see cref="Inward"/> side, at the water level
    /// of its shape. The outline runs round with the ground on its left, so each stretch's end meets the next one's start.
    /// Its cells start at <see cref="Grid"/> (the shape's center, along the edge) and every <see cref="OutlineCell"/> from it.
    /// </summary>
    private readonly record struct OutlinePiece(Vector2 Origin, Vector2 Along, Vector2 Inward, float From, float To, float Level, float Grid)
    {
        /// <summary>The cell holding <paramref name="s"/>, offset by <paramref name="shift"/> cells.</summary>
        public int CellOf(float s, float shift = 0f) => (int)MathF.Floor((s - Grid) / OutlineCell - shift);

        /// <summary>Where cell <paramref name="m"/> starts, offset by <paramref name="shift"/> cells.</summary>
        public float CellStart(int m, float shift = 0f) => Grid + (m + shift) * OutlineCell;

        public Vector2 At(float s) => Origin + Along * s;

        public Vector2 Start => At(From);

        public Vector2 End => At(To);

        /// <summary>A band along the stretch from <paramref name="s0"/> to <paramref name="s1"/>, from <paramref name="d0"/>
        /// to <paramref name="d1"/> in from the outline (negative: out from it).</summary>
        public Obb2 Band(float s0, float s1, float d0, float d1) =>
            Obb2.AlongSegment(At(s0) + Inward * ((d0 + d1) * 0.5f), At(s1) + Inward * ((d0 + d1) * 0.5f), (d1 - d0) * 0.5f, 0f);
    }

    /// <summary>
    /// The outline of the shapes in <paramref name="areas"/>, with each stretch's neighbors. A point on two shapes'
    /// edges at once counts as inside the one listed first, so a shared edge is kept once.
    /// </summary>
    private static List<(OutlinePiece Piece, int Previous, int Next)> CanalOutline(List<CanalArea> areas)
    {
        var pieces = new List<OutlinePiece>();
        var bounds = areas.Select(a => a.Box.Bounds()).ToList();
        for (int i = 0; i < areas.Count; i++)
        {
            var c = CounterClockwise(areas[i].Box.Corners());
            for (int k = 0; k < 4; k++)
            {
                Vector2 a = c[k], b = c[(k + 1) % 4];
                float length = Vector2.Distance(a, b);
                if (length < 1e-3f) continue;
                var along = (b - a) / length;
                var inward = new Vector2(-along.Y, along.X);
                float grid = Vector2.Dot(areas[i].Box.Center - a, along);
                var edge = Rect2.Around(a, b, 0.01f);
                var inside = new List<(float, float)>();
                for (int j = 0; j < areas.Count; j++)
                {
                    if (j == i || !bounds[j].Overlaps(edge)) continue;
                    if (ClipInside(a, b, areas[j].Box, closed: j < i) is { } span) inside.Add((span.From * length, span.To * length));
                }

                float s = 0f;
                foreach (var (from, to) in inside.OrderBy(x => x.Item1).Append((length, length)))
                {
                    if (from - s > 0.02f) pieces.Add(new OutlinePiece(a, along, inward, s, MathF.Min(from, length), areas[i].Level, grid));
                    s = MathF.Max(s, to);
                }
            }
        }

        // Neighbors: the stretch starting where this one ends, and the one ending where it starts.
        var outline = new List<(OutlinePiece, int, int)>(pieces.Count);
        for (int i = 0; i < pieces.Count; i++)
        {
            int previous = -1, next = -1;
            float bestPrevious = 0.03f, bestNext = 0.03f;
            for (int j = 0; j < pieces.Count; j++)
            {
                if (j == i) continue;
                float toNext = Vector2.Distance(pieces[i].End, pieces[j].Start), fromPrevious = Vector2.Distance(pieces[i].Start, pieces[j].End);
                if (toNext < bestNext) (bestNext, next) = (toNext, j);
                if (fromPrevious < bestPrevious) (bestPrevious, previous) = (fromPrevious, j);
            }

            outline.Add((pieces[i], previous, next));
        }

        return outline;
    }

    /// <summary>A box's corners going round counterclockwise (the box on each edge's left).</summary>
    private static Vector2[] CounterClockwise(Vector2[] c)
    {
        var e0 = c[1] - c[0];
        var e1 = c[2] - c[1];
        return e0.X * e1.Y - e0.Y * e1.X >= 0f ? c : new[] { c[3], c[2], c[1], c[0] };
    }

    /// <summary>
    /// The part of segment a-b inside a box, as fractions along it, or null. With <paramref name="closed"/> a point on the
    /// box's edge (within 2 mm) counts as inside, else only points 2 mm inside do. Measured from a, never from products
    /// of world coordinates.
    /// </summary>
    private static (float From, float To)? ClipInside(Vector2 a, Vector2 b, Obb2 box, bool closed)
    {
        var c = CounterClockwise(box.Corners());
        float eps = closed ? 0.002f : -0.002f;
        float lo = 0f, hi = 1f;
        var d = b - a;
        for (int k = 0; k < 4; k++)
        {
            Vector2 p = c[k] - a, q = c[(k + 1) % 4] - a;
            var edge = q - p;
            float length = edge.Length();
            if (length < 1e-6f) continue;
            var outward = new Vector2(edge.Y, -edge.X) / length; // right of a counterclockwise edge: outside
            float f0 = -Vector2.Dot(p, outward), f1 = Vector2.Dot(d, outward) + f0; // signed distance outside, at a and at b
            float df = f1 - f0;
            if (MathF.Abs(df) < 1e-7f)
            {
                if (f0 > eps) return null;
                continue;
            }

            float t = (eps - f0) / df;
            if (df > 0f) hi = MathF.Min(hi, t);
            else lo = MathF.Max(lo, t);
            if (lo >= hi) return null;
        }

        return (lo, hi);
    }

    /// <summary>
    /// Where along stretch <paramref name="piece"/> its parapet line (<paramref name="inset"/> in from the outline) meets
    /// its neighbor's: past its end where the outline turns away from the water, short of it where it turns into it.
    /// </summary>
    private static float Miter(OutlinePiece piece, OutlinePiece other, float inset, bool atEnd)
    {
        float cross = piece.Along.X * other.Along.Y - piece.Along.Y * other.Along.X;
        float fallback = atEnd ? piece.To : piece.From;
        if (MathF.Abs(cross) < 0.02f) return fallback + (atEnd ? 0.03f : -0.03f); // (straight on: overlapping the next a little, off the plane of the walls' ends)
        // (Both lines measured from the shared corner, never from the world origin.)
        var corner = atEnd ? piece.End : piece.Start;
        var p0 = piece.At(fallback) + piece.Inward * inset - corner;
        var q0 = other.At(atEnd ? other.From : other.To) + other.Inward * inset - corner;
        float u = ((q0.X - p0.X) * other.Along.Y - (q0.Y - p0.Y) * other.Along.X) / cross;
        return fallback + Math.Clamp(u, -3f, 3f);
    }

    /// <summary>
    /// The walls, quays and parapets along the outline, cell by cell for the cells this column owns, and the bevel pieces
    /// at the corners it owns where the outline turns into the water. Under a bridge's deck the wall stays under the slab
    /// and has no parapet; nor is there one beside the landing of a flight of steps.
    /// </summary>
    private void AddCanalEdges(List<Block> blocks, Rect2 chunk, List<(OutlinePiece Piece, int Previous, int Next)> outline, StreetDecks decks, List<CanalFlight> flights)
    {
        float wall = RoadNetwork.CanalWall;
        const float RailInset = 0.25f;
        bool Landing(Vector2 p) => flights.Any(f => f.Landing.Contains(p));
        foreach (var (piece, previous, next) in outline)
        {
            float floor = piece.Level - RoadNetwork.CanalDepth - CanalBedThickness, quayTop = piece.Level + RoadNetwork.CanalQuayRise;
            float r0 = previous >= 0 ? Miter(piece, outline[previous].Piece, RailInset, atEnd: false) : piece.From;
            float r1 = next >= 0 ? Miter(piece, outline[next].Piece, RailInset, atEnd: true) : piece.To;
            for (int m = piece.CellOf(piece.From); m <= piece.CellOf(piece.To); m++)
            {
                float c0 = piece.CellStart(m), c1 = c0 + OutlineCell;
                if (!chunk.Contains(piece.At(c0 + OutlineCell * 0.5f))) continue;

                // The wall and quay, in runs under a bridge or not.
                float w0 = MathF.Max(c0, piece.From), w1 = MathF.Min(c1, piece.To);
                if (w1 - w0 <= 0.01f) continue;
                Add(blocks, piece.Band(w0, w1, wall, wall + QuayBand), floor, quayTop, BlockKind.RetainingWall);
                foreach (var (s0, s1, bridged) in RunsBy(w0, w1, s => decks.Over(piece.At(s) + piece.Inward * (wall * 0.5f), 0.3f)))
                {
                    var band = piece.Band(s0, s1, 0f, wall);
                    AddDraped(blocks, band, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, Terrain.RangeUnder(band).High + 0.05f - floor);
                }
            }

            // The parapet, mitered at the stretch's ends, in cells half a cell off the wall's (so their ends never share a plane).
            for (int m = piece.CellOf(MathF.Min(piece.From, r0), 0.5f); m <= piece.CellOf(MathF.Max(piece.To, r1), 0.5f); m++)
            {
                float c0 = piece.CellStart(m, 0.5f), c1 = c0 + OutlineCell;
                if (!chunk.Contains(piece.At(c0 + OutlineCell * 0.5f))) continue;
                float p0 = MathF.Max(c0, r0), p1 = MathF.Min(c1, r1);
                if (p1 - p0 < 0.05f) continue;
                foreach (var (s0, s1, open) in RunsBy(p0, p1, s =>
                         {
                             var at = piece.At(s) + piece.Inward * RailInset;
                             return decks.Over(at, 0.3f) || Landing(at);
                         }))
                {
                    if (!open && s1 - s0 > 0.05f) AddDraped(blocks, piece.Band(s0, s1, RailInset - 0.05f, RailInset + 0.05f), Terrain.SurfaceAt, 1.1f, BlockKind.Railing, 1.05f);
                }
            }

            // Where the outline turns into the water, the corner's bevel pieces: the wall's and the quay's.
            if (next < 0) continue;
            var nextPiece = outline[next].Piece;
            float turn = piece.Along.X * nextPiece.Along.Y - piece.Along.Y * nextPiece.Along.X;
            if (turn > -1e-3f || !chunk.Contains(piece.End)) continue;
            var corner = piece.End;
            float lowFloor = MathF.Min(piece.Level, nextPiece.Level) - RoadNetwork.CanalDepth - CanalBedThickness;
            if (Obb2.Joint(corner - piece.Along, corner, corner + nextPiece.Along, wall + QuayBand) is { } quayJoint)
            {
                Add(blocks, quayJoint, lowFloor, MathF.Min(piece.Level, nextPiece.Level) + RoadNetwork.CanalQuayRise, BlockKind.RetainingWall);
            }

            if (Obb2.Joint(corner - piece.Along, corner, corner + nextPiece.Along, wall) is { } wallJoint)
            {
                bool bridged = decks.Over(wallJoint.Center, 0.3f);
                AddDraped(blocks, wallJoint, Terrain.SurfaceAt, bridged ? -BridgeSlab - 0.1f : 0.05f, BlockKind.RetainingWall, Terrain.RangeUnder(wallJoint).High + 0.05f - lowFloor);
            }
        }
    }

    /// <summary>A stretch from <paramref name="from"/> to <paramref name="to"/> cut into runs where <paramref name="test"/>
    /// holds or not, sampled every 10 cm (each run reaching halfway to the next sample).</summary>
    private static IEnumerable<(float From, float To, bool Holds)> RunsBy(float from, float to, Func<float, bool> test)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling((to - from) / 0.1f));
        float start = from;
        bool state = test(from + (to - from) * 0.5f / steps);
        for (int k = 1; k < steps; k++)
        {
            float s = from + (to - from) * (k + 0.5f) / steps;
            bool now = test(s);
            if (now == state) continue;
            float cut = from + (to - from) * k / steps;
            yield return (start, cut, state);
            start = cut;
            state = now;
        }

        yield return (start, to, state);
    }
}
