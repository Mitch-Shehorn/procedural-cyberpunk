using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class DistrictTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    /// <summary>What the building forms add besides the main blocks (whose lots are cleared of streets already).</summary>
    private static readonly BlockKind[] Details =
    {
        BlockKind.Column, BlockKind.Ledge, BlockKind.Awning, BlockKind.Sign, BlockKind.Shack, BlockKind.Shed,
        BlockKind.Stack, BlockKind.Tank, BlockKind.Container, BlockKind.Fence, BlockKind.Rubble,
        // and what places add
        BlockKind.Paving, BlockKind.Monument, BlockKind.Crane, BlockKind.Wreck, BlockKind.Stall, BlockKind.Tree, BlockKind.Skeleton,
    };

    [Test]
    public static void EveryDistrictBuildsItsOwnForms()
    {
        var seen = new Dictionary<DistrictType, HashSet<BuildingForm>>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            for (int cz = -10; cz <= 10; cz++)
            for (int cx = -10; cx <= 10; cx++)
            {
                foreach (var b in gen.PlanColumn(cx, cz).Buildings)
                {
                    var district = gen.Districts.GetDistrict(b.Footprint.Center.X, b.Footprint.Center.Y);
                    if (!seen.TryGetValue(district, out var forms)) seen[district] = forms = new HashSet<BuildingForm>();
                    forms.Add(b.Form);
                }
            }
        }

        void Expect(DistrictType district, params BuildingForm[] forms)
        {
            Assert.True(seen.ContainsKey(district), $"no {district} buildings in the sample");
            foreach (var form in forms) Assert.True(seen[district].Contains(form), $"no {form} in {district} ({string.Join(", ", seen[district])})");
        }

        Expect(DistrictType.CorpCore, BuildingForm.SetbackTower, BuildingForm.Ziggurat);
        Expect(DistrictType.Residential, BuildingForm.SlabOnPilotis, BuildingForm.GalleryBlock);
        Expect(DistrictType.Market, BuildingForm.Shophouse);
        Expect(DistrictType.Industrial, BuildingForm.Shed);
        Expect(DistrictType.Slag, BuildingForm.Ruin, BuildingForm.Shanty);
        Assert.True(!seen[DistrictType.Slag].Contains(BuildingForm.SetbackTower), "corporate towers in the Slag");
    }

    [Test]
    public static void BuildingsKeepTheStreetsClear()
    {
        // Nothing a building form adds stands on a road; over a sidewalk only awnings, signs and
        // galleries reach, well above head height.
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            int overSidewalk = 0;
            for (int cz = -6; cz <= 6; cz++)
            for (int cx = -6; cx <= 6; cx++)
            {
                var plan = gen.PlanColumn(cx, cz);
                var blocks = plan.Blocks;
                var paving = new List<Block>();
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    paving.AddRange(gen.PlanColumn(cx + dx, cz + dz).Blocks.Where(b => b.Kind is BlockKind.Road or BlockKind.Lane or BlockKind.Sidewalk));
                }

                // (Megastructures span streets on purpose: HiveBlockTests hold them to their own clearance.)
                foreach (var d in blocks.Where(b => Details.Contains(b.Kind)
                    && !plan.Megastructures.Any(m => m.Zones.Any(z => z.Contains(b.Footprint.Center)))))
                {
                    var footprint = d.Footprint.Shrink(0.1f);
                    foreach (var p in paving)
                    {
                        if (!p.Footprint.Overlaps(footprint, tolerance: 0f)) continue;

                        // The sidewalk's top under the block (tiles are draped 3 cm under the street surface).
                        float surface = d.Footprint.Corners().Append(d.Footprint.Center).Max(q => gen.Roads.StreetHeight(q)) - 0.03f;
                        // (A canal under a bridge, wholly below the street's slab, is out of the way.)
                        if (d.Bounds.Max.Y <= surface - 0.9f) continue;
                        Assert.True(p.Kind == BlockKind.Sidewalk,
                            $"seed {seed}: a {d.Kind} at {d.Footprint.Center} stands on a {p.Kind}");
                        Assert.True(d.Kind is BlockKind.Awning or BlockKind.Sign or BlockKind.Ledge && d.Bounds.Min.Y >= surface + 2.5f,
                            $"seed {seed}: a {d.Kind} at {d.Footprint.Center} reaches down to {d.Bounds.Min.Y - surface:F1} m over a sidewalk");
                        overSidewalk++;
                    }
                }
            }

            Assert.True(overSidewalk > 0, $"seed {seed}: no awnings or signs over the sidewalks at all");
        }
    }

    [Test]
    public static void SlabsOnPilotisLeaveRoomToWalkUnder()
    {
        var gen = new CityGenerator(Config, 2026);
        int slabs = 0;
        for (int cz = -10; cz <= 10; cz++)
        for (int cx = -10; cx <= 10; cx++)
        {
            foreach (var b in gen.PlanColumn(cx, cz).Buildings.Where(b => b.Form == BuildingForm.SlabOnPilotis))
            {
                slabs++;
                float underside = b.BaseHigh + Config.FloorHeight;
                var h = b.Footprint.HalfExtents;
                for (float u = -0.95f; u <= 0.95f; u += 0.19f)
                for (float v = -0.95f; v <= 0.95f; v += 0.19f)
                {
                    var p = b.Footprint.ToWorld(new Vector2(u * h.X, v * h.Y));
                    float headroom = underside - gen.Terrain.SurfaceAt(p);
                    Assert.True(headroom >= 3.9f, $"only {headroom:F1} m under the slab at {p}");
                }
            }
        }

        Assert.True(slabs > 0, "no slabs on pilotis in the sample");
    }

    [Test]
    public static void GroundCoverFollowsTheDistricts()
    {
        var gen = new CityGenerator(Config, 1337);
        var counts = new Dictionary<(DistrictType, GroundCover), int>();
        for (int cz = -8; cz <= 8; cz++)
        for (int cx = -8; cx <= 8; cx++)
        {
            var g = gen.PlanColumn(cx, cz).Ground;
            for (int k = 0; k < g.Positions.Length; k++)
            {
                var key = (gen.Districts.GetDistrict(g.Positions[k].X, g.Positions[k].Z), g.Covers[k]);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        GroundCover Most(DistrictType d) => counts.Where(c => c.Key.Item1 == d).OrderByDescending(c => c.Value).First().Key.Item2;
        Assert.Equal(GroundCover.Concrete, Most(DistrictType.CorpCore), "corporate ground is not concrete");
        Assert.Equal(GroundCover.Grass, Most(DistrictType.Residential), "estate ground is not mostly grass");
        Assert.True(Most(DistrictType.Slag) is GroundCover.Rubble or GroundCover.Dirt, "the Slag is not rubble and dirt");
    }

    [Test]
    public static void MediansBendWithoutGaps()
    {
        // Median strips end exactly at their joints, so the outside of every bend needs a bevel piece
        // like the road's: a point just inside the outer edge, on the bend, is always on a median.
        var gen = new CityGenerator(Config, 2026);
        int bends = 0;
        var area = new Rect2(-512f, -512f, 512f, 512f);
        var ends = new List<Vector2>();
        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        foreach (var edge in gen.Roads.EdgesNear(area.Expand(64f), roadClass))
        {
            ends.Add(edge.Points[0]);
            ends.Add(edge.Points[^1]);
        }

        foreach (var edge in gen.Roads.EdgesNear(area, RoadClass.Arterial))
        {
            for (int i = 1; i + 1 < edge.Points.Count; i++)
            {
                var p = edge.Points[i];
                if (!area.Contains(p) || ends.Any(e => Vector2.Distance(e, p) < 24f)) continue;
                var d1 = Vector2.Normalize(p - edge.Points[i - 1]);
                var d2 = Vector2.Normalize(edge.Points[i + 1] - p);
                float turn = d1.X * d2.Y - d1.Y * d2.X;
                if (MathF.Abs(turn) < 0.004f) continue; // a gap under a millimeter: no bevel needed
                var along = Vector2.Normalize(d1 + d2);
                var left = new Vector2(-along.Y, along.X);
                var probe = p + (turn > 0f ? -left : left) * 1.05f;
                var chunk = ChunkCoord.FromWorld(p.X, 0f, p.Y, Config);
                bool covered = false;
                for (int dz = -1; dz <= 1 && !covered; dz++)
                for (int dx = -1; dx <= 1 && !covered; dx++)
                {
                    covered = gen.PlanColumn(chunk.X + dx, chunk.Z + dz).Blocks.Any(b => b.Kind == BlockKind.Median && b.Footprint.Contains(probe));
                }

                bends++;
                Assert.True(covered, $"the median bending at {p} leaves a gap at {probe}");
            }
        }

        Assert.True(bends > 20, $"only {bends} bends checked");
    }

    [Test]
    public static void MediansBreakAtEveryJunction()
    {
        // A median never blocks a junction: it stops well short of every street's end (the crossing
        // street's half width, its sidewalk and 4 m more: at least 9.5 m for the narrowest lanes).
        var gen = new CityGenerator(Config, 2026);
        int medians = 0, lanes = 0;
        for (int cz = -8; cz <= 8; cz++)
        for (int cx = -8; cx <= 8; cx++)
        {
            var chunk = Config.ChunkRect(cx, cz);
            var ends = new List<Vector2>();
            foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
            foreach (var edge in gen.Roads.EdgesNear(chunk.Expand(64f), roadClass))
            {
                ends.Add(edge.Points[0]);
                ends.Add(edge.Points[^1]);
            }

            foreach (var b in gen.PlanColumn(cx, cz).Blocks)
            {
                if (b.Kind == BlockKind.Lane) lanes++;
                if (b.Kind != BlockKind.Median) continue;
                medians++;
                foreach (var end in ends)
                {
                    var local = b.Footprint.ToLocal(end);
                    var h = b.Footprint.HalfExtents;
                    float gap = new Vector2(MathF.Max(0f, MathF.Abs(local.X) - h.X), MathF.Max(0f, MathF.Abs(local.Y) - h.Y)).Length();
                    Assert.True(gap > 9.5f, $"a median at {b.Footprint.Center} comes within {gap:F1} m of the junction at {end}");
                }
            }
        }

        Assert.True(medians > 0, "no medians in the sample");
        Assert.True(lanes > 0, "no market lanes in the sample");
    }
}
