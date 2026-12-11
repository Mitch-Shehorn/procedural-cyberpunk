using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class MegastructureTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    private static List<Megastructure> Hives(CityGenerator gen, int radius)
    {
        var seen = new HashSet<ulong>();
        var hives = new List<Megastructure>();
        for (int cz = -radius; cz < radius; cz++)
        for (int cx = -radius; cx < radius; cx++)
        {
            foreach (var m in gen.PlanColumn(cx, cz).Megastructures)
            {
                if (m.Kind == MegastructureKind.HiveBlock && seen.Add(m.Id)) hives.Add(m);
            }
        }

        return hives;
    }

    private static List<Block> BlocksAround(CityGenerator gen, Vector2 at)
    {
        var c = ChunkCoord.FromWorld(at.X, 0f, at.Y, Config);
        var blocks = new List<Block>();
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++) blocks.AddRange(gen.PlanColumn(c.X + dx, c.Z + dz).Blocks);
        return blocks;
    }

    [Test]
    public static void HiveBlocksAreSemiCommonInResidential()
    {
        // A few per square kilometer or so, standing mostly over Residential ground.
        foreach (ulong seed in new ulong[] { 1337, 2026, 7 })
        {
            var gen = new CityGenerator(Config, seed);
            var hives = Hives(gen, 10);
            Assert.True(hives.Count is >= 2 and <= 16, $"seed {seed}: {hives.Count} hive blocks in 1.6 km²");
            foreach (var m in hives)
            {
                int home = m.Spine.Count(p => gen.Districts.GetDistrict(p.X, p.Y) == DistrictType.Residential);
                Assert.True(home >= 0.7f * m.Spine.Length, $"seed {seed}: the hive at {m.Spine[0]} stands mostly outside Residential");
                Assert.True(m.Floors >= 8, $"seed {seed}: the hive at {m.Spine[0]} has only {m.Floors} floors");
            }
        }
    }

    [Test]
    public static void HiveBlocksClearTheStreets()
    {
        // Hives straddle streets: nothing of theirs over the paving lower than 7 m, and no leg on it.
        int spans = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            for (int cz = -7; cz < 7; cz++)
            for (int cx = -7; cx < 7; cx++)
            {
                var plan = gen.PlanColumn(cx, cz);
                if (plan.Megastructures.Count == 0) continue;
                var paving = new List<Block>();
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    paving.AddRange(gen.PlanColumn(cx + dx, cz + dz).Blocks.Where(b => b.Kind is BlockKind.Road or BlockKind.Lane or BlockKind.Sidewalk));
                }

                foreach (var b in plan.Blocks)
                {
                    if (!plan.Megastructures.Any(m => m.Zones.Any(z => z.Contains(b.Footprint.Center)))) continue;
                    if (b.Kind is BlockKind.Ground or BlockKind.Road or BlockKind.Lane or BlockKind.Sidewalk or BlockKind.Median) continue;
                    var footprint = b.Footprint.Shrink(0.1f);
                    foreach (var p in paving)
                    {
                        if (!p.Footprint.Overlaps(footprint, tolerance: 0f)) continue;
                        float street = footprint.Corners().Append(footprint.Center).Max(q => gen.Roads.StreetHeight(q));
                        Assert.True(b.Kind != BlockKind.Column || b.Bounds.Min.Y > street, $"seed {seed}: a hive leg at {b.Footprint.Center} stands on a {p.Kind}");
                        Assert.True(b.Bounds.Min.Y >= street + 7f,
                            $"seed {seed}: a {b.Kind} of a hive at {b.Footprint.Center} hangs {b.Bounds.Min.Y - street:F1} m over a {p.Kind}");
                        spans++;
                        break;
                    }
                }
            }
        }

        Assert.True(spans > 0, "no hive spans a street at all");
    }

    [Test]
    public static void HiveBlocksStandOnEnoughLegs()
    {
        // Along each row of legs, measured along the spine: no span longer than the widest street needs, no end
        // reaching far past its last leg, and legs about every 6.5 m where nothing is in the way.
        int hives = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var m in Hives(gen, 10))
            {
                hives++;
                var at = new float[m.Spine.Length];
                for (int k = 0; k + 1 < m.Spine.Length; k++) at[k + 1] = at[k] + Vector2.Distance(m.Spine[k], m.Spine[k + 1]);
                var legs = new List<Block>();
                var seen = new HashSet<Vector2>();
                foreach (var p in m.Spine)
                foreach (var b in BlocksAround(gen, p))
                {
                    if (b.Kind != BlockKind.Column || !m.Zones.Any(z => z.Contains(b.Footprint.Center))) continue;
                    if (b.Bounds.Min.Y > gen.Terrain.SurfaceAt(b.Footprint.Center) || !seen.Add(b.Footprint.Center)) continue;
                    if (b.Bounds.Max.Y < m.FirstFloor.Min() - CityGenerator.HiveBeamDepth - 1f) continue;   // only legs reach up to the beams (lamps and poles do not)
                    legs.Add(b);
                }

                foreach (float side in new[] { 1f, -1f })
                {
                    var row = new List<float>();
                    foreach (var leg in legs)
                    {
                        int k = Enumerable.Range(0, m.Segments).OrderBy(i => MathF.Abs(m.Body(i).ToLocal(leg.Footprint.Center).X) > m.Body(i).HalfExtents.X ? 1 : 0)
                            .ThenBy(i => MathF.Abs(m.Body(i).ToLocal(leg.Footprint.Center).Y)).First();
                        var local = m.Body(k).ToLocal(leg.Footprint.Center);
                        if (MathF.Sign(local.Y) != side) continue;
                        row.Add(at[k] + m.Body(k).HalfExtents.X + local.X);
                    }

                    row.Sort();
                    float length = at[^1];
                    Assert.True(row.Count >= length / 12f, $"seed {seed}: the hive at {m.Spine[0]} has only {row.Count} legs in a {length:F0} m row");
                    Assert.True(row[0] <= CityGenerator.HiveMaxOverhang + 0.5f && length - row[^1] <= CityGenerator.HiveMaxOverhang + 0.5f,
                        $"seed {seed}: the hive at {m.Spine[0]} reaches {MathF.Max(row[0], length - row[^1]):F1} m past its last leg");
                    for (int i = 1; i < row.Count; i++)
                    {
                        Assert.True(row[i] - row[i - 1] <= CityGenerator.HiveMaxSpan + 0.5f,
                            $"seed {seed}: the hive at {m.Spine[0]} spans {row[i] - row[i - 1]:F1} m between legs");
                    }
                }
            }
        }

        Assert.True(hives >= 4, $"only {hives} hives to check");
    }

    [Test]
    public static void NothingIsBuiltUnderAHive()
    {
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            for (int cz = -7; cz < 7; cz++)
            for (int cx = -7; cx < 7; cx++)
            {
                var plan = gen.PlanColumn(cx, cz);
                foreach (var m in plan.Megastructures)
                foreach (var zone in m.Zones)
                {
                    foreach (var b in plan.Buildings)
                    {
                        Assert.True(!zone.Overlaps(b.Footprint, 0f), $"seed {seed}: a building at {b.Footprint.Center} stands under a hive");
                    }

                    foreach (var p in plan.Parking)
                    {
                        Assert.True(!zone.Overlaps(p.Lot, 0f), $"seed {seed}: parking at {p.Lot.Center} lies under a hive");
                    }

                    foreach (var p in plan.Places)
                    {
                        Assert.True(!zone.Overlaps(p.Lot, 0f), $"seed {seed}: a {p.Kind} at {p.Lot.Center} lies under a hive");
                    }
                }
            }
        }
    }

    [Test]
    public static void HiveTowersCanBeClimbed()
    {
        // Every level of a tower is a flight up from the one below (slab at both ends, headroom above), and
        // the bridges walk from the tower onto a gallery, or at the top onto the roof.
        int towers = 0, bridges = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var m in Hives(gen, 10).Where(h => h.Tower is not null))
            {
                towers++;
                var t = m.Tower!.Value;
                var blocks = BlocksAround(gen, t.Center);
                var inside = blocks.Where(b => t.Shrink(-0.5f).Contains(b.Footprint.Center)).ToList();
                bool SurfaceAt(Vector2 q, float top) => blocks.Any(b => b.Kind is BlockKind.Ledge or BlockKind.Building
                    && b.Footprint.Contains(q) && MathF.Abs(b.Bounds.Max.Y - top) < 0.01f);

                var levels = m.TowerLevels;
                for (int k = 0; k + 1 < levels.Length; k++)
                {
                    float low = levels[k], high = levels[k + 1];
                    var flight = inside.SingleOrDefault(b => b.Kind == BlockKind.EntranceStairs && MathF.Abs(b.Bounds.Min.Y - low) < 1e-3f);
                    Assert.True(flight.Kind == BlockKind.EntranceStairs && MathF.Abs(flight.Bounds.Max.Y - high) < 1e-3f,
                        $"tower at {t.Center}: no flight from {low:F1} to {high:F1}");

                    var f = flight.Footprint;
                    float sign = flight.Rise == RampRise.TowardPositiveZ ? 1f : -1f;
                    for (float s = 0.05f; s <= 0.95f; s += 0.1f)
                    {
                        var at = f.ToWorld(new Vector2(0f, sign * f.HalfExtents.Y * (2f * s - 1f)));
                        float surface = low + (high - low) * s;
                        foreach (var b in inside)
                        {
                            if (b.Equals(flight) || b.Kind == BlockKind.Stairs || !b.Footprint.Contains(at)) continue;
                            bool inTheWay = b.Bounds.Min.Y < surface + 2f && b.Bounds.Max.Y > surface + 0.25f;
                            Assert.True(!inTheWay, $"tower at {t.Center}: a {b.Kind} blocks the flight from {low:F1} at {at}");
                        }
                    }

                    var foot = f.ToWorld(new Vector2(0f, -sign * (f.HalfExtents.Y + 0.3f)));
                    var head = f.ToWorld(new Vector2(0f, sign * (f.HalfExtents.Y + 0.5f)));
                    Assert.True(SurfaceAt(foot, low), $"tower at {t.Center}: nothing to stand on at the foot of the flight from {low:F1}");
                    Assert.True(SurfaceAt(head, high), $"tower at {t.Center}: nothing to stand on at the head of the flight from {low:F1}");
                }

                // Walk each bridge from the tower's face toward the hive until on its body (the roof) or past its gallery.
                var body = m.Body(m.TowerSegment);
                foreach (float level in levels.Skip(1).Where(l => CityGenerator.IsBridgeLevel(m, l)))
                {
                    bridges++;
                    bool roof = MathF.Abs(level - m.Roof(m.TowerSegment)) < 0.01f;
                    for (float d = 0.3f; d < 20f; d += 0.4f)
                    {
                        var at = t.ToWorld(new Vector2(CityGenerator.TowerBridgeX, -CityGenerator.TowerHalfDepth - d));
                        float off = MathF.Abs(body.ToLocal(at).Y);
                        if (off < m.HalfDepth - (roof ? 1f : -0.3f)) break;
                        Assert.True(SurfaceAt(at, level), $"tower at {t.Center}: the bridge at {level:F1} has a hole {d:F1} m out");
                    }
                }
            }
        }

        Assert.True(towers >= 3 && bridges >= towers * 3, $"only {towers} hive towers with {bridges} bridges to check");
    }
}
