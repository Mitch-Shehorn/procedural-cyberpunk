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

    private static readonly ulong[] Seeds = { 1337, 2026, 7 };

    /// <summary>Every megastructure planned within about a kilometer of the origin, and the landmarks within three.</summary>
    private static List<Megastructure> All(CityGenerator gen) =>
        gen.MegastructuresNear(new Rect2(-1024f, -1024f, 1024f, 1024f))
            .Concat(gen.LandmarksNear(new Rect2(-3072f, -3072f, 3072f, 3072f)))
            .GroupBy(m => m.Id).Select(g => g.First()).ToList();

    private static readonly MegastructureKind[] Landmarks =
    {
        MegastructureKind.BroadcastTower, MegastructureKind.Arena, MegastructureKind.PowerStation, MegastructureKind.Colossus,
        MegastructureKind.Skyliner,
    };

    private static readonly MegastructureKind[] Corporate =
        { MegastructureKind.CorpTower, MegastructureKind.CorpPyramid, MegastructureKind.TowerBundle, MegastructureKind.Gateway };

    /// <summary>The blocks of every column a megastructure's zones reach, and which of them are its own (centered in a zone).</summary>
    private static (List<Block> Around, List<Block> Own) BlocksOf(CityGenerator gen, Megastructure m)
    {
        var b = m.Zones[0].Bounds();
        foreach (var z in m.Zones)
        {
            var o = z.Bounds();
            b = new Rect2(MathF.Min(b.MinX, o.MinX), MathF.Min(b.MinZ, o.MinZ), MathF.Max(b.MaxX, o.MaxX), MathF.Max(b.MaxZ, o.MaxZ));
        }

        var around = new List<Block>();
        int c0x = (int)MathF.Floor(b.MinX / 64f) - 1, c1x = (int)MathF.Floor(b.MaxX / 64f) + 1;
        int c0z = (int)MathF.Floor(b.MinZ / 64f) - 1, c1z = (int)MathF.Floor(b.MaxZ / 64f) + 1;
        for (int cz = c0z; cz <= c1z; cz++)
        for (int cx = c0x; cx <= c1x; cx++) around.AddRange(gen.PlanColumn(cx, cz).Blocks);
        var own = around.Where(x => x.Kind is not (BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median or BlockKind.Ground)
            && m.Zones.Any(z => z.Contains(x.Footprint.Center))).ToList();
        return (around, own);
    }

    /// <summary>A couple of each kind across the seeds, with their generators.</summary>
    private static IEnumerable<(CityGenerator Gen, ulong Seed, Megastructure M)> Samples(int perKind)
    {
        var count = new Dictionary<MegastructureKind, int>();
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var m in All(gen).OrderBy(x => x.Site.Center.Length() + x.Spine.Select(p => p.Length()).DefaultIfEmpty(0f).Min()))
            {
                if (count.GetValueOrDefault(m.Kind) >= perKind) continue;
                count[m.Kind] = count.GetValueOrDefault(m.Kind) + 1;
                yield return (gen, seed, m);
            }
        }
    }

    [Test]
    public static void EveryMegastructureKindAppears()
    {
        var seen = new HashSet<MegastructureKind>();
        foreach (ulong seed in Seeds)
        {
            // (Landmarks are rare: look for them farther out; the corporate kinds want Corp Core, so look out 2 km.)
            var gen = new CityGenerator(Config, seed);
            seen.UnionWith(All(gen).Select(m => m.Kind));
            seen.UnionWith(gen.MegastructuresNear(new Rect2(-2048f, -2048f, 2048f, 2048f)).Select(m => m.Kind));
            seen.UnionWith(gen.LandmarksNear(new Rect2(-4096f, -4096f, 4096f, 4096f)).Select(m => m.Kind));
        }

        var missing = Enum.GetValues<MegastructureKind>().Where(k => !seen.Contains(k)).ToList();
        Assert.True(missing.Count == 0, $"never planned: {string.Join(", ", missing)}");
    }

    [Test]
    public static void LandmarksKeepTheStreetsOut()
    {
        // A landmark's site is its own: the local streets that would cross it are left out, and it keeps clear of
        // arterials and highways. A handful of landmarks per seed within 3 km.
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var landmarks = All(gen).Where(m => Landmarks.Contains(m.Kind)).ToList();
            Assert.True(landmarks.Count >= 6, $"seed {seed}: only {landmarks.Count} landmarks within 3 km");
        }

        foreach (var (gen, seed, m) in Samples(2).Where(x => Landmarks.Contains(x.M.Kind)))
        {
            var (around, _) = BlocksOf(gen, m);
            var streets = around.Where(b => b.Kind is BlockKind.Road or BlockKind.Lane or BlockKind.Sidewalk && m.Site.Contains(b.Footprint.Center)).ToList();
            Assert.True(streets.Count == 0, $"seed {seed}: {streets.Count} pieces of street cross the {m.Kind} at {m.Site.Center}"
                + (streets.Count > 0 ? $", one a {streets[0].Kind} at {streets[0].Footprint.Center}" : ""));
            foreach (var e in gen.Roads.EdgesNear(m.Site.Bounds(), RoadClass.Highway))
            foreach (var sg in e.Segments)
            {
                Assert.True(!m.Site.IntersectsSegment(sg.A, sg.B, e.Width * 0.5f), $"seed {seed}: a highway passes over the {m.Kind} at {m.Site.Center}");
            }
        }
    }

    [Test]
    public static void CorpCoreIsLitteredWithMegastructures()
    {
        // Corporate megastructures, counted against how much Corp Core ground there is (sampled every 64 m).
        int structures = 0, corpColumns = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            int here = All(gen).Count(m => Corporate.Contains(m.Kind));
            int ground = 0;
            for (int z = -16; z < 16; z++)
            for (int x = -16; x < 16; x++)
            {
                if (gen.Districts.GetDistrict(x * 64f + 32f, z * 64f + 32f) == DistrictType.CorpCore) ground++;
            }

            Assert.True(ground < 20 || here >= 2, $"seed {seed}: {here} corporate megastructures over {ground} Corp Core columns");
            structures += here;
            corpColumns += ground;
        }

        float perKm2 = structures / (corpColumns * 64f * 64f / 1e6f);
        Assert.True(perKm2 >= 8f, $"only {perKm2:F1} corporate megastructures per km² of Corp Core");
    }

    [Test]
    public static void MegastructuresKeepTheirSurfacesApart()
    {
        // The surface, floating and hanging checks the rest of the city gets near the origin, around a couple of
        // every kind (most stand farther out).
        var problems = new List<string>();
        foreach (var (gen, seed, m) in Samples(2))
        {
            var (around, own) = BlocksOf(gen, m);
            var others = around.Where(b => b.Kind is not (BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Ground or BlockKind.EntranceStairs)).ToList();
            foreach (var a in own.Where(b => b.Kind != BlockKind.EntranceStairs))
            {
                foreach (var b in others)
                {
                    if (a.Equals(b) || (a.Kind == b.Kind && a.Style == b.Style) || !SurfaceTests.Near(a, b)) continue;
                    if (SurfaceTests.SharedFace(a, b) is { } where && problems.Count < 10) problems.Add($"seed {seed} {m.Kind}: {a.Kind} / {b.Kind} {where}");
                }

                if (a.Bounds.Min.Y > gen.Terrain.RangeUnder(a.Footprint).High + 0.1f)
                {
                    var reach = a.Footprint.Shrink(-0.1f);
                    bool touches = around.Any(o => !o.Equals(a) && o.Bounds.Min.Y <= a.Bounds.Max.Y + 0.1f && o.Bounds.Max.Y >= a.Bounds.Min.Y - 0.1f
                        && reach.Overlaps(o.Footprint, 0f));
                    if (!touches && problems.Count < 10) problems.Add($"seed {seed} {m.Kind}: a {a.Kind} at {a.Footprint.Center}, y {a.Bounds.Min.Y:F1}, floats");
                }

                if (BlockKinds.RestsOnGround(a.Kind) && a.Kind is not (BlockKind.Paving or BlockKind.Stairs))
                {
                    var c = a.Footprint.Center;
                    float bottom = MathF.Min(MathF.Min(a.BottomAt(0), a.BottomAt(1)), MathF.Min(a.BottomAt(2), a.BottomAt(3)));
                    bool held = bottom <= gen.Terrain.SurfaceAt(c) + 0.05f || around.Any(o => !o.Equals(a) && o.Footprint.Contains(c)
                        && o.Bounds.Min.Y < bottom + 0.01f && o.Bounds.Max.Y >= bottom - 0.05f);
                    if (!held && problems.Count < 10) problems.Add($"seed {seed} {m.Kind}: a {a.Kind} at {c} hangs at {bottom:F1}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Test]
    public static void MegastructuresClearTheStreets()
    {
        // Nothing of a megastructure over a street lower than 7 m, no leg on one; the gateway's bridge 12 m up.
        int spans = 0;
        foreach (var (gen, seed, m) in Samples(3))
        {
            var (around, own) = BlocksOf(gen, m);
            var paving = around.Where(b => b.Kind is BlockKind.Road or BlockKind.Lane or BlockKind.Sidewalk).ToList();
            foreach (var b in own)
            {
                var footprint = b.Footprint.Shrink(0.1f);
                foreach (var p in paving)
                {
                    if (!p.Footprint.Overlaps(footprint, tolerance: 0f)) continue;
                    float street = footprint.Corners().Append(footprint.Center).Max(q => gen.Roads.StreetHeight(q));
                    Assert.True(b.Bounds.Min.Y >= street + 7f, $"seed {seed} {m.Kind}: a {b.Kind} at {b.Footprint.Center} hangs {b.Bounds.Min.Y - street:F1} m over a {p.Kind}");
                    spans++;
                    break;
                }
            }

            if (m.Kind == MegastructureKind.Gateway)
            {
                var span = m.Parts[2];
                Assert.True(paving.Any(p => p.Kind == BlockKind.Road && span.Contains(p.Footprint.Center)), $"seed {seed}: the gateway at {span.Center} spans no street");
                float street = span.Corners().Append(span.Center).Max(q => gen.Roads.StreetHeight(q));
                Assert.True(m.SpanBottom >= street + 12f - 0.01f, $"seed {seed}: the gateway at {span.Center} is {m.SpanBottom - street:F1} m over its street");
            }
        }

        Assert.True(spans > 0, "no megastructure spans a street at all");
    }

    [Test]
    public static void CorporatePlazasCanBeReached()
    {
        // A plaza standing above the ground at its front has steps up across it.
        int raised = 0;
        foreach (var (gen, seed, m) in Samples(4).Where(x => x.M.Kind is MegastructureKind.CorpTower or MegastructureKind.CorpPyramid or MegastructureKind.TowerBundle))
        {
            var f = m.Site;
            var front = f.ToWorld(new Vector2(0f, f.HalfExtents.Y - 0.2f));
            if (m.Level - gen.Terrain.SurfaceAt(front) <= 0.3f) continue;
            raised++;
            var (_, own) = BlocksOf(gen, m);
            Assert.True(own.Any(b => b.Kind == BlockKind.EntranceStairs && b.Footprint.Contains(front) && MathF.Abs(b.Bounds.Max.Y - m.Level) < 0.02f),
                $"seed {seed} {m.Kind}: no steps up to the plaza at {f.Center}, {m.Level - gen.Terrain.SurfaceAt(front):F1} m above the ground in front");
        }

        Assert.True(raised >= 1, "no raised plazas to check");
    }

    [Test]
    public static void NothingIsBuiltUnderAnyMegastructure()
    {
        foreach (var (gen, seed, m) in Samples(3))
        {
            var b = m.Zones[0].Bounds();
            int c0x = (int)MathF.Floor(b.MinX / 64f) - 1, c0z = (int)MathF.Floor(b.MinZ / 64f) - 1;
            for (int cz = c0z; cz <= c0z + 3; cz++)
            for (int cx = c0x; cx <= c0x + 3; cx++)
            {
                var plan = gen.PlanColumn(cx, cz);
                foreach (var zone in m.Zones)
                {
                    Assert.True(!plan.Buildings.Any(x => zone.Overlaps(x.Footprint, 0f)), $"seed {seed} {m.Kind}: a building stands in its ground");
                    Assert.True(!plan.Parking.Any(x => zone.Overlaps(x.Lot, 0f)), $"seed {seed} {m.Kind}: parking lies in its ground");
                    Assert.True(!plan.Places.Any(x => zone.Overlaps(x.Lot, 0f)), $"seed {seed} {m.Kind}: a place lies in its ground");
                }
            }
        }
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
