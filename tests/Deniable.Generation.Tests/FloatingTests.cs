using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class FloatingTests
{
    /// <summary>
    /// Every block touches the ground or another block (within 10 cm): nothing hangs in the air on its own.
    /// A passage light left under a shanty with no ceiling over it was the first case found.
    /// </summary>
    [Test]
    public static void NothingFloats()
    {
        var problems = new List<string>();
        var floating = new Dictionary<BlockKind, int>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(WorldConfig.Default, seed);
            for (int cz = -6; cz < 6; cz++)
            for (int cx = -6; cx < 6; cx++)
            {
                var around = new List<Block>();
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++) around.AddRange(gen.PlanColumn(cx + dx, cz + dz).Blocks);

                foreach (var b in gen.PlanColumn(cx, cz).Blocks)
                {
                    if (b.Kind is BlockKind.Ground) continue;
                    if (b.Bounds.Min.Y <= gen.Terrain.RangeUnder(b.Footprint).High + 0.1f) continue;
                    var reach = b.Footprint.Shrink(-0.1f);
                    bool touches = around.Any(o => !o.Equals(b) && o.Bounds.Min.Y <= b.Bounds.Max.Y + 0.1f && o.Bounds.Max.Y >= b.Bounds.Min.Y - 0.1f
                        && reach.Overlaps(o.Footprint, 0f));
                    if (!touches)
                    {
                        floating[b.Kind] = floating.GetValueOrDefault(b.Kind) + 1;
                        if (problems.Count < 8) problems.Add($"seed {seed}: a {b.Kind} at {b.Footprint.Center} floats at {b.Bounds.Min.Y:F2}");
                    }
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(", ", floating.Select(kv => $"{kv.Value} {kv.Key}")) + "\n" + string.Join("\n", problems));
    }
}
