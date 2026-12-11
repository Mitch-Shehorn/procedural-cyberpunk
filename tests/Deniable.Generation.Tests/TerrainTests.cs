using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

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
