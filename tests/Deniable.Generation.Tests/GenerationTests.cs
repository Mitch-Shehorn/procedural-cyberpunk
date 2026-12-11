using System.Numerics;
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
    public static void GenerationOrderDoesNotMatter()
    {
        // Columns planned in opposite orders (so caches warm up differently) must still match.
        var forward = new CityGenerator(WorldConfig.Default, 77);
        var backward = new CityGenerator(WorldConfig.Default, 77);
        var coords = Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(z => (x, z))).ToList();

        var first = coords.ToDictionary(c => c, c => forward.PlanColumn(c.x, c.z));
        coords.Reverse();
        foreach (var c in coords)
        {
            Assert.True(first[c].Blocks.SequenceEqual(backward.PlanColumn(c.x, c.z).Blocks), $"column {c} depends on generation order");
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
        // One generator plans the column cold; the other has filled its caches (columns, streets,
        // lot blocks, lot verdicts, entrance regions) elsewhere and around it first.
        var cold = new CityGenerator(WorldConfig.Default, 7).PlanColumn(5, -2).Blocks;

        var warm = new CityGenerator(WorldConfig.Default, 7);
        for (int i = 0; i < 40; i++) warm.PlanColumn(400 + i, -3);
        for (int cz = -4; cz <= 0; cz++)
        for (int cx = 3; cx <= 7; cx++)
        {
            if ((cx, cz) != (5, -2)) warm.PlanColumn(cx, cz);
        }

        Assert.True(cold.SequenceEqual(warm.PlanColumn(5, -2).Blocks), "a column differs depending on what was cached before it");
    }

    [Test]
    public static void BoundedCacheKeepsWhatWasUsedRecently()
    {
        var cache = new BoundedCache<int, int>(capacity: 8); // two generations of 4
        for (int k = 0; k < 4; k++) cache.Set(k, k * 10);

        // Touch 0 so it stays, then add enough to retire the first generation twice over.
        for (int k = 4; k < 8; k++) cache.Set(k, k * 10);
        Assert.True(cache.TryGetValue(0, out int zero) && zero == 0, "a recently used entry was dropped");
        for (int k = 8; k < 11; k++) cache.Set(k, k * 10);

        Assert.True(cache.TryGetValue(0, out _), "an entry used in the previous generation was dropped");
        Assert.True(!cache.TryGetValue(1, out _), "an entry nobody used should age out");
        Assert.True(cache.Count <= 8, $"cache holds {cache.Count} entries, more than its capacity");
    }
}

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

