using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class DeterminismTests
{
    /// <summary>
    /// Golden value: if this changes, every existing seed produces a different city.
    /// Only update it on purpose, and treat it as a save-breaking change.
    /// </summary>
    [Test]
    public static void HashIsStableAcrossRuns()
    {
        Assert.Equal(0xE8597B73025F14D1UL, DeterministicHash.Hash(1234, 1, 2, 3), "DeterministicHash output changed");
    }

    [Test]
    public static void SameSeedGivesIdenticalColumns()
    {
        var a = new CityGenerator(WorldConfig.Default, 42);
        var b = new CityGenerator(WorldConfig.Default, 42);

        for (int cz = -3; cz <= 3; cz++)
        for (int cx = -3; cx <= 3; cx++)
        {
            var pa = a.PlanColumn(cx, cz);
            var pb = b.PlanColumn(cx, cz);
            Assert.True(pa.Blocks.SequenceEqual(pb.Blocks), $"column ({cx}, {cz}) differs between generators");
            Assert.Equal(pa.District, pb.District, $"district differs at ({cx}, {cz})");
        }
    }

    [Test]
    public static void DifferentSeedsGiveDifferentCities()
    {
        var a = new CityGenerator(WorldConfig.Default, 1);
        var b = new CityGenerator(WorldConfig.Default, 2);
        bool anyDifference = false;

        for (int cx = 0; cx < 8 && !anyDifference; cx++)
        {
            anyDifference = !a.PlanColumn(cx, 0).Blocks.SequenceEqual(b.PlanColumn(cx, 0).Blocks);
        }

        Assert.True(anyDifference, "seeds 1 and 2 generated identical columns");
    }

    [Test]
    public static void CacheDoesNotChangeResults()
    {
        var gen = new CityGenerator(WorldConfig.Default, 7);
        var first = gen.PlanColumn(5, -2).Blocks.ToList();

        // Push the column out of the cache, then regenerate it.
        for (int i = 0; i < 600; i++) gen.PlanColumn(1000 + i, 0);

        Assert.True(first.SequenceEqual(gen.PlanColumn(5, -2).Blocks), "regenerated column differs from the original");
    }
}

