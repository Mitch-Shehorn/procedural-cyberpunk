using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class UndersideTests
{
    /// <summary>
    /// Kinds drawn without an underside (<see cref="BlockKinds.RestsOnGround"/>) must rest on something: the
    /// ground, or another block under them. One hanging in the air shows a hole underneath (a crane's magnet
    /// made as a wreck was the first). Surfaces laid on the ground by construction are left out.
    /// </summary>
    [Test]
    public static void NothingRestingHangsInTheAir()
    {
        var problems = new List<string>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(WorldConfig.Default, seed);
            for (int cz = -7; cz < 7; cz++)
            for (int cx = -7; cx < 7; cx++)
            {
                // Owned geometry may hang over into neighbors: look for support there too.
                var blocks = gen.PlanColumn(cx, cz).Blocks;
                var around = new List<Block>();
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++) around.AddRange(gen.PlanColumn(cx + dx, cz + dz).Blocks);

                foreach (var b in blocks)
                {
                    if (!BlockKinds.RestsOnGround(b.Kind) || b.Kind is BlockKind.Ground or BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane
                            or BlockKind.ParkingLot or BlockKind.ParkingMarking or BlockKind.Paving or BlockKind.Median or BlockKind.Stairs)
                    {
                        continue;
                    }

                    float bottom = MathF.Min(MathF.Min(b.BottomAt(0), b.BottomAt(1)), MathF.Min(b.BottomAt(2), b.BottomAt(3)));
                    var c = b.Footprint.Center;
                    if (bottom <= gen.Terrain.SurfaceAt(c) + 0.05f) continue;

                    bool held = around.Any(o => !o.Equals(b) && o.Footprint.Contains(c) && o.Bounds.Min.Y < bottom + 0.01f && o.Bounds.Max.Y >= bottom - 0.05f);
                    if (!held && problems.Count < 10) problems.Add($"seed {seed}: a {b.Kind} at {c} hangs at {bottom:F2}, {bottom - gen.Terrain.SurfaceAt(c):F2} over the ground");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