public static class TerrainTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    [Test]
    public static void GroundFollowsTheNaturalSurfaceJustUnderThePaving()
    {
        // Every ground point within a centimeter of the natural surface lowered by GroundDrop,
        // and never below the lowlands.
        var gen = new CityGenerator(Config, 1337);
        int points = 0;
        for (int cz = -2; cz <= 2; cz++)
        for (int cx = -2; cx <= 2; cx++)
        {
            var ground = gen.PlanColumn(cx, cz).Ground;
            Assert.True(ground.TriangleCount >= 2, $"column ({cx}, {cz}) has no ground");
            for (int k = 0; k < ground.Positions.Length; k += 3)
            {
                var a = ground.Positions[k];
                var b = ground.Positions[k + 1];
                var c = ground.Positions[k + 2];
                var mid = (a + b + c) / 3f;
                float surface = gen.Terrain.SurfaceAt(mid.X, mid.Z);
                Assert.True(MathF.Abs(mid.Y - surface) < 0.01f, $"ground at {mid} strays {mid.Y - surface:F3} m from the surface");
                Assert.True(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) >= -TerrainMap.GroundDrop - 1e-3f, $"ground near {mid} sinks below the lowlands");
                points++;
            }
        }

        Assert.True(points > 500, "too few ground triangles checked");
    }

    [Test]
    public static void TheCityHasRealHills()
    {
        var heightfield = new Heightfield(Config, 2026);
        var levels = new HashSet<float>();
        for (int z = -3000; z <= 3000; z += 50)
        for (int x = -3000; x <= 3000; x += 50)
        {
            levels.Add(MathF.Floor(heightfield.Height(x, z) / 4f) * 4f);
        }

        Assert.True(levels.Contains(0f), "no lowlands at street level");
        Assert.True(levels.Max() >= 32f, $"highest ground is only {levels.Max()} m");
        Assert.True(levels.Count >= 8, $"only {levels.Count} four-meter bands of height");
    }

    [Test]
    public static void GroundNeverRisesThroughAStreet()
    {
        var gen = new CityGenerator(Config, 2026);
        var area = new Rect2(-600f, -600f, 600f, 600f);
        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        {
            foreach (var s in gen.Roads.EdgesNear(area, roadClass).SelectMany(e => e.Segments))
            {
                for (float t = 0f; t <= 1f; t += 0.25f)
                {
                    var p = Vector2.Lerp(s.A, s.B, t);
                    float road = gen.Roads.StreetHeight(p);
                    float ground = gen.Terrain.SurfaceAt(p.X, p.Y);
                    Assert.True(ground <= road - 0.04f, $"ground at {ground} rises through a {roadClass} street at {road} ({p})");
                }
            }
        }
    }

    [Test]
    public static void CrossingStreetsMeetAtTheSameHeight()
    {
        var gen = new CityGenerator(Config, 2026);
        var area = new Rect2(-800f, -800f, 800f, 800f);
        var locals = gen.Roads.EdgesNear(area, RoadClass.Local).SelectMany(e => e.Segments).ToList();
        var arterials = gen.Roads.EdgesNear(area, RoadClass.Arterial).SelectMany(e => e.Segments).ToList();
        int crossings = 0;
        float worst = 0f;

        foreach (var a in arterials)
        foreach (var l in locals)
        {
            if (!a.Bounds.Overlaps(l.Bounds) || !TryCross(a, l, out float ta, out float tl)) continue;

            crossings++;
            float ha = a.YA + (a.YB - a.YA) * ta, hl = l.YA + (l.YB - l.YA) * tl;
            worst = MathF.Max(worst, MathF.Abs(ha - hl));
        }

        Assert.True(crossings > 10, $"only {crossings} street crossings in the sample");
        Assert.True(worst < 0.25f, $"crossing streets differ by up to {worst:F2} m where they meet");

        static bool TryCross(RoadSegment p, RoadSegment q, out float tp, out float tq)
        {
            var r = p.B - p.A;
            var d = q.B - q.A;
            float denominator = r.X * d.Y - r.Y * d.X;
            tp = tq = 0f;
            if (MathF.Abs(denominator) < 1e-6f) return false;

            var w = q.A - p.A;
            tp = (w.X * d.Y - w.Y * d.X) / denominator;
            tq = (w.X * r.Y - w.Y * r.X) / denominator;
            return tp is >= 0f and <= 1f && tq is >= 0f and <= 1f;
        }
    }

    [Test]
    public static void OverlappingStreetSurfacesMeetFlush() => AssertOverlapsFlush(BlockKind.Road, 3, minChecks: 200);

    [Test]
    public static void OverlappingHighwayDecksMeetFlush() => AssertOverlapsFlush(BlockKind.HighwayDeck, 14, minChecks: 50);

    /// <summary>
    /// Wherever two paved tops of one kind overlap, they must be at (nearly) the same height,
    /// or a step shows where roads cross or meet.
    /// </summary>
    private static void AssertOverlapsFlush(BlockKind kind, int radius, int minChecks)
    {
        var gen = new CityGenerator(Config, 2026);
        var paved = new List<Block>();
        for (int cz = -radius; cz <= radius; cz++)
        for (int cx = -radius; cx <= radius; cx++)
        {
            paved.AddRange(gen.PlanColumn(cx, cz).Blocks.Where(b => b.Kind == kind && b.Rise == RampRise.PerCorner));
        }

        float worst = 0f;
        int checks = 0;
        for (int i = 0; i < paved.Count; i++)
        {
            var a = paved[i];
            var fa = a.Footprint;
            for (int j = i + 1; j < paved.Count; j++)
            {
                var b = paved[j];
                if (!fa.Overlaps(b.Footprint)) continue;

                // Sample points inside both tops.
                for (float u = -0.8f; u <= 0.81f; u += 0.4f)
                for (float v = -0.8f; v <= 0.81f; v += 0.4f)
                {
                    var p = fa.ToWorld(new Vector2(u * fa.HalfExtents.X, v * fa.HalfExtents.Y));
                    if (!b.Footprint.Contains(p)) continue;

                    checks++;
                    worst = MathF.Max(worst, MathF.Abs(TopHeight(a, p) - TopHeight(b, p)));
                }
            }
        }

        Assert.True(checks > minChecks, $"only {checks} overlapping {kind} samples");
        Assert.True(worst < 0.1f, $"overlapping {kind} surfaces differ by up to {worst:F2} m");
    }

    /// <summary>Height of a block's top at a point, on the same two-triangle split the mesh uses: (0, 1, 2) and (0, 2, 3).</summary>
    private static float TopHeight(Block block, Vector2 point)
    {
        var c = block.Footprint.Corners();
        var p3 = new Vector3[4];
        for (int k = 0; k < 4; k++) p3[k] = new Vector3(c[k].X, block.TopAt(k), c[k].Y);

        foreach (var (a, b, d) in new[] { (0, 1, 2), (0, 2, 3) })
        {
            if (Barycentric(point, c[a], c[b], c[d], out float wa, out float wb, out float wd))
            {
                return wa * p3[a].Y + wb * p3[b].Y + wd * p3[d].Y;
            }
        }

        return float.NaN;

        static bool Barycentric(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out float wa, out float wb, out float wc)
        {
            float det = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            wa = ((b.Y - c.Y) * (p.X - c.X) + (c.X - b.X) * (p.Y - c.Y)) / det;
            wb = ((c.Y - a.Y) * (p.X - c.X) + (a.X - c.X) * (p.Y - c.Y)) / det;
            wc = 1f - wa - wb;
            return wa >= -1e-4f && wb >= -1e-4f && wc >= -1e-4f;
        }
    }

    [Test]
    public static void StreetSlabsReachTheGroundBeneathThem()
    {
        var gen = new CityGenerator(Config, 2026);
        int samples = 0;
        for (int cz = -5; cz <= 5; cz++)
        for (int cx = -5; cx <= 5; cx++)
        {
            foreach (var s in gen.PlanColumn(cx, cz).Roads.Where(r => r.Class != RoadClass.Highway))
            {
                var direction = Vector2.Normalize(s.B - s.A);
                var side = GeometryMath.Perpendicular(direction) * (s.Width * 0.5f + Config.StreetSetback - 0.1f);
                foreach (float t in new[] { 0.1f, 0.5f, 0.9f })
                foreach (var offset in new[] { side, -side, Vector2.Zero })
                {
                    var p = Vector2.Lerp(s.A, s.B, t) + offset;
                    float underside = gen.Roads.StreetHeight(p) - 5f;
                    float ground = gen.Terrain.SurfaceAt(p.X, p.Y);
                    samples++;
                    Assert.True(ground >= underside - 1e-3f,
                        $"gap of {underside - ground:F2} m under a street slab at {p} (street {s.YA:F1}-{s.YB:F1}, ground {ground:F1})");
                }
            }
        }

        Assert.True(samples > 100, "too few street samples");
    }

    [Test]
    public static void StreetsClimbAtWalkableGrades()
    {
        var gen = new CityGenerator(Config, 2026);
        var area = new Rect2(-1500f, -1500f, 1500f, 1500f);
        var grades = gen.Roads.EdgesNear(area, RoadClass.Local).Concat(gen.Roads.EdgesNear(area, RoadClass.Arterial))
            .SelectMany(e => e.Segments)
            .Select(s => MathF.Abs(s.YB - s.YA) / MathF.Max(s.Length, 0.01f))
            .ToList();

        float steep = grades.Count(g => g > 0.3f) / (float)grades.Count;
        Assert.True(grades.Any(g => g > 0.02f), "no street climbs at all");
        Assert.True(steep < 0.02f, $"{steep:P1} of street pieces are steeper than 30%");
        Assert.True(grades.Max() < 0.9f, $"steepest street piece climbs {grades.Max():P0} (the player can't walk up 42°)");
    }

    [Test]
    public static void HighwaysAndArterialsNeverDeadEnd()
    {
        var gen = new CityGenerator(Config, 2026);
        foreach (var roadClass in new[] { RoadClass.Highway, RoadClass.Arterial })
        {
            float cell = roadClass == RoadClass.Highway ? Config.HighwayCellSize : Config.ArterialCellSize;
            var outer = new Rect2(-8 * cell, -8 * cell, 8 * cell, 8 * cell);
            var inner = outer.Shrink(3 * cell);

            var ends = new Dictionary<(int, int), int>();
            foreach (var edge in gen.Roads.EdgesNear(outer, roadClass))
            {
                foreach (var p in new[] { edge.Points[0], edge.Points[^1] })
                {
                    var key = ((int)MathF.Round(p.X * 10f), (int)MathF.Round(p.Y * 10f));
                    ends[key] = ends.GetValueOrDefault(key) + 1;
                }
            }

            foreach (var ((x, z), count) in ends)
            {
                var p = new Vector2(x / 10f, z / 10f);
                if (inner.Contains(p)) Assert.True(count >= 2, $"a {roadClass} dead-ends at {p}");
            }
        }
    }

    [Test]
    public static void HighwayDecksClearTheGround()
    {
        var gen = new CityGenerator(Config, 2026);
        var area = new Rect2(-3000f, -3000f, 3000f, 3000f);
        foreach (var s in gen.Roads.EdgesNear(area, RoadClass.Highway).SelectMany(e => e.Segments))
        {
            for (float t = 0f; t <= 1f; t += 0.25f)
            {
                var p = Vector2.Lerp(s.A, s.B, t);
                float deck = s.YA + (s.YB - s.YA) * t;
                float ground = gen.Terrain.SurfaceAt(p.X, p.Y);
                Assert.True(deck - ground >= 8f, $"highway deck at {deck} is only {deck - ground:F1} m above the ground at {p}");
            }
        }
    }

    [Test]
    public static void BuildingsStandOnTheGround()
    {
        // A building stands on the highest ground under it and its walls reach below the lowest
        // ground along its edges (the ground under it is left out, so a gap would show).
        var gen = new CityGenerator(Config, 1337);
        int total = 0;
        for (int cz = -4; cz <= 4; cz++)
        for (int cx = -4; cx <= 4; cx++)
        {
            foreach (var b in gen.PlanColumn(cx, cz).Buildings)
            {
                // Only the part solid at ground level has walls down to the ground (a shanty has none).
                if (b.Base is not { } solid) continue;
                total++;
                var c = solid.Corners();
                for (int k = 0; k < 4; k++)
                for (float t = 0f; t < 1f; t += 0.125f)
                {
                    var p = Vector2.Lerp(c[k], c[(k + 1) % 4], t);
                    float ground = gen.Terrain.SurfaceAt(p);
                    Assert.True(b.BaseLow <= ground - 0.3f, $"building {b.Id}'s walls stop at {b.BaseLow}, above the ground at {p} ({ground})");
                    Assert.True(ground <= b.BaseHigh + 0.05f, $"ground at {p} rises above building {b.Id}'s ground floor");
                }
            }
        }

        Assert.True(total > 0, "no buildings in the sample");
    }

    [Test]
    public static void GroundIsWalkableEverywhere()
    {
        // No pit or ledge in the open ground: every triangle is a slope the player can walk up.
        var gen = new CityGenerator(Config, 1337);
        float steepest = 0f;
        for (int cz = -6; cz <= 6; cz++)
        for (int cx = -6; cx <= 6; cx++)
        {
            var g = gen.PlanColumn(cx, cz).Ground;
            for (int k = 0; k < g.Positions.Length; k += 3)
            {
                var n = Vector3.Normalize(Vector3.Cross(g.Positions[k + 1] - g.Positions[k], g.Positions[k + 2] - g.Positions[k]));
                steepest = MathF.Max(steepest, MathF.Acos(MathF.Abs(n.Y)) * 180f / MathF.PI);
            }
        }

        Assert.True(steepest < 35f, $"a ground triangle slopes {steepest:F0}°");
        Assert.True(steepest > 5f, "the ground is flat everywhere: no hills in the sample");
    }

    [Test]
    public static void GroundMeetsAcrossChunkBorders()
    {
        // Along every border between two columns, wherever both have ground, it is at the same height.
        var gen = new CityGenerator(Config, 1337);
        int compared = 0;
        for (int cz = -3; cz <= 3; cz++)
        for (int cx = -3; cx < 3; cx++)
        {
            var west = new GroundProbe(gen.PlanColumn(cx, cz).Ground);
            var east = new GroundProbe(gen.PlanColumn(cx + 1, cz).Ground);
            var southWest = new GroundProbe(gen.PlanColumn(cz, cx).Ground);
            var northEast = new GroundProbe(gen.PlanColumn(cz, cx + 1).Ground);
            float border = (cx + 1) * Config.ChunkSize;
            for (float t = 0.13f; t < Config.ChunkSize; t += 0.5f)
            {
                compared += Compare(west, east, new Vector2(border, cz * Config.ChunkSize + t));
                compared += Compare(southWest, northEast, new Vector2(cz * Config.ChunkSize + t, border));
            }
        }

        Assert.True(compared > 1000, $"only {compared} border points compared");

        static int Compare(GroundProbe a, GroundProbe b, Vector2 p)
        {
            if (a.HeightAt(p) is not { } ha || b.HeightAt(p) is not { } hb) return 0;
            Assert.True(MathF.Abs(ha - hb) < 1e-3f, $"the ground steps {hb - ha:F4} m across the chunk border at {p}");
            return 1;
        }
    }

    [Test]
    public static void WhatIsDugIntoTheGroundIsWalled()
    {
        // Parking lots and stairwell pits are cut out of the ground; a retaining wall rings every
        // cut, reaching above the ground outside it, and no ground is left inside.
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            int cuts = 0, tall = 0;
            for (int cz = -8; cz <= 8; cz++)
            for (int cx = -8; cx <= 8; cx++)
            {
                var plan = gen.PlanColumn(cx, cz);
                var walls = new List<Block>();
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    walls.AddRange(gen.PlanColumn(cx + dx, cz + dz).Blocks.Where(b => b.Kind == BlockKind.RetainingWall));
                }

                var holes = plan.Parking.Select(s => s.Lot).ToList();
                foreach (var hole in holes)
                {
                    cuts++;
                    var c = hole.Corners();
                    for (int k = 0; k < 4; k++)
                    for (float t = 0.05f; t < 1f; t += 0.1f)
                    {
                        var edge = Vector2.Lerp(c[k], c[(k + 1) % 4], t);
                        var inside = edge + Vector2.Normalize(hole.Center - edge) * 0.1f;
                        float ground = gen.Terrain.SurfaceAt(edge);
                        var wall = walls.Where(w => w.Footprint.Contains(inside)).ToList();
                        Assert.True(wall.Count > 0, $"seed {seed}: no retaining wall at {edge} around the parking at {hole.Center}");
                        float top = wall.Max(w => WallTopAt(w, inside));
                        Assert.True(top >= ground + 0.03f, $"seed {seed}: the wall at {edge} stops {ground - top:F2} m short of the ground");
                        if (top - ground > 0.9f) tall++;
                    }
                }

                // No ground left inside a cut (whichever column it falls in).
                var probe = new GroundProbe(plan.Ground);
                foreach (var hole in holes)
                {
                    var inner = hole.Shrink(0.05f);
                    for (float u = -0.9f; u <= 0.9f; u += 0.3f)
                    for (float v = -0.9f; v <= 0.9f; v += 0.3f)
                    {
                        var p = inner.ToWorld(new Vector2(u * inner.HalfExtents.X, v * inner.HalfExtents.Y));
                        if (!Config.ChunkRect(cx, cz).Contains(p)) continue;
                        Assert.True(probe.HeightAt(p) is null, $"seed {seed}: ground left inside the parking at {hole.Center}");
                    }
                }
            }

            Assert.True(cuts >= 5, $"seed {seed}: only {cuts} parking sites to check");
            Assert.True(tall > 0, $"seed {seed}: no wall stands a parapet above the ground anywhere");
        }

        static float WallTopAt(Block wall, Vector2 p)
        {
            var local = wall.Footprint.ToLocal(p);
            var h = wall.Footprint.HalfExtents;
            float u = Math.Clamp((local.X + h.X) / (2f * h.X), 0f, 1f), v = Math.Clamp((local.Y + h.Y) / (2f * h.Y), 0f, 1f);
            // Corners (-x,-z), (+x,-z), (+x,+z), (-x,+z): close enough to the two-triangle top for a check.
            return (1 - u) * (1 - v) * wall.TopAt(0) + u * (1 - v) * wall.TopAt(1) + u * v * wall.TopAt(2) + (1 - u) * v * wall.TopAt(3);
        }
    }
}

