using System.Numerics;

namespace Deniable.Generation;

/// <summary>What covers the open ground at a point: the renderer picks its color, blending between points.</summary>
public enum GroundCover : byte
{
    /// <summary>Poured concrete: corporate plazas.</summary>
    Concrete,
    /// <summary>Patchy grass: the lawns of housing estates.</summary>
    Grass,
    /// <summary>Bare packed earth.</summary>
    Dirt,
    /// <summary>Oily gravel: industrial yards.</summary>
    Gravel,
    /// <summary>Broken concrete and debris.</summary>
    Rubble,
    /// <summary>Worn paving stones: market squares.</summary>
    Pavers,
}

/// <summary>
/// The open ground of one chunk column (or one band of it) as triangles: three positions,
/// three smooth normals and three covers per triangle. Built by <see cref="GroundBuilder"/>.
/// </summary>
public sealed class GroundMesh
{
    public static readonly GroundMesh Empty = new(Array.Empty<Vector3>(), Array.Empty<Vector3>(), Array.Empty<GroundCover>());

    public GroundMesh(Vector3[] positions, Vector3[] normals, GroundCover[] covers)
    {
        Positions = positions;
        Normals = normals;
        Covers = covers;
    }

    /// <summary>Three per triangle, wound counterclockwise seen from above.</summary>
    public Vector3[] Positions { get; }

    /// <summary>One per position: the natural surface's normal there, so hills shade smoothly across triangles and chunks.</summary>
    public Vector3[] Normals { get; }

    /// <summary>One per position.</summary>
    public GroundCover[] Covers { get; }

    public int TriangleCount => Positions.Length / 3;
}

/// <summary>
/// Builds a chunk's ground: a grid of points <see cref="WorldConfig.GroundGridSpacing"/> apart on the
/// ground surface, two triangles per grid cell, always split along the same diagonal.
///
/// - Holes (parking cut into a hillside, stairwell pits) are cut out exactly: each triangle is
///   clipped against them, and the pieces left keep the triangle's own plane, so they meet the
///   untouched triangles around them without cracks. What stands in a hole walls its edges.
/// - Cells wholly inside a cover (a building's footprint) are left out: the building, which
///   reaches below the ground under it, hides them anyway.
///
/// Every point comes from world coordinates alone (grid index × spacing), and normals from the
/// surface around each point, so neighboring chunks share their edges exactly.
/// </summary>
public static class GroundBuilder
{
    // Written without value tuples of vectors, closures or tuple swaps on purpose: the optimizing
    // JIT (.NET 8) corrupted one component of a Vector3 swapped inside a tuple here, at random.

