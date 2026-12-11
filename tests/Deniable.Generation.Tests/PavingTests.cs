using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class PavingTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    [Test]
    public static void GroundHasNoCreases()
    {
        // A crease (where hills used to be cut off at the lowlands) bends paving draped across it.
        // A smooth surface has a small second difference everywhere.
        var heightfield = new Heightfield(Config, 1337);
        float worst = 0f;
        for (int z = -2000; z <= 2000; z += 7)
        for (int x = -2000; x <= 2000; x += 7)
        {
            float bend = heightfield.Height(x + 1f, z) - 2f * heightfield.Height(x, z) + heightfield.Height(x - 1f, z);
            worst = MathF.Max(worst, MathF.Abs(bend));
        }

        Assert.True(worst < 0.02f, $"the ground bends by {worst} m over 2 m somewhere: a crease");
    }

    [Test]
    public static void OverlappingPavingStaysInItsLayers()
    {
        // Columns at the foot of a hill, where paving used to poke through paving. Roads must stay
        // on top of sidewalks, sidewalks on top of the ground, and roads overlapping roads must agree.
        var gen = new CityGenerator(Config, 1337);
        var tiles = new List<(Block Block, Vector2[] Corners, int Layer)>();
        var meshes = new List<GroundMesh>();
        for (int cz = 1; cz <= 3; cz++)
        for (int cx = 1; cx <= 3; cx++)
        {
            meshes.Add(gen.PlanColumn(cx, cz).Ground);
            foreach (var b in gen.PlanColumn(cx, cz).Blocks.Where(b => b.IsDraped))
            {
                var corners = b.Footprint.Corners();
                int layer = b.Kind switch
                {
                    BlockKind.Road => 3,
                    BlockKind.Lane => 2,
                    BlockKind.Sidewalk => 1,
                    _ => -1,
                };
                if (layer >= 0) tiles.Add((b, corners, layer));
            }
        }

        var ground = new GroundProbe(meshes.ToArray());

        var area = Config.ChunkRect(2, 2).Expand(-1f);
        Span<float> highest = stackalloc float[4];
        Span<float> lowest = stackalloc float[4];
        for (float z = area.MinZ; z < area.MaxZ; z += 0.5f)
        for (float x = area.MinX; x < area.MaxX; x += 0.5f)
        {
            var p = new Vector2(x, z);
            highest.Fill(float.NaN);
            lowest.Fill(float.NaN);
            if (ground.HeightAt(p) is { } g) highest[0] = lowest[0] = g;
            foreach (var (block, corners, layer) in tiles)
            {
                if (TopAt(block, corners, p) is not { } top) continue;
                if (float.IsNaN(highest[layer]) || top > highest[layer]) highest[layer] = top;
                if (float.IsNaN(lowest[layer]) || top < lowest[layer]) lowest[layer] = top;
            }

            for (int below = 0; below < 4; below++)
            for (int above = below + 1; above < 4; above++)
            {
                if (float.IsNaN(highest[below]) || float.IsNaN(lowest[above])) continue;
                Assert.True(highest[below] < lowest[above], $"layer {below} pokes through layer {above} at ({x}, {z}) by {highest[below] - lowest[above]} m");
            }

            if (!float.IsNaN(highest[3]))
            {
                Assert.True(highest[3] - lowest[3] < 0.015f, $"overlapping roads disagree by {highest[3] - lowest[3]} m at ({x}, {z})");
            }
        }
    }

    [Test]
    public static void BendJointsFillTheOutsideOfTheBendExactly()
    {
        const float half = 6f;
        foreach (float degrees in new[] { 2f, 10f, 25f, -15f })
        {
            float turn = degrees * MathF.PI / 180f;
            var a = new Vector2(-20f, 0f);
            var p = Vector2.Zero;
            var d2 = new Vector2(MathF.Cos(turn), MathF.Sin(turn));
            var b = p + d2 * 20f;
            var joint = Obb2.Joint(a, p, b, half);
            Assert.True(joint is not null, $"no joint piece for a {degrees}° bend");

            var first = Obb2.AlongSegment(a, p, half, 0f);
            var second = Obb2.AlongSegment(p, b, half, 0f);
            for (float u = -half * 1.5f; u <= half * 1.5f; u += 0.05f)
            for (float v = -half * 1.5f; v <= half * 1.5f; v += 0.05f)
            {
                var q = new Vector2(u, v);
                float fromCenterline = MathF.Min(GeometryMath.DistanceToSegment(q, a, p), GeometryMath.DistanceToSegment(q, p, b));
                bool paved = first.Contains(q) || second.Contains(q) || joint!.Value.Contains(q);

                // Inside the strip (short of the rounded corner a bevel cuts off): paved. Outside it: never.
                float bevelCut = half * (1f - MathF.Cos(MathF.Abs(turn) * 0.5f)) + 0.01f;
                if (fromCenterline < half - bevelCut) Assert.True(paved, $"{degrees}° bend leaves a gap at {q}");
                if (fromCenterline > half + 0.01f) Assert.True(!paved, $"{degrees}° bend pokes out at {q}");
            }
        }

        Assert.True(Obb2.Joint(new Vector2(-1f, 0f), Vector2.Zero, new Vector2(1f, 0f), half) is null, "a straight run needs no joint");
    }

    private static float? TopAt(Block block, Vector2[] c, Vector2 p) =>
        TriangleTop(c[0], c[1], c[2], block.TopAt(0), block.TopAt(1), block.TopAt(2), p)
        ?? TriangleTop(c[0], c[2], c[3], block.TopAt(0), block.TopAt(2), block.TopAt(3), p);

    private static float? TriangleTop(Vector2 a, Vector2 b, Vector2 c, float ha, float hb, float hc, Vector2 p)
    {
        float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (MathF.Abs(det) < 1e-9f) return null;

        float u = ((p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y)) / det;
        float v = ((b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y)) / det;
        if (u < 1e-4f || v < 1e-4f || u + v > 1f - 1e-4f) return null;
        return ha + u * (hb - ha) + v * (hc - ha);
    }
}
