using System.Numerics;

namespace Deniable.Generation;

/// <summary>
/// The open ground of one chunk column (or one band of it) as triangles: three positions and
/// three smooth normals per triangle. Built by <see cref="GroundBuilder"/>.
/// </summary>
public sealed class GroundMesh
{
    public static readonly GroundMesh Empty = new(Array.Empty<Vector3>(), Array.Empty<Vector3>());

    public GroundMesh(Vector3[] positions, Vector3[] normals)
    {
        Positions = positions;
        Normals = normals;
    }

    /// <summary>Three per triangle, wound counterclockwise seen from above.</summary>
    public Vector3[] Positions { get; }

    /// <summary>One per position: the natural surface's normal there, so hills shade smoothly across triangles and chunks.</summary>
    public Vector3[] Normals { get; }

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

    public static GroundMesh Build(Rect2 chunk, float spacing, Func<float, float, float> height,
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
        for (int dz = 0; dz <= n; dz++)
        for (int dx = 0; dx <= n; dx++)
        {
            int k = (dz + 1) * m + dx + 1;
            float slopeX = (h[k + 1] - h[k - 1]) / (2f * spacing);
            float slopeZ = (h[k + m] - h[k - m]) / (2f * spacing);
            points[dz * row + dx] = new Vector3((gx0 + dx) * spacing, h[k], (gz0 + dz) * spacing);
            pointNormals[dz * row + dx] = Vector3.Normalize(new Vector3(-slopeX, 1f, -slopeZ));
        }

        var output = new Output(n * n * 6);
        var near = new List<Obb2>();
        var flat = new bool[n * n];
        for (int dz = 0; dz < n; dz++)
        for (int dx = 0; dx < n; dx++)
        {
            var cell = new Rect2((gx0 + dx) * spacing, (gz0 + dz) * spacing, (gx0 + dx + 1) * spacing, (gz0 + dz + 1) * spacing);
            if (WhollyInside(cell, covers) || WhollyInside(cell, holes)) continue;

            near.Clear();
            var cellBox = new Obb2(cell.Center, new Vector2(spacing * 0.5f), 0f);
            foreach (var hole in holes)
            {
                if (hole.Bounds().Overlaps(cell) && hole.Overlaps(cellBox, tolerance: 0f)) near.Add(hole);
            }

            int i0 = dz * row + dx, i1 = i0 + 1, i2 = i0 + row + 1, i3 = i0 + row;
            if (near.Count == 0 && points[i0].Y == points[i1].Y && points[i0].Y == points[i2].Y && points[i0].Y == points[i3].Y)
            {
                flat[dz * n + dx] = true; // merged below
                continue;
            }

            AddTriangle(output, near, points[i0], pointNormals[i0], points[i1], pointNormals[i1], points[i2], pointNormals[i2]);
            AddTriangle(output, near, points[i0], pointNormals[i0], points[i2], pointNormals[i2], points[i3], pointNormals[i3]);
        }

        // Dead-flat cells (the lowlands, flat hilltops) at one height are merged into rectangles:
        // grow each along X, then along Z. Every point along a rectangle's edge is at that same
        // height, so the cells around it still meet it exactly.
        for (int dz = 0; dz < n; dz++)
        for (int dx = 0; dx < n; dx++)
        {
            if (!flat[dz * n + dx]) continue;

            float y = points[dz * row + dx].Y;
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
            Emit(output, points[c0], pointNormals[c0], points[c1], pointNormals[c1], points[c2], pointNormals[c2]);
            Emit(output, points[c0], pointNormals[c0], points[c2], pointNormals[c2], points[c3], pointNormals[c3]);

            bool FlatAt(int x, int z) => flat[z * n + x] && points[z * row + x].Y == y;

            bool RowFlat(int z)
            {
                for (int x = dx; x < dx + width; x++)
                {
                    if (!FlatAt(x, z)) return false;
                }

                return true;
            }
        }

        return new GroundMesh(output.Positions.ToArray(), output.Normals.ToArray());
    }

    private sealed class Output(int capacity)
    {
        public List<Vector3> Positions { get; } = new(capacity);

        public List<Vector3> Normals { get; } = new(capacity);
    }

    /// <summary>One grid triangle, clipped against the holes near its cell if there are any.</summary>
    private static void AddTriangle(Output output, List<Obb2> near, Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc)
    {
        if (near.Count == 0)
        {
            Emit(output, a, na, b, nb, c, nc);
            return;
        }

        // Clip against every hole near the cell; what is left is a few convex pieces of this triangle.
        var pieces = new List<List<Vector2>> { new() { Flat(a), Flat(b), Flat(c) } };
        foreach (var hole in near)
        {
            var next = new List<List<Vector2>>();
            foreach (var piece in pieces) Subtract(piece, hole, next);
            pieces = next;
            if (pieces.Count == 0) return;
        }

        // Each point takes the height and normal of the original triangle at that spot.
        foreach (var piece in pieces)
        {
            var heights = new float[piece.Count];
            var normals = new Vector3[piece.Count];
            for (int k = 0; k < piece.Count; k++)
            {
                Barycentric(piece[k], Flat(a), Flat(b), Flat(c), out float wa, out float wb, out float wc);
                heights[k] = wa * a.Y + wb * b.Y + wc * c.Y;
                normals[k] = Vector3.Normalize(wa * na + wb * nb + wc * nc);
            }

            var first = new Vector3(piece[0].X, heights[0], piece[0].Y);
            for (int k = 1; k + 1 < piece.Count; k++)
            {
                Emit(output, first, normals[0],
                    new Vector3(piece[k].X, heights[k], piece[k].Y), normals[k],
                    new Vector3(piece[k + 1].X, heights[k + 1], piece[k + 1].Y), normals[k + 1]);
            }
        }
    }

    /// <summary>Adds a triangle wound counterclockwise seen from above (+Y), skipping slivers with no area.</summary>
    private static void Emit(Output output, Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc)
    {
        float turn = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
        if (MathF.Abs(turn) < 1e-6f) return;

        output.Positions.Add(a);
        output.Normals.Add(na);
        if (turn > 0f)
        {
            output.Positions.Add(c);
            output.Normals.Add(nc);
            output.Positions.Add(b);
            output.Normals.Add(nb);
        }
        else
        {
            output.Positions.Add(b);
            output.Normals.Add(nb);
            output.Positions.Add(c);
            output.Normals.Add(nc);
        }
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    private static bool WhollyInside(Rect2 cell, IReadOnlyList<Obb2> shapes)
    {
        foreach (var shape in shapes)
        {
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

    private static float Area(List<Vector2> polygon)
    {
        float twice = 0f;
        for (int k = 0; k < polygon.Count; k++)
        {
            var p = polygon[k];
            var q = polygon[(k + 1) % polygon.Count];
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