/// <summary>Looks up the height of a ground mesh at a point (the highest triangle over it, if any).</summary>
internal sealed class GroundProbe
{
    private readonly Vector3[] _p;
    private readonly Dictionary<(int, int), List<int>> _buckets = new();

    public GroundProbe(params GroundMesh[] meshes)
    {
        _p = meshes.SelectMany(m => m.Positions).ToArray();
        for (int k = 0; k < _p.Length; k += 3)
        {
            float minX = MathF.Min(_p[k].X, MathF.Min(_p[k + 1].X, _p[k + 2].X)), maxX = MathF.Max(_p[k].X, MathF.Max(_p[k + 1].X, _p[k + 2].X));
            float minZ = MathF.Min(_p[k].Z, MathF.Min(_p[k + 1].Z, _p[k + 2].Z)), maxZ = MathF.Max(_p[k].Z, MathF.Max(_p[k + 1].Z, _p[k + 2].Z));
            for (int z = (int)MathF.Floor(minZ / 2f); z <= (int)MathF.Floor(maxZ / 2f); z++)
            for (int x = (int)MathF.Floor(minX / 2f); x <= (int)MathF.Floor(maxX / 2f); x++)
            {
                if (!_buckets.TryGetValue((x, z), out var list)) _buckets[(x, z)] = list = new List<int>();
                list.Add(k);
            }
        }
    }