public static class LayoutTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    [Test]
    public static void BuildingsStayInsideTheirChunkAndDoNotOverlap()
    {
        var gen = new CityGenerator(Config, 99);

        for (int cz = -4; cz <= 4; cz++)
        for (int cx = -4; cx <= 4; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            var lotArea = new Rect2(Config.LotMargin, Config.LotMargin,
                    Config.ChunkSize - Config.LotMargin, Config.ChunkSize - Config.LotMargin)
                .Offset(cx * Config.ChunkSize, cz * Config.ChunkSize);

            for (int i = 0; i < plan.Buildings.Count; i++)
            {
                var f = plan.Buildings[i].Footprint;
                Assert.True(f.MinX >= lotArea.MinX && f.MaxX <= lotArea.MaxX && f.MinZ >= lotArea.MinZ && f.MaxZ <= lotArea.MaxZ,
                    $"building {f} leaves the lot area in column ({cx}, {cz})");

                for (int j = i + 1; j < plan.Buildings.Count; j++)
                {
                    Assert.True(!f.Overlaps(plan.Buildings[j].Footprint),
                        $"buildings overlap in column ({cx}, {cz}): {f} and {plan.Buildings[j].Footprint}");
                }
            }
        }
    }

    [Test]
    public static void BuildingHeightsSnapToFloorsAndStayUnderTheCeiling()
    {
        var gen = new CityGenerator(Config, 3);
        float ceiling = Config.BandTop(Config.MaxBand);

        for (int cx = -6; cx <= 6; cx++)
        {
            foreach (var b in gen.PlanColumn(cx, cx).Buildings)
            {
                Assert.True(b.Height > 0f && b.Height <= ceiling, $"height {b.Height} out of range");
                Assert.True(MathF.Abs(b.Height / Config.FloorHeight - MathF.Round(b.Height / Config.FloorHeight)) < 1e-4f,
                    $"height {b.Height} is not a whole number of floors");
            }
        }
    }

    [Test]
    public static void BandsReassembleTheWholeColumn()
    {
        var gen = new CityGenerator(Config, 11);

        for (int cx = 0; cx < 6; cx++)
        {
            var plan = gen.PlanColumn(cx, 2);
            float columnVolume = plan.Blocks.Where(b => b.Kind != BlockKind.Ramp).Sum(b => b.Bounds.Volume);
            int columnRamps = plan.Blocks.Count(b => b.Kind == BlockKind.Ramp);

            float bandVolume = 0f;
            int bandRamps = 0;
            for (int band = Config.MinBand; band <= Config.MaxBand; band++)
            {
                var chunk = gen.BuildChunk(new ChunkCoord(cx, band, 2));
                bandVolume += chunk.Blocks.Where(b => b.Kind != BlockKind.Ramp).Sum(b => b.Bounds.Volume);
                bandRamps += chunk.Blocks.Count(b => b.Kind == BlockKind.Ramp);

                foreach (var b in chunk.Blocks.Where(b => b.Kind != BlockKind.Ramp))
                {
                    Assert.True(b.Bounds.Min.Y >= Config.BandBottom(band) && b.Bounds.Max.Y <= Config.BandTop(band),
                        $"block {b.Bounds} escapes band {band}");
                }
            }

            Assert.True(MathF.Abs(columnVolume - bandVolume) < columnVolume * 1e-5f,
                $"band volumes ({bandVolume}) do not add up to the column ({columnVolume})");
            Assert.Equal(columnRamps, bandRamps, "every ramp should land in exactly one band");
        }
    }

    [Test]
    public static void HighwayDecksMeetAcrossChunkBoundaries()
    {
        var gen = new CityGenerator(Config, 5);
        int n = Config.HighwayEveryNChunks;

        // A highway runs on the boundary between rows n-1 and n: both sides must carry half a deck.
        var south = gen.PlanColumn(0, n).Blocks.Count(b => b.Kind == BlockKind.HighwayDeck);
        var north = gen.PlanColumn(0, n - 1).Blocks.Count(b => b.Kind == BlockKind.HighwayDeck);
        var neither = gen.PlanColumn(0, n + 1).Blocks.Count(b => b.Kind == BlockKind.HighwayDeck);

        Assert.True(south >= 1, "chunk on the north side of the boundary has no deck");
        Assert.True(north >= 1, "chunk on the south side of the boundary has no deck");
        Assert.Equal(0, neither, "chunk away from any highway boundary has a deck");
    }

    [Test]
    public static void TunnelAccessCutsAHoleOverItsRamp()
    {
        var gen = new CityGenerator(Config, 8);
        int checkedColumns = 0;

        for (int cx = 0; cx < 30; cx++)
        {
            var plan = gen.PlanColumn(cx, 0);
            var ramp = plan.Blocks.Where(b => b.Kind == BlockKind.Ramp).ToList();
            Assert.Equal(plan.HasTunnelAccess ? 1 : 0, ramp.Count, $"ramp count wrong in column {cx}");
            if (!plan.HasTunnelAccess) continue;

            checkedColumns++;
            var hole = new Rect2(ramp[0].Bounds.Min.X, ramp[0].Bounds.Min.Z, ramp[0].Bounds.Max.X, ramp[0].Bounds.Max.Z);
            foreach (var slab in plan.Blocks.Where(b => b.Kind is BlockKind.Road or BlockKind.Sidewalk))
            {
                var top = new Rect2(slab.Bounds.Min.X, slab.Bounds.Min.Z, slab.Bounds.Max.X, slab.Bounds.Max.Z);
                Assert.True(!top.Overlaps(hole), $"street slab {top} covers the tunnel ramp in column {cx}");
            }
        }

        Assert.True(checkedColumns > 0, "no column in the sample had tunnel access; widen the sample");
    }

    [Test]
    public static void DistrictMapProducesEveryDistrictType()
    {
        var districts = new DistrictMap(Config, 2026);
        var seen = new HashSet<DistrictType>();

        for (int z = -40; z <= 40; z++)
        for (int x = -40; x <= 40; x++)
        {
            seen.Add(districts.GetDistrict(x * 128f, z * 128f));
        }

        Assert.Equal(Enum.GetValues<DistrictType>().Length, seen.Count, "some district types never appear");
    }

    [Test]
    public static void RectSubtractCoversEverythingButTheHole()
    {
        var outer = new Rect2(0, 0, 10, 10);
        var hole = new Rect2(0, 3, 4, 7);
        var pieces = outer.Subtract(hole).ToList();

        float area = pieces.Sum(p => p.Width * p.Depth);
        Assert.True(MathF.Abs(area - (100f - 16f)) < 1e-4f, $"pieces cover {area} m², expected 84");
        Assert.True(pieces.All(p => !p.Overlaps(hole)), "a piece overlaps the hole");
    }
}
