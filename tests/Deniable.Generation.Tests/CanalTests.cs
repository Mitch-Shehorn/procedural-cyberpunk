using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class CanalTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;
    private static readonly ulong[] Seeds = { 1337, 2026, 7 };

    /// <summary>Columns from -Radius to Radius - 1 either way round the origin.</summary>
    private const int Radius = 6;

    /// <summary>The blocks of the columns round the origin, and the canals well inside them.</summary>
    private static (List<RoadEdge> Canals, List<Block> Blocks) Around(CityGenerator gen)
    {
        var blocks = new List<Block>();
        for (int cz = -Radius; cz < Radius; cz++)
        for (int cx = -Radius; cx < Radius; cx++) blocks.AddRange(gen.PlanColumn(cx, cz).Blocks);

        float r = Radius * 64f - 40f;
        var inner = new Rect2(-r, -r, r, r);
        var canals = gen.Roads.CanalsNear(inner).Where(c => c.Segments.All(s => inner.Contains(s.Midpoint))).ToList();
        return (canals, blocks);
    }

    private static float WaterHalf(RoadEdge canal) => RoadNetwork.CanalWaterHalf(canal.District);

    /// <summary>From the centerline to the outside of the walls.</summary>
    private static float Half(RoadEdge canal) => RoadNetwork.CanalHalf(WaterHalf(canal));

    private static IEnumerable<Obb2> Strips(RoadEdge canal, float from, float to)
    {
        foreach (var s in canal.Segments)
        {
            var d = Vector2.Normalize(s.B - s.A);
            var n = new Vector2(-d.Y, d.X);
            float mid = (from + to) * 0.5f, half = (to - from) * 0.5f;
            foreach (float side in new[] { -1f, 1f })
            {
                yield return Obb2.AlongSegment(s.A + n * side * mid, s.B + n * side * mid, half, 0f);
            }
        }
    }

    [Test]
    public static void CanalsRunThroughTheWaterfrontQuarters()
    {
        // Canals take some of the lattice's lines in the waterfront quarters: kilometers of them in every seed, in
        // most kinds of district.
        var districts = new HashSet<DistrictType>();
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var canals = gen.Roads.CanalsNear(new Rect2(-2000f, -2000f, 2000f, 2000f));
            float length = canals.Sum(c => c.Segments.Sum(s => Vector2.Distance(s.A, s.B)));
            Assert.True(canals.Count >= 20 && length >= 3000f, $"seed {seed}: only {canals.Count} canals, {length:F0} m");
            districts.UnionWith(canals.Select(c => c.District));
        }

        Assert.True(districts.Count >= 4, $"canals only in {string.Join(", ", districts)}");
    }

    [Test]
    public static void NothingIsBuiltOnACanal()
    {
        // Lots, places and megastructures keep off a canal's water, quays and walls.
        var kinds = new[]
        {
            BlockKind.Building, BlockKind.Shack, BlockKind.Shed, BlockKind.Container, BlockKind.Tank, BlockKind.Stack,
            BlockKind.ParkingLot, BlockKind.Stall, BlockKind.Awning, BlockKind.Fence, BlockKind.Tree, BlockKind.Crane,
        };
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            var ground = canals.SelectMany(c => c.Segments.Select(s => Obb2.AlongSegment(s.A, s.B, Half(c) - 0.3f, 0f))).ToList();
            foreach (var b in blocks.Where(b => kinds.Contains(b.Kind)))
            {
                var f = b.Footprint.Shrink(0.3f);
                Assert.True(!ground.Any(g => g.Overlaps(f, 0f)), $"seed {seed}: a {b.Kind} at {b.Footprint.Center} stands on a canal");
            }
        }
    }

    [Test]
    public static void StreetsCrossCanalsOnThinBridges()
    {
        // Over the water a street's paving is a thin slab (a bridge), and a street only ends in a canal where the
        // next one carries straight on across it: no dead end or junction stands in the water.
        int bridges = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            var water = canals.SelectMany(c => c.Segments.Select(s => Obb2.AlongSegment(s.A, s.B, WaterHalf(c) - 0.5f, 0f))).ToList();
            foreach (var b in blocks.Where(b => b.IsDraped && b.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median))
            {
                if (!water.Any(w => w.Overlaps(b.Footprint, 0f))) continue;
                for (int k = 0; k < 4; k++)
                {
                    Assert.True(b.TopAt(k) - b.BottomAt(k) <= 1.01f, $"seed {seed}: a {b.Kind} {b.TopAt(k) - b.BottomAt(k):F1} m thick over a canal at {b.Footprint.Center}");
                }

                if (b.Kind == BlockKind.Road) bridges++;
            }

            float r = Radius * 64f;
            var streets = gen.Roads.EdgesNear(new Rect2(-r, -r, r, r), RoadClass.Local);
            var ends = new Dictionary<Vector2, int>();
            foreach (var e in streets)
            foreach (var p in new[] { e.Points[0], e.Points[^1] }) ends[p] = ends.GetValueOrDefault(p) + 1;
            foreach (var (p, count) in ends)
            {
                var c = canals.FirstOrDefault(c => c.Segments.Any(s => GeometryMath.DistanceToSegment(p, s.A, s.B) < Half(c)));
                if (c is null) continue;
                Assert.True(count == 2, $"seed {seed}: {count} street(s) end in a canal at {p}");
            }
        }

        Assert.True(bridges > 0, "no streets cross a canal at all");
    }

    [Test]
    public static void BridgesLeaveHeadroomOverTheQuays()
    {
        // The towpaths pass under the bridges: whatever spans a quay (a bridge's slab and its soffit) is 2 m or more over it.
        int spans = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            var overhead = blocks.Where(b => b.IsDraped && b.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median or BlockKind.Ledge).ToList();
            foreach (var canal in canals)
            {
                float quay = canal.Heights[0] + RoadNetwork.CanalQuayRise;
                foreach (var strip in Strips(canal, WaterHalf(canal) + 0.3f, WaterHalf(canal) + RoadNetwork.CanalQuay - 0.3f))
                foreach (var b in overhead.Where(b => b.Footprint.Overlaps(strip, 0f)))
                {
                    float bottom = Enumerable.Range(0, 4).Min(b.BottomAt);
                    if (bottom <= quay + 0.1f) continue;
                    spans++;
                    Assert.True(bottom >= quay + 2f, $"seed {seed}: a {b.Kind} {bottom - quay:F2} m over the quay at {b.Footprint.Center}");
                }
            }
        }

        Assert.True(spans > 0, "nothing spans a quay at all");
    }

    [Test]
    public static void CanalsLieWellBelowTheStreets()
    {
        // The water lies under the lowest ground along a canal, with room for a quay and a bridge over it.
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var canal in gen.Roads.CanalsNear(new Rect2(-1500f, -1500f, 1500f, 1500f)))
            {
                float level = canal.Heights[0];
                foreach (var s in canal.Segments)
                for (float t = 0f; t <= 1f; t += 0.25f)
                {
                    var p = Vector2.Lerp(s.A, s.B, t);
                    float ground = gen.Roads.StreetHeight(p);
                    Assert.True(ground >= level + 4.3f, $"seed {seed}: canal {canal.Id} only {ground - level:F1} m under the ground at {p}");
                }
            }
        }
    }

    [Test]
    public static void StepsLeadDownToTheQuays()
    {
        // Now and then steps come down the wall to a quay: their foot on the quay.
        int found = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            var stairs = blocks.Where(b => b.Kind == BlockKind.Stairs).ToList();
            foreach (var canal in canals)
            {
                float quay = canal.Heights[0] + RoadNetwork.CanalQuayRise;
                foreach (var strip in Strips(canal, WaterHalf(canal) + 0.3f, WaterHalf(canal) + RoadNetwork.CanalQuay - 0.3f))
                {
                    found += stairs.Count(b => b.Footprint.Overlaps(strip, 0f) && MathF.Abs(b.Bounds.Min.Y - quay) < 0.3f);
                }
            }
        }

        Assert.True(found > 0, "no steps down to a quay");
    }

    [Test]
    public static void CanalsAreCutCleanlyOutOfTheGround()
    {
        // No ground is left over a canal's water or quays: not where it meets a basin at a slant, not along the seams
        // between its pieces.
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, _) = Around(gen);
            var dug = canals.SelectMany(c => c.Segments.Select(s => Obb2.AlongSegment(s.A, s.B, WaterHalf(c) + RoadNetwork.CanalQuay - 0.3f, 0f))).ToList();
            for (int cz = -Radius; cz < Radius; cz++)
            for (int cx = -Radius; cx < Radius; cx++)
            {
                var g = gen.PlanColumn(cx, cz).Ground;
                for (int k = 0; k < g.Positions.Length; k += 3)
                {
                    var c = (g.Positions[k] + g.Positions[k + 1] + g.Positions[k + 2]) / 3f;
                    var p = new Vector2(c.X, c.Z);
                    Assert.True(!dug.Any(d => d.Contains(p)), $"seed {seed}: ground left in a canal at {p}");
                }
            }
        }
    }

    [Test]
    public static void BasinsStepDownToLowerCanalsOverWeirs()
    {
        // Where a basin stands higher than a canal leaving it, its water stops at a weir: none of it runs out over that
        // canal's quays.
        int checkedQuays = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            // (The strips of water through a basin's openings: inside a basin, its water rightly covers the drowned end of a
            // lower canal running into it.)
            var water = blocks.Where(b => b.Kind == BlockKind.Water && MathF.Min(b.Footprint.HalfExtents.X, b.Footprint.HalfExtents.Y) < 0.35f).ToList();
            foreach (var canal in canals)
            {
                float quay = canal.Heights[0] + RoadNetwork.CanalQuayRise;
                foreach (var strip in Strips(canal, WaterHalf(canal) + 0.3f, WaterHalf(canal) + RoadNetwork.CanalQuay - 0.3f))
                foreach (var w in water.Where(w => w.Footprint.Overlaps(strip, 0f)))
                {
                    checkedQuays++;
                    Assert.True(w.Bounds.Max.Y <= quay, $"seed {seed}: water {w.Bounds.Max.Y - quay:F1} m over a quay at {w.Footprint.Center}");
                }
            }
        }

        Assert.True(checkedQuays > 0, "no water near any quay to check");
    }
}