    public float? HeightAt(Vector2 q)
    {
        if (!_buckets.TryGetValue(((int)MathF.Floor(q.X / 2f), (int)MathF.Floor(q.Y / 2f)), out var list)) return null;
        float? best = null;
        foreach (int k in list)
        {
            Vector2 a = new(_p[k].X, _p[k].Z), b = new(_p[k + 1].X, _p[k + 1].Z), c = new(_p[k + 2].X, _p[k + 2].Z);
            float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (MathF.Abs(det) < 1e-9f) continue;
            float wb = ((q.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (q.Y - a.Y)) / det;
            float wc = ((b.X - a.X) * (q.Y - a.Y) - (q.X - a.X) * (b.Y - a.Y)) / det;
            float wa = 1f - wb - wc;
            if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f) continue;
            float h = wa * _p[k].Y + wb * _p[k + 1].Y + wc * _p[k + 2].Y;
            if (best is null || h > best) best = h;
        }

        return best;
    }
}

public static class EntranceTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    private static List<(ColumnPlan Plan, Entrance Entrance)> EntrancesIn(CityGenerator gen, int cx, int cz, int radius) =>
        Enumerable.Range(cx - radius, 2 * radius + 1)
            .SelectMany(x => Enumerable.Range(cz - radius, 2 * radius + 1).Select(z => gen.PlanColumn(x, z)))
            .SelectMany(p => p.Entrances.Select(e => (p, e)))
            .ToList();

    [Test]
    public static void EntrancesShowUpAcrossTheCity()
    {
        var flat = EntrancesIn(new CityGenerator(Config, 2026), 0, 0, 10);
        Assert.True(flat.Count >= 10, $"only {flat.Count} entrances in 21x21 chunks");

        var hilly = EntrancesIn(new CityGenerator(Config, 1337), -6, 6, 10);
        Assert.True(hilly.Count >= 5, $"only {hilly.Count} entrances around the hilly spawn");
        Assert.True(flat.Concat(hilly).All(p => p.Entrance.Kind == EntranceKind.Stairwell), "hillside portals are no longer built");
    }

    [Test]
    public static void EachEntranceGetsExactlyOneDoor()
    {
        var gen = new CityGenerator(Config, 2026);
        int doors = 0, entrances = 0;
        for (int cz = -6; cz <= 6; cz++)
        for (int cx = -6; cx <= 6; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            doors += plan.Blocks.Count(b => b.Kind == BlockKind.EntranceDoor);
            entrances += plan.Entrances.Count;
        }

        Assert.True(entrances > 0, "no entrances in the sample");
        Assert.Equal(entrances, doors, "doors and entrances do not match one to one");
    }

    [Test]
    public static void StairwellPitsAreDugByEveryChunkTheyReach()
    {
        // Every column the pit reaches leaves its ground out there; the owner lays the pit floor.
        var gen = new CityGenerator(Config, 2026);
        int pits = 0;
        foreach (var (plan, e) in EntrancesIn(gen, 0, 0, 8))
        {
            pits++;
            foreach (var (i, j) in e.PitCells())
            {
                var rect = gen.Terrain.CellRect(i, j);
                foreach (var p in new[] { rect.Center, new Vector2(rect.MinX + 0.2f, rect.MinZ + 0.2f), new Vector2(rect.MaxX - 0.2f, rect.MaxZ - 0.2f) })
                {
                    var owner = ChunkCoord.FromWorld(p.X, 0f, p.Y, Config);
                    Assert.True(new GroundProbe(gen.PlanColumn(owner.X, owner.Z).Ground).HeightAt(p) is null,
                        $"ground left in the pit at {p}");
                }

                var floor = plan.Blocks.Where(b => b.Kind == BlockKind.Ground && b.Footprint.Contains(rect.Center)).ToList();
                Assert.Equal(1, floor.Count, $"pit cell ({i}, {j}) has {floor.Count} floors");
                Assert.True(MathF.Abs(floor[0].Bounds.Max.Y - e.FloorY) < 1e-3f, $"pit cell ({i}, {j}) floor is at {floor[0].Bounds.Max.Y}, not {e.FloorY}");
            }
        }

        Assert.True(pits > 0, "no stairwells in the sample");
    }

    [Test]
    public static void NothingIsBuiltInsideAnEntrance()
    {
        var gen = new CityGenerator(Config, 2026);
        var entrances = EntrancesIn(gen, 0, 0, 8).Select(p => p.Entrance).ToList();
        var blockers = new List<Block>();
        for (int cz = -9; cz <= 9; cz++)
        for (int cx = -9; cx <= 9; cx++)
        {
            // (A pit's own wall rings it outside its cells, so any wall inside them is someone else's.)
            blockers.AddRange(gen.PlanColumn(cx, cz).Blocks.Where(b => b.Kind is BlockKind.Building or BlockKind.HighwayPillar
                or BlockKind.GarageDeck or BlockKind.ParkingLot or BlockKind.RetainingWall));
        }

        foreach (var e in entrances)
        {
            foreach (var (i, j) in e.PitCells())
            {
                var box = new Obb2(gen.Terrain.CellRect(i, j).Center, new Vector2(Config.TerrainCellSize * 0.5f - 0.1f), 0f);
                var hit = blockers.FirstOrDefault(b => b.Footprint.Overlaps(box));
                Assert.True(hit == default, $"a {hit.Kind} stands in the {e.Kind} at cell ({i}, {j})");
            }
        }
    }

    [Test]
    public static void StairsRunFromStreetLevelDownToTheDoor()
    {
        var gen = new CityGenerator(Config, 2026);
        int checkedStairs = 0;
        foreach (var (plan, e) in EntrancesIn(gen, 0, 0, 8).Where(p => p.Entrance.Kind == EntranceKind.Stairwell))
        {
            var top = gen.Terrain.CellRect(e.Cell.I, e.Cell.J).Center;
            var stairs = plan.Blocks.Single(b => b.Kind == BlockKind.EntranceStairs && b.Footprint.Contains(top));
            Assert.True(MathF.Abs(stairs.Bounds.Max.Y - e.GroundY) < 1e-3f && MathF.Abs(stairs.Bounds.Min.Y - e.FloorY) < 1e-3f,
                "stairs do not run from the ground to the pit floor");

            // The stairs open onto the street side, level with the ground there.
            var before = e.Step(-1);
            Assert.True(gen.Terrain.IsPaved(before.I, before.J), "stairwell does not open toward a street");
            var face = (gen.Terrain.CellRect(before.I, before.J).Center + gen.Terrain.CellRect(e.Cell.I, e.Cell.J).Center) * 0.5f;
            float groundThere = gen.Terrain.SurfaceAt(face);
            Assert.True(e.GroundY >= groundThere - 1e-3f && e.GroundY - groundThere < 0.2f, $"stairs start {e.GroundY - groundThere:F2} m off the ground beside them");
            checkedStairs++;
        }

        Assert.True(checkedStairs > 0, "no stairwells in the sample");
    }

}

