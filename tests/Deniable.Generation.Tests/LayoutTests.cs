using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class LayoutTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    private static List<BuildingMass> BuildingsIn(CityGenerator gen, int from, int to) =>
        Enumerable.Range(from, to - from + 1)
            .SelectMany(x => Enumerable.Range(from, to - from + 1).Select(z => gen.PlanColumn(x, z)))
            .SelectMany(p => p.Buildings)
            .ToList();

    [Test]
    public static void BuildingsNeverOverlapEvenAcrossChunkBorders()
    {
        foreach (ulong seed in new ulong[] { 99, 2026 })
        {
            // Density by ground covered, not count: warehouse districts have few, big buildings.
            var buildings = BuildingsIn(new CityGenerator(Config, seed), -3, 3);
            float covered = buildings.Sum(b => 4f * b.Footprint.HalfExtents.X * b.Footprint.HalfExtents.Y) / (49f * Config.ChunkSize * Config.ChunkSize);
            Assert.True(buildings.Count > 60 && covered > 0.08f, $"only {buildings.Count} buildings covering {covered:P0} of a 7x7 chunk area");

            for (int i = 0; i < buildings.Count; i++)
            for (int j = i + 1; j < buildings.Count; j++)
            {
                Assert.True(!buildings[i].Footprint.Overlaps(buildings[j].Footprint),
                    $"seed {seed}: buildings overlap at {buildings[i].Footprint.Center} and {buildings[j].Footprint.Center}");
            }
        }
    }

    [Test]
    public static void BuildingsBelongToTheChunkHoldingTheirCenter()
    {
        var gen = new CityGenerator(Config, 99);
        for (int cz = -2; cz <= 2; cz++)
        for (int cx = -2; cx <= 2; cx++)
        {
            var chunk = Config.ChunkRect(cx, cz);
            foreach (var b in gen.PlanColumn(cx, cz).Buildings)
            {
                Assert.True(chunk.Contains(b.Footprint.Center), $"building at {b.Footprint.Center} is planned by column ({cx}, {cz})");
            }
        }
    }

    [Test]
    public static void BuildingsStayOffStreetsAndOutOfHighwayCorridors()
    {
        var gen = new CityGenerator(Config, 31);

        foreach (var b in BuildingsIn(gen, -3, 3))
        {
            var near = b.Footprint.Bounds().Expand(30f);
            foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial, RoadClass.Highway })
            {
                foreach (var s in gen.Roads.EdgesNear(near, roadClass).SelectMany(e => e.Segments))
                {
                    float clearance = s.Width * 0.5f + (roadClass == RoadClass.Highway ? 4f : 0f);
                    Assert.True(!b.Footprint.IntersectsSegment(s.A, s.B, clearance),
                        $"building at {b.Footprint.Center} stands on a {roadClass} road");
                }
            }
        }
    }

    [Test]
    public static void EveryRoadPieceIsBuiltByExactlyOneChunk()
    {
        var gen = new CityGenerator(Config, 5);
        var owned = new Dictionary<ulong, int>();

        for (int cz = -6; cz <= 6; cz++)
        for (int cx = -6; cx <= 6; cx++)
        {
            foreach (var s in gen.PlanColumn(cx, cz).Roads) owned[s.Id] = owned.GetValueOrDefault(s.Id) + 1;
        }

        Assert.True(owned.Values.All(n => n == 1), "a road piece was built by more than one chunk");

        // Every piece whose midpoint lies in the inner area must be accounted for.
        var inner = new Rect2(-4 * Config.ChunkSize, -4 * Config.ChunkSize, 4 * Config.ChunkSize, 4 * Config.ChunkSize);
        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial, RoadClass.Highway })
        {
            foreach (var s in gen.Roads.EdgesNear(inner, roadClass).SelectMany(e => e.Segments))
            {
                if (inner.Contains(s.Midpoint)) Assert.True(owned.ContainsKey(s.Id), $"{roadClass} piece at {s.Midpoint} was never built");
            }
        }
    }

    [Test]
    public static void StreetsRunInManyDirections()
    {
        var gen = new CityGenerator(Config, 12);
        var area = new Rect2(-640f, -640f, 640f, 640f);
        var headings = gen.Roads.EdgesNear(area, RoadClass.Local)
            .SelectMany(e => e.Segments)
            .Select(s => (int)MathF.Round(Heading(s) / 5f))
            .ToHashSet();

        Assert.True(headings.Count >= 24, $"local streets only use {headings.Count} of 36 five-degree headings");
    }

    [Test]
    public static void CorporateStreetsAreMoreGridLikeThanTheSlag()
    {
        var gen = new CityGenerator(Config, 2026);
        var area = new Rect2(-2000f, -2000f, 2000f, 2000f);
        var deviation = new Dictionary<DistrictType, List<float>>();

        foreach (var edge in gen.Roads.EdgesNear(area, RoadClass.Local))
        {
            if (!deviation.TryGetValue(edge.District, out var list)) deviation[edge.District] = list = new List<float>();
            foreach (var s in edge.Segments)
            {
                float h = Heading(s) % 90f;
                list.Add(MathF.Min(h, 90f - h)); // degrees off the nearest grid axis
            }
        }

        Assert.True(deviation.ContainsKey(DistrictType.CorpCore) && deviation.ContainsKey(DistrictType.Slag),
            "sample area lacks a corp core or the Slag; widen it");
        float corp = deviation[DistrictType.CorpCore].Average(), slag = deviation[DistrictType.Slag].Average();
        Assert.True(corp + 4f < slag, $"corp streets average {corp:F1}° off-grid, the Slag {slag:F1}°");
    }

    [Test]
    public static void LotSizesVary()
    {
        var sizes = BuildingsIn(new CityGenerator(Config, 8), -3, 3)
            .Select(b => ((int)(b.Footprint.HalfExtents.X * 2f), (int)(b.Footprint.HalfExtents.Y * 2f)))
            .ToHashSet();
        Assert.True(sizes.Count >= 40, $"only {sizes.Count} distinct footprint sizes");
    }

    [Test]
    public static void BuildingHeightsSnapToFloorsAndStayUnderTheCeiling()
    {
        float ceiling = Config.BandTop(Config.MaxBand);
        foreach (var b in BuildingsIn(new CityGenerator(Config, 3), -2, 2))
        {
            Assert.True(b.Height > 0f && b.Roof <= ceiling, $"building of height {b.Height} on {b.BaseHigh} pokes above {ceiling}");

            // Sheds (sawtooth roofs), ruins (broken walls) and shanties have no floors to line up.
            if (b.Form is BuildingForm.Shed or BuildingForm.Ruin or BuildingForm.Shanty) continue;
            Assert.True(MathF.Abs(b.Height / Config.FloorHeight - MathF.Round(b.Height / Config.FloorHeight)) < 1e-4f,
                $"{b.Form} height {b.Height} is not a whole number of floors");
        }
    }

    [Test]
    public static void BandsReassembleTheWholeColumn()
    {
        var gen = new CityGenerator(Config, 11);

        for (int cx = 0; cx < 6; cx++)
        {
            var plan = gen.PlanColumn(cx, 2);
            float columnVolume = plan.Blocks.Sum(b => b.Bounds.Volume);

            float bandVolume = 0f;
            for (int band = Config.MinBand; band <= Config.MaxBand; band++)
            {
                var chunk = gen.BuildChunk(new ChunkCoord(cx, band, 2));
                bandVolume += chunk.Blocks.Sum(b => b.Bounds.Volume);

                // Wedges are kept whole in the band holding their base; everything else is cut to the band.
                foreach (var b in chunk.Blocks.Where(b => b.Rise == RampRise.None))
                {
                    Assert.True(b.Bounds.Min.Y >= Config.BandBottom(band) && b.Bounds.Max.Y <= Config.BandTop(band),
                        $"block {b.Bounds} escapes band {band}");
                }
            }

            Assert.True(MathF.Abs(columnVolume - bandVolume) < columnVolume * 1e-5f,
                $"band volumes ({bandVolume}) do not add up to the column ({columnVolume})");

            int bandTriangles = Enumerable.Range(Config.MinBand, Config.MaxBand - Config.MinBand + 1)
                .Sum(band => gen.BuildChunk(new ChunkCoord(cx, band, 2)).Ground.TriangleCount);
            Assert.Equal(plan.Ground.TriangleCount, bandTriangles, "ground triangles lost or doubled between bands");
        }
    }

    [Test]
    public static void SpawnPointIsOnAStreetAndInTheOpen()
    {
        foreach (ulong seed in new ulong[] { 1, 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            var spawn = gen.FindSpawnPoint();
            var p = new Vector2(spawn.X, spawn.Z);
            var near = Rect2.Around(p, p, 40f);

            bool onStreet = gen.Roads.EdgesNear(near, RoadClass.Local).Concat(gen.Roads.EdgesNear(near, RoadClass.Arterial))
                .SelectMany(e => e.Segments)
                .Any(s => GeometryMath.DistanceToSegment(p, s.A, s.B) < s.Width * 0.5f);
            Assert.True(onStreet, $"seed {seed}: spawn {p} is not on a street");
            Assert.True(MathF.Abs(spawn.Y - 1f - gen.Terrain.SurfaceAt(p.X, p.Y)) < 0.6f + 4f,
                $"seed {seed}: spawn height {spawn.Y} is far from the ground at {gen.Terrain.SurfaceAt(p.X, p.Y)}");

            int cx = (int)MathF.Floor(p.X / Config.ChunkSize), cz = (int)MathF.Floor(p.Y / Config.ChunkSize);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                foreach (var block in gen.PlanColumn(cx + dx, cz + dz).Blocks)
                {
                    if (block.Kind is BlockKind.Building or BlockKind.HighwayPillar)
                    {
                        Assert.True(!block.Footprint.Contains(p), $"seed {seed}: spawn {p} is inside a {block.Kind}");
                    }
                }
            }
        }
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

    private static float Heading(RoadSegment s)
    {
        float degrees = MathF.Atan2(s.B.Y - s.A.Y, s.B.X - s.A.X) * 180f / MathF.PI;
        return ((degrees % 180f) + 180f) % 180f; // a street has no direction: 0-180
    }
}