    public static GroundMesh Build(Rect2 chunk, float spacing, Func<float, float, float> height, Func<float, float, GroundCover> coverAt,
        IReadOnlyList<Obb2> holes, IReadOnlyList<Obb2> covers)
    {
        int n = (int)MathF.Round((chunk.MaxX - chunk.MinX) / spacing);
        int gx0 = (int)MathF.Round(chunk.MinX / spacing), gz0 = (int)MathF.Round(chunk.MinZ / spacing);

        // Heights with one extra point all round, for normals at the chunk's edges.
        int m = n + 3;
        var h = new float[m * m];
        for (int dz = -1; dz <= n + 1; dz++)
        for (int dx = -1; dx <= n + 1; dx++)
        {
            h[(dz + 1) * m + dx + 1] = height((gx0 + dx) * spacing, (gz0 + dz) * spacing);
        }

        // The grid's points and their normals (from the surface around each point).
        int row = n + 1;
        var points = new Vector3[row * row];
        var pointNormals = new Vector3[row * row];
        var pointCovers = new GroundCover[row * row];
        for (int dz = 0; dz <= n; dz++)
        for (int dx = 0; dx <= n; dx++)
        {
            int k = (dz + 1) * m + dx + 1;
            float slopeX = (h[k + 1] - h[k - 1]) / (2f * spacing);
            float slopeZ = (h[k + m] - h[k - m]) / (2f * spacing);
            points[dz * row + dx] = new Vector3((gx0 + dx) * spacing, h[k], (gz0 + dz) * spacing);
            pointNormals[dz * row + dx] = Vector3.Normalize(new Vector3(-slopeX, 1f, -slopeZ));
            pointCovers[dz * row + dx] = coverAt((gx0 + dx) * spacing, (gz0 + dz) * spacing);
        }

        var output = new Output(n * n * 6);
        var near = new List<Obb2>();
        var holeBounds = holes.Select(h => h.Bounds()).ToArray();
        var coverBounds = covers.Select(c => c.Bounds()).ToArray();
        var flat = new bool[n * n];
        for (int dz = 0; dz < n; dz++)
        for (int dx = 0; dx < n; dx++)
        {
            var cell = new Rect2((gx0 + dx) * spacing, (gz0 + dz) * spacing, (gx0 + dx + 1) * spacing, (gz0 + dz + 1) * spacing);
            if (WhollyInside(cell, covers, coverBounds) || WhollyInside(cell, holes, holeBounds)) continue;

            near.Clear();
            var cellBox = new Obb2(cell.Center, new Vector2(spacing * 0.5f), 0f);
            for (int k = 0; k < holes.Count; k++)
            {
                if (holeBounds[k].Overlaps(cell) && holes[k].Overlaps(cellBox, tolerance: 0f)) near.Add(holes[k]);
            }

            int i0 = dz * row + dx, i1 = i0 + 1, i2 = i0 + row + 1, i3 = i0 + row;
            if (near.Count == 0 && points[i0].Y == points[i1].Y && points[i0].Y == points[i2].Y && points[i0].Y == points[i3].Y
                && pointCovers[i0] == pointCovers[i1] && pointCovers[i0] == pointCovers[i2] && pointCovers[i0] == pointCovers[i3])
            {
                flat[dz * n + dx] = true; // merged below
                continue;
            }

            if (near.Count == 0)
            {
                // Nothing dug in here: the cell's two triangles, straight from the grid.
                output.AddGrid(points, pointNormals, pointCovers, i0, i1, i2);
                output.AddGrid(points, pointNormals, pointCovers, i0, i2, i3);
                continue;
            }

            var g0 = new GroundPoint(points[i0], pointNormals[i0], pointCovers[i0]);
            var g1 = new GroundPoint(points[i1], pointNormals[i1], pointCovers[i1]);
            var g2 = new GroundPoint(points[i2], pointNormals[i2], pointCovers[i2]);
            var g3 = new GroundPoint(points[i3], pointNormals[i3], pointCovers[i3]);
            AddTriangle(output, near, g0, g1, g2);
            AddTriangle(output, near, g0, g2, g3);
        }

        // Dead-flat cells (the lowlands, flat hilltops) at one height are merged into rectangles:
        // grow each along X, then along Z. Every point along a rectangle's edge is at that same
        // height, so the cells around it still meet it exactly.
        for (int dz = 0; dz < n; dz++)
        for (int dx = 0; dx < n; dx++)
        {
            if (!flat[dz * n + dx]) continue;

            float y = points[dz * row + dx].Y;
            var cover = pointCovers[dz * row + dx];
            int width = 1;
            while (dx + width < n && FlatAt(dx + width, dz)) width++;

            int depth = 1;
            while (dz + depth < n && RowFlat(dz + depth)) depth++;

            for (int z = dz; z < dz + depth; z++)
            for (int x = dx; x < dx + width; x++)
            {
                flat[z * n + x] = false;
            }

            int c0 = dz * row + dx, c1 = c0 + width, c2 = (dz + depth) * row + dx + width, c3 = (dz + depth) * row + dx;
            var r0 = new GroundPoint(points[c0], pointNormals[c0], cover);
            var r1 = new GroundPoint(points[c1], pointNormals[c1], cover);
            var r2 = new GroundPoint(points[c2], pointNormals[c2], cover);
            var r3 = new GroundPoint(points[c3], pointNormals[c3], cover);
            Emit(output, r0, r1, r2);
            Emit(output, r0, r2, r3);

            bool FlatAt(int x, int z) => flat[z * n + x] && points[z * row + x].Y == y && pointCovers[z * row + x] == cover;

            bool RowFlat(int z)
            {
                for (int x = dx; x < dx + width; x++)
                {
                    if (!FlatAt(x, z)) return false;
                }

                return true;
            }
        }

        return new GroundMesh(output.Positions.ToArray(), output.Normals.ToArray(), output.Covers.ToArray());
    }