public static class GeometryTests
{
    [Test]
    public static void OrientedRectanglesOverlapOnlyWhenTheyShouldBe()
    {
        var a = new Obb2(Vector2.Zero, new Vector2(5f, 2f), 0f);
        var touching = new Obb2(new Vector2(10f, 0f), new Vector2(5f, 2f), 0f);
        var crossing = new Obb2(new Vector2(4f, 0f), new Vector2(5f, 1f), MathF.PI / 2f);
        var diagonalGap = new Obb2(new Vector2(6.5f, 4.5f), new Vector2(2f, 1f), MathF.PI / 4f);

        Assert.True(!a.Overlaps(touching), "rectangles that share an edge should not overlap");
        Assert.True(a.Overlaps(crossing) && crossing.Overlaps(a), "a crossing rectangle should overlap, both ways");
        Assert.True(!a.Overlaps(diagonalGap), "a rotated rectangle beyond the corner should not overlap");
    }

    [Test]
    public static void SegmentTestsRespectRotationAndInflation()
    {
        var box = new Obb2(Vector2.Zero, new Vector2(4f, 1f), MathF.PI / 4f);

        Assert.True(box.IntersectsSegment(new Vector2(-10f, -10f), new Vector2(10f, 10f), 0f), "segment along the box's axis");
        Assert.True(!box.IntersectsSegment(new Vector2(-10f, 3f), new Vector2(-3f, 10f), 0f), "segment well beside the box");
        Assert.True(box.IntersectsSegment(new Vector2(-1f, 2f), new Vector2(1f, 4f), 2f), "segment within the inflation margin");
    }

    [Test]
    public static void RoadEdgeSamplingWalksTheCenterline()
    {
        var edge = new RoadEdge(1, RoadClass.Local, 8f, DistrictType.Slag,
            new[] { new Vector2(0f, 0f), new Vector2(10f, 0f), new Vector2(10f, 10f) });

        Assert.True(MathF.Abs(edge.Length - 20f) < 1e-4f, $"length {edge.Length}, expected 20");
        var (point, tangent) = edge.Sample(15f);
        Assert.True(Vector2.Distance(point, new Vector2(10f, 5f)) < 1e-4f, $"point at 15 m is {point}");
        Assert.True(Vector2.Distance(tangent, new Vector2(0f, 1f)) < 1e-4f, $"tangent at 15 m is {tangent}");
    }
}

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

public static class StreetEndTests
{
    [Test]
    public static void StreetsMeetArterialsInsteadOfStoppingBesideThem()
    {
        // A street end shared with no other street is a dead end, unless it sits on an
        // arterial's centerline (a T junction). Dead ends must not stop inside or right
        // beside an arterial, and no street may cross an arterial and dead-end just beyond.
        var gen = new CityGenerator(WorldConfig.Default, 1337);
        var area = new Rect2(-900f, -900f, 900f, 900f);
        var locals = gen.Roads.EdgesNear(area.Expand(200f), RoadClass.Local);
        var arterials = gen.Roads.EdgesNear(area.Expand(200f), RoadClass.Arterial);
        var endCount = new Dictionary<Vector2, int>();
        foreach (var e in locals.Concat(arterials))
        {
            foreach (var p in new[] { e.Points[0], e.Points[^1] }) endCount[p] = endCount.GetValueOrDefault(p) + 1;
        }

        float CenterlineDistance(Vector2 p) => arterials.Where(a => a.Bounds.Expand(60f).Contains(p))
            .SelectMany(a => a.Segments.Select(s => GeometryMath.DistanceToSegment(p, s.A, s.B)))
            .DefaultIfEmpty(float.MaxValue).Min();
        float EdgeGap(Vector2 p) => arterials.Where(a => a.Bounds.Expand(60f).Contains(p))
            .SelectMany(a => a.Segments.Select(s => GeometryMath.DistanceToSegment(p, s.A, s.B) - a.Width * 0.5f))
            .DefaultIfEmpty(float.MaxValue).Min();

        int tees = 0;
        foreach (var e in locals.Where(e => area.Contains(e.Points[0])))
        {
            foreach (bool atEnd in new[] { false, true })
            {
                var end = atEnd ? e.Points[^1] : e.Points[0];
                if (endCount[end] > 1) continue;
                if (CenterlineDistance(end) < 0.05f)
                {
                    tees++;
                    continue;
                }

                Assert.True(EdgeGap(end) > 2f, $"street {e.Id} dead-ends {EdgeGap(end):F1} m from an arterial at {end}");

                // Walking back from the dead end, it must not have crossed an arterial within 40 m.
                var points = atEnd ? e.Points.Reverse().ToList() : e.Points.ToList();
                float walked = 0f;
                for (int k = 1; k < points.Count && walked < 40f; k++)
                {
                    walked += Vector2.Distance(points[k - 1], points[k]);
                    bool crosses = arterials.Any(a => a.Segments.Any(s => GeometryMath.SegmentCrossing(points[k - 1], points[k], s.A, s.B) is not null));
                    Assert.True(!crosses, $"street {e.Id} crosses an arterial and dead-ends {walked:F0} m later at {end}");
                }
            }
        }

        Assert.True(tees > 50, $"only {tees} streets meet an arterial in a T junction");
    }
}

