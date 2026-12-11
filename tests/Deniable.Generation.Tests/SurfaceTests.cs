using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class SurfaceTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    /// <summary>
    /// Two drawn faces of different materials in one plane, facing the same way and overlapping, flicker
    /// (z-fighting): which one wins changes with the view. Paving is layered on purpose and checked by
    /// <see cref="PavingTests"/>; everything else must keep its faces apart (a garage pillar flush with the
    /// parapet beside it was the first case found). Undersides are left out: they rest on something.
    /// </summary>
    [Test]
    public static void NoTwoMaterialsShareAFace()
    {
        var problems = new List<string>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            for (int cz = -6; cz < 6; cz++)
            for (int cx = -6; cx < 6; cx++)
            {
                var blocks = gen.PlanColumn(cx, cz).Blocks
                    .Where(b => b.Kind is not (BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Ground or BlockKind.EntranceStairs))
                    .ToList();
                for (int i = 0; i < blocks.Count; i++)
                for (int j = i + 1; j < blocks.Count; j++)
                {
                    var a = blocks[i];
                    var b = blocks[j];
                    if (a.Kind == b.Kind && a.Style == b.Style) continue; // one material: nothing to see
                    if (!Near(a, b)) continue;
                    if (SharedFace(a, b) is { } where && problems.Count < 10) problems.Add($"seed {seed}: {a.Kind} / {b.Kind} {where}");
                }
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Whether two blocks' world bounds touch (a block's <see cref="Block.Bounds"/> is unturned: its footprint's are not).</summary>
    internal static bool Near(Block a, Block b) =>
        a.Bounds.Min.Y <= b.Bounds.Max.Y + 0.01f && b.Bounds.Min.Y <= a.Bounds.Max.Y + 0.01f &&
        a.Footprint.Bounds().Expand(0.01f).Overlaps(b.Footprint.Bounds());

    /// <summary>Where a and b share a face, or null. Distances are measured between the faces, not from the
    /// world origin, so float error far from it cannot hide or invent a pair.</summary>
    internal static string? SharedFace(Block a, Block b)
    {
        // Flat tops at one height over overlapping footprints.
        if (FlatTop(a) && FlatTop(b) && MathF.Abs(a.TopAt(0) - b.TopAt(0)) < 0.002f &&
            a.Footprint.Shrink(0.01f).Overlaps(b.Footprint.Shrink(0.01f), 0f))
            return $"tops at y {a.TopAt(0):F2}, {a.Footprint.Center}";

        // Paving's sides are the joints between its draped tiles, inside the slab, or an 8 cm lip at its edge:
        // whatever stands in it may cross them. Its top is checked above.
        if (a.Kind == BlockKind.Paving || b.Kind == BlockKind.Paving) return null;

        var ca = a.Footprint.Corners();
        var cb = b.Footprint.Corners();
        for (int i = 0; i < 4; i++)
        {
            var p = ca[i];
            var e = ca[(i + 1) % 4];
            float length = Vector2.Distance(p, e);
            var u = (e - p) / length;
            var n = new Vector2(u.Y, -u.X);
            if (Vector2.Dot(n, (p + e) * 0.5f - a.Footprint.Center) < 0f) n = -n;
            float a0 = MathF.Min(a.BottomAt(i), a.BottomAt((i + 1) % 4)), a1 = MathF.Max(a.TopAt(i), a.TopAt((i + 1) % 4));
            for (int k = 0; k < 4; k++)
            {
                var q = cb[k];
                var f = cb[(k + 1) % 4];
                var v = Vector2.Normalize(f - q);
                var m = new Vector2(v.Y, -v.X);
                if (Vector2.Dot(m, (q + f) * 0.5f - b.Footprint.Center) < 0f) m = -m;
                if (Vector2.Dot(n, m) < 0.9999f) continue; // not facing the same way
                if (MathF.Abs(Vector2.Dot(n, q - p)) > 0.002f || MathF.Abs(Vector2.Dot(n, f - p)) > 0.002f) continue;
                float s0 = Vector2.Dot(u, q - p), s1 = Vector2.Dot(u, f - p);
                float along = MathF.Min(length, MathF.Max(s0, s1)) - MathF.Max(0f, MathF.Min(s0, s1));
                float b0 = MathF.Min(b.BottomAt(k), b.BottomAt((k + 1) % 4)), b1 = MathF.Max(b.TopAt(k), b.TopAt((k + 1) % 4));
                float up = MathF.Min(a1, b1) - MathF.Max(a0, b0);
                if (along > 0.02f && up > 0.02f) return $"sides at {(p + e) * 0.5f}, y {MathF.Max(a0, b0):F2}..{MathF.Min(a1, b1):F2}";
            }
        }
        return null;
    }

    private static bool FlatTop(Block b) => b.TopAt(0) == b.TopAt(1) && b.TopAt(1) == b.TopAt(2) && b.TopAt(2) == b.TopAt(3);
}