    /// <summary>A point of the ground: position, normal and cover. A plain class, not a tuple (see above).</summary>
    private sealed class GroundPoint(Vector3 position, Vector3 normal, GroundCover cover)
    {
        public Vector3 Position { get; } = position;

        public Vector3 Normal { get; } = normal;

        public GroundCover Cover { get; } = cover;
    }

    private sealed class Output(int capacity)
    {
        public List<Vector3> Positions { get; } = new(capacity);

        public List<Vector3> Normals { get; } = new(capacity);

        public List<GroundCover> Covers { get; } = new(capacity);

        /// <summary>
        /// A grid triangle by its points' indices: a cell's triangles (0, 1, 2) and (0, 2, 3), corners
        /// numbered from its -x,-z corner toward +x, both need their last two points swapped to
        /// wind the way <see cref="Emit"/> writes every triangle. Same output, no allocations.
        /// </summary>
        public void AddGrid(Vector3[] points, Vector3[] normals, GroundCover[] covers, int a, int b, int c)
        {
            Positions.Add(points[a]);
            Positions.Add(points[c]);
            Positions.Add(points[b]);
            Normals.Add(normals[a]);
            Normals.Add(normals[c]);
            Normals.Add(normals[b]);
            Covers.Add(covers[a]);
            Covers.Add(covers[c]);
            Covers.Add(covers[b]);
        }
    }

    /// <summary>One grid triangle, clipped against the holes near its cell if there are any.</summary>
    private static void AddTriangle(Output output, List<Obb2> near, GroundPoint a, GroundPoint b, GroundPoint c)
    {
        if (near.Count == 0)
        {
            Emit(output, a, b, c);
            return;
        }

        // Clip against every hole near the cell; what is left is a few convex pieces of this triangle.
        Vector2 fa = Flat(a.Position), fb = Flat(b.Position), fc = Flat(c.Position);
        var pieces = new List<List<Vector2>> { new() { fa, fb, fc } };
        foreach (var hole in near)
        {
            var next = new List<List<Vector2>>();
            foreach (var piece in pieces) Subtract(piece, hole, next);
            pieces = next;
            if (pieces.Count == 0) return;
        }

        // Each point takes the height and normal of the original triangle at that spot, and the
        // cover of the corner it is nearest to.
        foreach (var piece in pieces)
        {
            var lifted = new GroundPoint[piece.Count];
            for (int k = 0; k < piece.Count; k++)
            {
                Barycentric(piece[k], fa, fb, fc, out float wa, out float wb, out float wc);
                float y = wa * a.Position.Y + wb * b.Position.Y + wc * c.Position.Y;
                var normal = Vector3.Normalize(wa * a.Normal + wb * b.Normal + wc * c.Normal);
                var cover = wa >= wb && wa >= wc ? a.Cover : wb >= wc ? b.Cover : c.Cover;
                lifted[k] = new GroundPoint(new Vector3(piece[k].X, y, piece[k].Y), normal, cover);
            }

            for (int k = 1; k + 1 < piece.Count; k++) Emit(output, lifted[0], lifted[k], lifted[k + 1]);
        }
    }