public static class ParkingTests
{
    [Test]
    public static void ParkingIsSparseButPresent()
    {
        var gen = new CityGenerator(WorldConfig.Default, 1337);
        var sites = new List<ParkingSite>();
        int buildings = 0;
        for (int cz = -10; cz < 10; cz++)
        for (int cx = -10; cx < 10; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            sites.AddRange(plan.Parking);
            buildings += plan.Buildings.Count;
        }

        int garages = sites.Count(s => s.Kind == ParkingKind.Garage);
        int lots = sites.Count - garages;
        Assert.True(garages >= 3, $"only {garages} garages in 1.6 km²");
        Assert.True(lots >= 5, $"only {lots} surface lots in 1.6 km²");
        Assert.True(sites.Count < buildings * 0.05f, $"{sites.Count} parking sites against {buildings} buildings: not sparse");
    }

    [Test]
    public static void EveryGarageCanBeClimbedOnFoot()
    {
        // For every level: a ramp from that deck to the next, nothing in the way above it
        // (2 m of headroom), and deck to step onto at both of its ends.
        var gen = new CityGenerator(WorldConfig.Default, 2026);
        int checkedGarages = 0;
        for (int cz = -10; cz < 10; cz++)
        for (int cx = -10; cx < 10; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            foreach (var garage in plan.Parking.Where(s => s.Kind == ParkingKind.Garage))
            {
                checkedGarages++;
                var inside = plan.Blocks.Where(b => garage.Footprint.Contains(b.Footprint.Center)).ToList();
                for (int level = 0; level < garage.Levels; level++)
                {
                    float low = garage.DeckTop(level), high = garage.DeckTop(level + 1);
                    var ramp = inside.SingleOrDefault(b => b.Kind == BlockKind.GarageRamp && MathF.Abs(b.Bounds.Min.Y - low) < 1e-3f);
                    Assert.True(ramp.Kind == BlockKind.GarageRamp && MathF.Abs(ramp.Bounds.Max.Y - high) < 1e-3f,
                        $"garage {garage.Id}: no ramp from level {level} to {level + 1}");

                    var f = ramp.Footprint;
                    float sign = ramp.Rise == RampRise.TowardPositiveX ? 1f : -1f;
                    for (float t = 0f; t <= 1f; t += 0.1f)
                    {
                        var p = f.ToWorld(new Vector2(sign * f.HalfExtents.X * (2f * t - 1f), 0f));
                        float surface = low + (high - low) * t;
                        foreach (var b in inside)
                        {
                            if (b.Equals(ramp) || b.Kind == BlockKind.ParkingMarking || !b.Footprint.Contains(p)) continue;
                            bool inTheWay = b.Bounds.Min.Y < surface + 2f && b.Bounds.Max.Y > surface + 0.05f;
                            Assert.True(!inTheWay, $"garage {garage.Id}: a {b.Kind} blocks the ramp from level {level} at {p}");
                        }
                    }

                    bool DeckAt(Vector2 p, float top) => inside.Any(b => b.Kind == BlockKind.GarageDeck && b.Footprint.Contains(p) && MathF.Abs(b.Bounds.Max.Y - top) < 1e-3f);
                    var foot = f.ToWorld(new Vector2(-sign * (f.HalfExtents.X + 0.5f), 0f));
                    var head = f.ToWorld(new Vector2(sign * (f.HalfExtents.X + 0.5f), 0f));
                    Assert.True(DeckAt(foot, low), $"garage {garage.Id}: no deck at the foot of the ramp from level {level}");
                    Assert.True(DeckAt(head, high), $"garage {garage.Id}: no deck at the top of the ramp from level {level}");
                }
            }
        }

        Assert.True(checkedGarages >= 3, $"only {checkedGarages} garages to check");
    }
}

public static class SeedTests
{
    [Test]
    public static void TextSeedsAreStableAndForgiving()
    {
        // Golden value: if this changes, every typed seed now makes a different city.
        Assert.True(WorldSeeds.FromText("RAINCITY") == WorldSeeds.FromText("raincity"), "seeds should ignore case");
        Assert.True(WorldSeeds.FromText("RAINCITY") == WorldSeeds.FromText(" rain-city! "), "seeds should ignore anything but letters and digits");
        Assert.True(WorldSeeds.FromText("RAINCITY") != WorldSeeds.FromText("RAINCITY2"), "different seeds should differ");
        Assert.True(WorldSeeds.Normalize("abcdefghijklmnopqrstuvwxyz") == "ABCDEFGHIJKLMNOP", "seeds are cut to 16 characters");
        Assert.True(WorldSeeds.FromText("") == DeterministicHash.Mix(0xCBF29CE484222325UL), "empty text hashes to the FNV offset basis, mixed");
    }

    [Test]
    public static void NewPlayersStartOnLevelGround()
    {
        foreach (string text in new[] { WorldSeeds.Default, "SPRAWL", "A1B2C3D4" })
        {
            var gen = new CityGenerator(WorldConfig.Default, WorldSeeds.FromText(text));
            var spawn = gen.FindSpawnPoint();
            float low = float.MaxValue, high = float.MinValue;
            for (int dz = -32; dz <= 32; dz += 8)
            for (int dx = -32; dx <= 32; dx += 8)
            {
                float h = gen.Heightfield.Height(spawn.X + dx, spawn.Z + dz);
                low = MathF.Min(low, h);
                high = MathF.Max(high, h);
            }

            Assert.True(high - low < 1f, $"seed {text}: the ground around the start rises {high - low:F1} m");
        }
    }
}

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