    /// <summary>Adds a triangle wound counterclockwise seen from above (+Y), skipping slivers with no area.</summary>
    private static void Emit(Output output, GroundPoint a, GroundPoint b, GroundPoint c)
    {
        var pa = a.Position;
        var pb = b.Position;
        var pc = c.Position;
        float turn = (pb.X - pa.X) * (pc.Z - pa.Z) - (pc.X - pa.X) * (pb.Z - pa.Z);
        if (MathF.Abs(turn) < 1e-6f) return;

        Add(a);
        if (turn > 0f)
        {
            Add(c);
            Add(b);
        }
        else
        {
            Add(b);
            Add(c);
        }

        void Add(GroundPoint p)
        {
            output.Positions.Add(p.Position);
            output.Normals.Add(p.Normal);
            output.Covers.Add(p.Cover);
        }
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    private static bool WhollyInside(Rect2 cell, IReadOnlyList<Obb2> shapes, Rect2[] bounds)
    {
        for (int k = 0; k < shapes.Count; k++)
        {
            var b = bounds[k];
            if (cell.MinX < b.MinX || cell.MaxX > b.MaxX || cell.MinZ < b.MinZ || cell.MaxZ > b.MaxZ) continue;

            var shape = shapes[k];
            if (shape.Contains(new Vector2(cell.MinX, cell.MinZ)) && shape.Contains(new Vector2(cell.MaxX, cell.MinZ))
                && shape.Contains(new Vector2(cell.MaxX, cell.MaxZ)) && shape.Contains(new Vector2(cell.MinX, cell.MaxZ)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Adds to <paramref name="output"/> the parts of a convex polygon outside a convex box: for each
    /// of the box's sides in turn, the part beyond that side but within the sides before it.
    /// The parts do not overlap and are convex.
    /// </summary>
    private static void Subtract(List<Vector2> polygon, Obb2 box, List<List<Vector2>> output)
    {
        var corners = box.Corners();
        var remaining = polygon;
        for (int k = 0; k < 4 && remaining.Count >= 3; k++)
        {
            var a = corners[k];
            var b = corners[(k + 1) % 4];
            var outward = GeometryMath.Perpendicular(b - a);
            if (Vector2.Dot(outward, (a + b) * 0.5f - box.Center) < 0f) outward = -outward;

            var outside = Clip(remaining, a, outward, keepOutside: true);
            if (outside.Count >= 3 && Area(outside) > 1e-5f) output.Add(outside);
            remaining = Clip(remaining, a, outward, keepOutside: false);
        }
    }

    /// <summary>The part of a convex polygon on one side of the line through <paramref name="point"/> facing <paramref name="normal"/>.</summary>
    private static List<Vector2> Clip(List<Vector2> polygon, Vector2 point, Vector2 normal, bool keepOutside)
    {
        var result = new List<Vector2>(polygon.Count + 1);
        float sign = keepOutside ? 1f : -1f;
        for (int k = 0; k < polygon.Count; k++)
        {
            var p = polygon[k];
            var q = polygon[(k + 1) % polygon.Count];
            float dp = sign * Vector2.Dot(p - point, normal);
            float dq = sign * Vector2.Dot(q - point, normal);
            if (dp >= 0f) result.Add(p);
            if ((dp >= 0f) != (dq >= 0f) && dp != dq) result.Add(p + (q - p) * (dp / (dp - dq)));
        }

        return result;
    }

    /// <summary>
    /// The polygon's area, measured from its first point: products of world coordinates (thousands of meters) would
    /// lose a small piece's whole area to rounding and drop it, leaving a hole in the ground far from the origin.
    /// </summary>
    private static float Area(List<Vector2> polygon)
    {
        float twice = 0f;
        var o = polygon[0];
        for (int k = 1; k + 1 < polygon.Count; k++)
        {
            var p = polygon[k] - o;
            var q = polygon[k + 1] - o;
            twice += p.X * q.Y - q.X * p.Y;
        }

        return MathF.Abs(twice) * 0.5f;
    }

    private static void Barycentric(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out float wa, out float wb, out float wc)
    {
        float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        wb = ((p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y)) / det;
        wc = ((b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y)) / det;
        wa = 1f - wb - wc;
    }
}