public static class PlaceTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    private static IEnumerable<(ColumnPlan Plan, PlaceSite Place)> Places(CityGenerator gen, int radius)
    {
        for (int cz = -radius; cz < radius; cz++)
        for (int cx = -radius; cx < radius; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            foreach (var p in plan.Places) yield return (plan, p);
        }
    }

    [Test]
    public static void EveryDistrictHasItsPlaces()
    {
        var seen = new HashSet<(DistrictType, PlaceKind)>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var (_, p) in Places(gen, 16)) seen.Add((gen.Districts.GetDistrict(p.Lot.Center.X, p.Lot.Center.Y), p.Kind));
        }

        void Expect(DistrictType district, params PlaceKind[] kinds)
        {
            foreach (var kind in kinds) Assert.True(seen.Contains((district, kind)), $"no {kind} in {district}");
        }

        Expect(DistrictType.CorpCore, PlaceKind.Plaza, PlaceKind.ConstructionSite);
        Expect(DistrictType.Residential, PlaceKind.Plaza, PlaceKind.ConstructionSite, PlaceKind.Shrine, PlaceKind.Courtyard,
            PlaceKind.SportsCage, PlaceKind.Gardens);
        Expect(DistrictType.Market, PlaceKind.MarketHall, PlaceKind.Shrine, PlaceKind.Courtyard, PlaceKind.NightMarket);
        Expect(DistrictType.Industrial, PlaceKind.ContainerYard, PlaceKind.Junkyard, PlaceKind.Substation, PlaceKind.TruckDepot);
        Expect(DistrictType.Slag, PlaceKind.Junkyard, PlaceKind.Shrine, PlaceKind.Courtyard, PlaceKind.MarketHall, PlaceKind.Camp);
    }

    [Test]
    public static void EveryVariantAppears()
    {
        // Each version of a place kind turns up somewhere.
        var seen = new HashSet<(PlaceKind, byte)>();
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            foreach (var (_, p) in Places(new CityGenerator(Config, seed), 16)) seen.Add((p.Kind, p.Variant));
        }

        void Expect(PlaceKind kind, params byte[] variants)
        {
            foreach (byte v in variants) Assert.True(seen.Contains((kind, v)), $"no {kind} of variant {v}");
        }

        Expect(PlaceKind.Plaza, CityGenerator.MonumentPlaza, CityGenerator.FountainPlaza, CityGenerator.GrovePlaza, CityGenerator.ScreenPlaza);
        Expect(PlaceKind.MarketHall, CityGenerator.PitchedRoof, CityGenerator.SawtoothRoof, CityGenerator.LanternRoof);
        Expect(PlaceKind.ConstructionSite, CityGenerator.FrameStage, CityGenerator.PitStage);
        Expect(PlaceKind.Shrine, CityGenerator.GateShrine, CityGenerator.PagodaShrine, CityGenerator.StatueShrine, CityGenerator.ScrapShrine);
        Expect(PlaceKind.Courtyard, CityGenerator.TreeCourtyard, CityGenerator.AltarCourtyard, CityGenerator.HoopCourtyard, CityGenerator.NoodleCourtyard);
    }

    [Test]
    public static void ConstructionPitsCanBeLeft()
    {
        // A pit's stairs run from its floor up to the ground beside the street side, which has no parapet.
        int pits = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var (plan, p) in Places(gen, 16).Where(x => x.Place.Kind == PlaceKind.ConstructionSite && x.Place.Variant == CityGenerator.PitStage))
            {
                pits++;
                var stairs = plan.Blocks.Where(b => b.Kind == BlockKind.EntranceStairs && p.Hole!.Value.Contains(b.Footprint.Center)).ToList();
                Assert.True(stairs.Count == 1, $"pit at {p.Lot.Center}: {stairs.Count} flights");
                var f = stairs[0];
                Assert.True(MathF.Abs(f.Bounds.Min.Y - p.Floor) < 1e-3f, $"pit at {p.Lot.Center}: the stairs start {f.Bounds.Min.Y - p.Floor:F2} off the floor");
                float ground = gen.Terrain.SurfaceAt(f.Footprint.Center + p.Front * 1f);
                Assert.True(f.Bounds.Max.Y >= ground - 0.3f, $"pit at {p.Lot.Center}: the stairs stop {ground - f.Bounds.Max.Y:F2} short of the ground");
            }
        }

        Assert.True(pits >= 2, $"only {pits} pits to check");
    }

    [Test]
    public static void PlacesStayOnTheirLots()
    {
        // Everything a place adds stands inside its lot (cranes and monuments included), so it never
        // reaches into a neighbor's building or over a street.
        var gen = new CityGenerator(Config, 2026);
        int checkedPlaces = 0;
        foreach (var (plan, p) in Places(gen, 10))
        {
            checkedPlaces++;
            var lot = p.Lot.Shrink(-0.01f);
            foreach (var b in plan.Blocks.Where(b => p.Lot.Shrink(0.3f).Contains(b.Footprint.Center) && b.Kind is BlockKind.Monument or BlockKind.Crane
                         or BlockKind.Wreck or BlockKind.Stall or BlockKind.Skeleton or BlockKind.Paving or BlockKind.Machine or BlockKind.Roof or BlockKind.Tree))
            {
                foreach (var corner in b.Footprint.Corners())
                {
                    Assert.True(lot.Contains(corner), $"a {b.Kind} of the {p.Kind} at {p.Lot.Center} reaches out of its lot to {corner}");
                }
            }
        }

        Assert.True(checkedPlaces > 100, $"only {checkedPlaces} places");
    }

    [Test]
    public static void CourtyardsAreReachedThroughAPassage()
    {
        // Every courtyard's way in: a passage through the building in front of it (unless that building
        // stands on pilotis, open underneath), with nothing solid in it below its ceiling, and nothing
        // solid between the passage and the courtyard.
        var gen = new CityGenerator(Config, 1337);
        int courtyards = 0, passages = 0;
        foreach (var (plan, p) in Places(gen, 12).Where(x => x.Place.Kind == PlaceKind.Courtyard))
        {
            courtyards++;
            var around = new List<ColumnPlan>();
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++) around.Add(gen.PlanColumn(plan.ChunkX + dx, plan.ChunkZ + dz));

            var front = around.SelectMany(c => c.Buildings)
                .Where(b => b.Frontage && Vector2.Dot(b.Front, p.Front) > 0.9f && CityGenerator.PassageThrough(b).IntersectsSegment(p.Entry, p.Entry + p.Front * 6f, 0.5f))
                .ToList();
            Assert.True(front.Count == 1, $"courtyard at {p.Lot.Center}: {front.Count} buildings in front of it");
            var b = front[0];
            if (b.Form == BuildingForm.SlabOnPilotis) continue;

            Assert.True(b.Passage, $"courtyard at {p.Lot.Center}: the {b.Form} in front has no passage");
            passages++;
            var corridor = CityGenerator.PassageThrough(b).Shrink(0.05f);
            var back = b.Footprint.ToWorld(new Vector2(0f, Vector2.Dot(b.Footprint.AxisZ, -b.Front) > 0f ? b.Footprint.HalfExtents.Y : -b.Footprint.HalfExtents.Y));
            var link = Obb2.AlongSegment(back, p.Entry, CityGenerator.PassageHalfWidth - 0.3f, 0f);
            float ceiling = b.BaseHigh + CityGenerator.PassageHeight;
            foreach (var block in around.SelectMany(c => c.Blocks))
            {
                if (block.Kind is BlockKind.Paving or BlockKind.Ground or BlockKind.Sign or BlockKind.Awning or BlockKind.Ledge or BlockKind.Stairs) continue;
                if (block.Bounds.Min.Y >= ceiling - 0.05f) continue;
                Assert.True(!block.Footprint.Overlaps(corridor, 0.02f), $"a {block.Kind} stands in the passage at {b.Footprint.Center}");
                Assert.True(block.Bounds.Max.Y < gen.Terrain.SurfaceAt(block.Footprint.Center) + 0.5f || !block.Footprint.Overlaps(link, 0.02f),
                    $"a {block.Kind} stands between the passage at {b.Footprint.Center} and its courtyard");
            }
        }

        Assert.True(courtyards >= 10 && passages >= 5, $"only {courtyards} courtyards, {passages} passages");
    }

    [Test]
    public static void SportsCourtsAreLevel()
    {
        // A court is flat at the highest ground under its cage (on a walled base where the ground falls away),
        // and where its base stands above the ground at the gate there are steps up.
        int cages = 0, raised = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026, 7 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var (plan, p) in Places(gen, 12).Where(x => x.Place.Kind == PlaceKind.SportsCage))
            {
                cages++;
                var court = plan.Blocks.Where(b => b.Kind == BlockKind.Paving && p.Lot.Contains(b.Footprint.Center)).ToList();
                Assert.True(court.Count > 0, $"cage at {p.Lot.Center}: no court");
                float top = court[0].Bounds.Max.Y;
                foreach (var b in court)
                {
                    for (int i = 0; i < 4; i++) Assert.True(MathF.Abs(b.TopAt(i) - top) < 1e-3f, $"cage at {p.Lot.Center}: the court is not level");
                }

                float high = gen.Terrain.RangeUnder(p.Lot).High;
                Assert.True(top >= high, $"cage at {p.Lot.Center}: the court lies {high - top:F2} m under the ground");
                float gate = gen.Terrain.SurfaceAt(p.Lot.Center + p.Front * (Vector2.Dot(p.Front, p.Lot.AxisZ) is var d && MathF.Abs(d) > 0.7f ? p.Lot.HalfExtents.Y : p.Lot.HalfExtents.X));
                if (top - gate > 0.3f)
                {
                    raised++;
                    Assert.True(plan.Blocks.Any(b => b.Kind == BlockKind.EntranceStairs && p.Lot.Contains(b.Footprint.Center) && MathF.Abs(b.Bounds.Max.Y - top + 0.01f) < 0.02f),
                        $"cage at {p.Lot.Center}: no steps up to a court {top - gate:F1} m above the gate");
                }
            }
        }

        Assert.True(cages >= 4 && raised >= 1, $"only {cages} cages ({raised} raised) to check");
    }

    [Test]
    public static void ConstructionSitesCanBeClimbed()
    {
        // From the gate up the steps to the ground floor, then for every floor: a flight to the next,
        // nothing in the way above it (2 m of headroom), and slab to step onto at both of its ends.
        int sites = 0;
        foreach (ulong seed in new ulong[] { 1337, 2026 })
        {
            var gen = new CityGenerator(Config, seed);
            foreach (var (plan, p) in Places(gen, 16).Where(x => x.Place.Kind == PlaceKind.ConstructionSite && x.Place.Variant == CityGenerator.FrameStage))
            {
                sites++;
                var inside = plan.Blocks.Where(b => p.Lot.Contains(b.Footprint.Center)).ToList();
                for (int k = 0; k < p.Levels; k++)
                {
                    float low = p.FloorTop(k), high = p.FloorTop(k + 1);
                    var flight = inside.SingleOrDefault(b => b.Kind == BlockKind.EntranceStairs && MathF.Abs(b.Bounds.Min.Y - low) < 1e-3f);
                    Assert.True(flight.Kind == BlockKind.EntranceStairs && MathF.Abs(flight.Bounds.Max.Y - high) < 1e-3f,
                        $"site at {p.Lot.Center}: no flight from floor {k} to {k + 1}");

                    var f = flight.Footprint;
                    float sign = flight.Rise == RampRise.TowardPositiveZ ? 1f : -1f;
                    for (float t = 0.05f; t <= 0.95f; t += 0.1f)
                    {
                        var at = f.ToWorld(new Vector2(0f, sign * f.HalfExtents.Y * (2f * t - 1f)));
                        float surface = low + (high - low) * t;
                        foreach (var b in inside)
                        {
                            if (b.Equals(flight) || b.Kind == BlockKind.Stairs || !b.Footprint.Contains(at)) continue;
                            bool inTheWay = b.Bounds.Min.Y < surface + 2f && b.Bounds.Max.Y > surface + 0.25f;
                            Assert.True(!inTheWay, $"site at {p.Lot.Center}: a {b.Kind} blocks the flight from floor {k} at {at}");
                        }
                    }

                    bool SlabAt(Vector2 q, float top) => inside.Any(b => b.Kind == BlockKind.Skeleton && b.Footprint.Contains(q) && MathF.Abs(b.Bounds.Max.Y - top) < 1e-3f);
                    var foot = f.ToWorld(new Vector2(0f, -sign * (f.HalfExtents.Y + 0.3f)));
                    var head = f.ToWorld(new Vector2(0f, sign * (f.HalfExtents.Y + 0.5f)));
                    Assert.True(SlabAt(foot, low), $"site at {p.Lot.Center}: no floor at the foot of the flight from floor {k}");
                    Assert.True(SlabAt(head, high), $"site at {p.Lot.Center}: no floor at the head of the flight from floor {k}");
                }

                // Steps from the gate, unless the ground floor is level with the ground there.
                var b0 = p.Base!.Value;
                var gate = b0.ToWorld(new Vector2(0f, Vector2.Dot(b0.AxisZ, p.Front) > 0f ? b0.HalfExtents.Y + 0.4f : -b0.HalfExtents.Y - 0.4f));
                bool steps = inside.Any(b => b.Kind == BlockKind.EntranceStairs && b.Footprint.Contains(gate) && MathF.Abs(b.Bounds.Max.Y - p.Floor) < 1e-3f);
                Assert.True(steps || p.Floor - gen.Terrain.SurfaceAt(gate) < 0.35f, $"site at {p.Lot.Center}: no steps up to the ground floor");
            }
        }

        Assert.True(sites >= 4, $"only {sites} construction sites to check");
    }
}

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
