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
        // Over a canal a street's paving is a thin slab (a bridge), and a street only ends over one where the next carries
        // straight on across it: no dead end or junction of three stands over the water.
        int bridges = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            float r = Radius * 64f;
            var water = gen.CanalGroundNear(new Rect2(-r, -r, r, r)).Select(g => g.Shrink(0.5f)).ToList();
            foreach (var b in blocks.Where(b => b.IsDraped && b.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median))
            {
                if (!water.Any(w => w.Overlaps(b.Footprint, 0f))) continue;
                for (int k = 0; k < 4; k++)
                {
                    Assert.True(b.TopAt(k) - b.BottomAt(k) <= 1.01f, $"seed {seed}: a {b.Kind} {b.TopAt(k) - b.BottomAt(k):F1} m thick over a canal at {b.Footprint.Center}");
                }

                if (b.Kind == BlockKind.Road) bridges++;
            }

            var streets = gen.Roads.EdgesNear(new Rect2(-r, -r, r, r), RoadClass.Local);
            var ends = new Dictionary<Vector2, int>();
            foreach (var e in streets)
            foreach (var p in new[] { e.Points[0], e.Points[^1] }) ends[p] = ends.GetValueOrDefault(p) + 1;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            foreach (var (p, count) in ends)
            {
                if (!dug.Any(g => g.Contains(p))) continue;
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
            float r = Radius * 64f;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            // (Over the canal itself: a canal stopping short of its terminus has no quays at its end.)
            var overhead = blocks.Where(b => b.IsDraped && b.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Median or BlockKind.Ledge
                && dug.Any(g => g.Contains(b.Footprint.Center))).ToList();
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
        // No ground is left in a canal: not where it meets a basin at a slant, not along the seams between its pieces.
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            float r = Radius * 64f;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r)).Select(g => g.Shrink(0.3f)).ToList();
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
    public static void CanalsStepDownIntoBasinsOverWeirs()
    {
        // A basin stands at the lowest level meeting it: no water anywhere stands over a canal's quays, and a higher canal
        // holds its water back with a weir across its mouth, just over its water.
        int checkedQuays = 0, weirs = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, blocks) = Around(gen);
            var water = blocks.Where(b => b.Kind == BlockKind.Water).ToList();
            var walls = blocks.Where(b => b.Kind == BlockKind.RetainingWall).ToList();
            float r = Radius * 64f;
            var all = gen.Roads.CanalsNear(new Rect2(-r - 200f, -r - 200f, r + 200f, r + 200f));
            foreach (var canal in canals)
            {
                float quay = canal.Heights[0] + RoadNetwork.CanalQuayRise;
                // (Clear of the nodes it shares: within a basin the canal has no quays.)
                var shared = new[] { canal.Points[0], canal.Points[^1] }.Where(e => all.Count(c => c.Points[0] == e || c.Points[^1] == e) > 1).ToList();
                foreach (var strip in Strips(canal, WaterHalf(canal) + 0.3f, WaterHalf(canal) + RoadNetwork.CanalQuay - 0.3f))
                {
                    if (shared.Any(e => Vector2.Distance(strip.Center, e) < Half(canal) * 3f)) continue;
                    checkedQuays++;
                    foreach (var w in water.Where(w => w.Footprint.Overlaps(strip, 0f)))
                    {
                        Assert.True(w.Bounds.Max.Y <= quay, $"seed {seed}: water {w.Bounds.Max.Y - quay:F1} m over a quay at {w.Footprint.Center}");
                    }
                }

                // A basin's water stands no higher than the quays of any canal meeting it.
                foreach (var node in shared)
                foreach (var w in water.Where(w => Vector2.Distance(w.Footprint.Center, node) < 1f))
                {
                    checkedQuays++;
                    Assert.True(w.Bounds.Max.Y <= quay, $"seed {seed}: the basin at {node} stands {w.Bounds.Max.Y - quay:F1} m over canal {canal.Id}'s quays");
                }

                foreach (var end in new[] { canal.Points[0], canal.Points[^1] })
                {
                    var meeting = all.Where(c => c.Points[0] == end || c.Points[^1] == end).ToList();
                    if (meeting.Count < 2 || canal.Heights[0] <= meeting.Min(c => c.Heights[0]) + 0.01f) continue;
                    weirs++;
                    float top = canal.Heights[0] + 0.06f;
                    bool found = walls.Any(w => MathF.Abs(w.Bounds.Max.Y - top) < 0.01f && Vector2.Distance(w.Footprint.Center, end) < Half(canal) * 3f);
                    Assert.True(found, $"seed {seed}: canal {canal.Id} steps down into the basin at {end} without a weir");
                }
            }
        }

        Assert.True(checkedQuays > 0, "no water near any quay to check");
        Assert.True(weirs > 0, "no canal steps down into a basin");
    }

    [Test]
    public static void CanalWaterIsHeldIn()
    {
        // Every side of a canal's (or basin's) water meets more water, or a wall, quay, weir or end wall at least as high:
        // nowhere does it stop against bare earth (where the ground mesh ends there is nothing under it).
        int faces = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (_, blocks) = Around(gen);
            float r = Radius * 64f - 40f;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            var water = blocks.Where(b => b.Kind == BlockKind.Water && dug.Any(g => g.Overlaps(b.Footprint, 0f))
                && MathF.Abs(b.Footprint.Center.X) < r && MathF.Abs(b.Footprint.Center.Y) < r).ToList();
            var holding = blocks.Where(b => b.Kind is BlockKind.RetainingWall or BlockKind.Water).ToList();
            foreach (var w in water)
            {
                var f = w.Footprint;
                float top = w.Bounds.Max.Y;
                foreach (var (axis, half, along, length) in new[] { (f.AxisX, f.HalfExtents.X, f.AxisZ, f.HalfExtents.Y), (-f.AxisX, f.HalfExtents.X, f.AxisZ, f.HalfExtents.Y), (f.AxisZ, f.HalfExtents.Y, f.AxisX, f.HalfExtents.X), (-f.AxisZ, f.HalfExtents.Y, f.AxisX, f.HalfExtents.X) })
                foreach (float t in new[] { -0.43f, 0.07f, 0.41f }) // (off the middles and quarters, where walls' tile joints fall)
                {
                    var face = f.Center + axis * half + along * (length * t);
                    var inside = face - axis * 0.1f;
                    var outside = face + axis * 0.3f;
                    faces++;
                    bool held = holding.Any(b => !b.Equals(w) && (b.Kind == BlockKind.Water
                        ? b.Footprint.Contains(outside)
                        : b.Bounds.Max.Y >= top - 0.01f && (b.Footprint.Contains(outside) || b.Footprint.Contains(inside))));
                    Assert.True(held, $"seed {seed}: canal water open to the earth at {face} (water at {top:F1})");
                }
            }
        }

        Assert.True(faces > 0, "no canal water to check");
    }

    [Test]
    public static void BridgesAreRailedOverTheWater()
    {
        // Along a bridge, the edge of the deck is railed wherever there is canal under it, except where another street or a
        // junction's pad carries on from it (then the pad's rim is railed instead).
        int points = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (_, blocks) = Around(gen);
            float r = Radius * 64f - 48f;
            var area = new Rect2(-r, -r, r, r);
            var dug = gen.CanalGroundNear(area);
            var streets = gen.Roads.EdgesNear(area.Expand(40f), RoadClass.Local);
            streets.AddRange(gen.Roads.EdgesNear(area.Expand(40f), RoadClass.Arterial));
            var railings = blocks.Where(b => b.Kind == BlockKind.Railing).ToList();
            var pads = new Dictionary<Vector2, float>();
            foreach (var e in streets)
            foreach (var end in new[] { e.Points[0], e.Points[^1] })
            {
                pads[end] = MathF.Max(pads.GetValueOrDefault(end), e.Width * 0.5f + Config.StreetSetback);
            }

            float Half(RoadEdge e) => e.Width * 0.5f + Config.StreetSetback;
            foreach (var street in streets)
            foreach (var s in street.Segments)
            {
                float length = Vector2.Distance(s.A, s.B);
                if (length < 1f) continue;
                var along = (s.B - s.A) / length;
                var across = new Vector2(-along.Y, along.X);
                for (float t = 0.5f; t < length - 0.5f; t += 0.5f)
                foreach (float side in new[] { -1f, 1f })
                {
                    var p = s.A + along * t + across * (side * (Half(street) - 0.2f));
                    if (!area.Contains(p) || !dug.Any(g => g.Shrink(0.5f).Contains(p))) continue;
                    // (Well clear of other streets and pads, where the railing turns or stops.)
                    if (streets.Any(e => e.Segments.Any(g => GeometryMath.DistanceToSegment(p, g.A, g.B) < Half(e) + 0.5f) && !e.Equals(street))) continue;
                    if (street.Segments.Any(g => g != s && GeometryMath.DistanceToSegment(p, g.A, g.B) < Half(street) - 0.5f)) continue;
                    if (pads.Any(kv => Vector2.Distance(p, kv.Key) < kv.Value + 0.5f)) continue;
                    points++;
                    Assert.True(Railed(p), $"seed {seed}: a bridge's edge over the water is not railed at {p}");
                }
            }

            // Round a junction's pad over the water, between the streets leaving it (the outside of a bend, say).
            static bool InPiece(Vector2 p, Vector2 a, Vector2 b, float half)
            {
                var d = Vector2.Normalize(b - a);
                var q = p - a;
                float t = Vector2.Dot(q, d);
                return t > -0.5f && t < Vector2.Distance(a, b) + 0.5f && MathF.Abs(q.X * d.Y - q.Y * d.X) < half;
            }

            foreach (var (center, radius) in pads)
            for (float a = 0f; a < MathF.Tau; a += 0.1f)
            {
                var p = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * (radius - 0.2f);
                if (!area.Contains(p) || !dug.Any(g => g.Shrink(0.5f).Contains(p))) continue;
                if (streets.Any(e => e.Segments.Any(g => InPiece(p, g.A, g.B, Half(e) + 0.5f)))) continue;
                if (pads.Any(kv => kv.Key != center && Vector2.Distance(p, kv.Key) < kv.Value + 0.5f)) continue;
                points++;
                Assert.True(Railed(p), $"seed {seed}: a junction's rim over the water is not railed at {p}");
            }

            bool Railed(Vector2 p) => railings.Any(b => b.Footprint.Contains(p) || GeometryMath.DistanceToSegment(p, b.Footprint.Center - b.Footprint.AxisX * b.Footprint.HalfExtents.X, b.Footprint.Center + b.Footprint.AxisX * b.Footprint.HalfExtents.X) < 0.25f);
        }

        Assert.True(points > 0, "no bridge edges to check");
    }

    [Test]
    public static void BridgesAreClosedUnderneath()
    {
        // Street slabs have no underside of their own: wherever a street or a junction's pad is over the water, a soffit
        // closes it from below (round the outside of bends too), so nobody sees the sky through a bridge.
        int points = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (_, blocks) = Around(gen);
            float r = Radius * 64f - 48f;
            var area = new Rect2(-r, -r, r, r);
            var dug = gen.CanalGroundNear(area).Select(g => g.Shrink(0.3f)).ToList();
            var streets = gen.Roads.EdgesNear(area, RoadClass.Local);
            streets.AddRange(gen.Roads.EdgesNear(area, RoadClass.Arterial));
            var soffits = blocks.Where(b => b.Kind == BlockKind.Ledge && dug.Any(g => g.Overlaps(b.Footprint, 0f))).ToList();
            var deck = new List<Vector2>();
            foreach (var e in streets)
            {
                float half = e.Width * 0.5f + Config.StreetSetback - 0.3f;
                foreach (var s in e.Segments)
                {
                    float length = Vector2.Distance(s.A, s.B);
                    if (length < 0.5f) continue;
                    var along = (s.B - s.A) / length;
                    var across = new Vector2(-along.Y, along.X);
                    for (float t = 0.25f; t < length; t += 0.5f)
                    for (float y = -half; y <= half; y += 0.5f) deck.Add(s.A + along * t + across * y);
                }

                foreach (var end in new[] { e.Points[0], e.Points[^1] })
                for (float a = 0f; a < MathF.Tau; a += 0.2f)
                for (float d = 0.5f; d < half; d += 0.5f) deck.Add(end + new Vector2(MathF.Cos(a), MathF.Sin(a)) * d);
            }

            foreach (var p in deck)
            {
                if (!area.Contains(p) || !dug.Any(g => g.Contains(p))) continue;
                points++;
                float street = gen.Roads.StreetHeight(p);
                bool closed = soffits.Any(b => b.Footprint.Contains(p) && b.Bounds.Max.Y > street - 1.5f && b.Bounds.Max.Y < street);
                Assert.True(closed, $"seed {seed}: a bridge is open underneath at {p}");
            }
        }

        Assert.True(points > 0, "no bridge decks to check");
    }

    [Test]
    public static void NothingStandsInTheCanalSteps()
    {
        // Drain pipes and boats keep clear of the flights of steps up the canal walls and their landings.
        int flights = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (_, blocks) = Around(gen);
            float r = Radius * 64f;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            var steps = blocks.Where(b => b.Kind == BlockKind.Stairs && dug.Any(g => g.Contains(b.Footprint.Center))).ToList();
            var machines = blocks.Where(b => b.Kind == BlockKind.Machine && dug.Any(g => g.Contains(b.Footprint.Center))).ToList();
            flights += steps.Count;
            foreach (var m in machines)
            foreach (var st in steps)
            {
                bool overlap = m.Footprint.Overlaps(st.Footprint, -0.02f) && m.Bounds.Min.Y < st.Bounds.Max.Y + 1.8f && m.Bounds.Max.Y > st.Bounds.Max.Y;
                Assert.True(!overlap, $"seed {seed}: a {m.Kind} stands in canal steps at {m.Footprint.Center}");
            }
        }

        Assert.True(flights > 0, "no canal steps to check");
    }

    [Test]
    public static void BridgeSoffitsKeepOffTheSlabsSides()
    {
        // A bridge's slab (paving thinned to 1 m) has sides people see; the soffit under it must not share them, or the
        // two flicker. (The general surface test leaves paving's sides out: elsewhere they are tile joints.) Only the
        // soffit's outer sides count (between its own tiles they are hidden), and heights are compared where the two
        // sides actually meet, not over their whole sloped length.
        int sides = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (_, blocks) = Around(gen);
            float r = Radius * 64f;
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            bool OverCanal(Block b) => dug.Any(g => g.Overlaps(b.Footprint, 0f));
            var soffits = blocks.Where(b => b.Kind == BlockKind.Ledge && b.IsDraped && OverCanal(b)).ToList();
            var slabs = blocks.Where(b => b.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane && b.IsDraped && OverCanal(b)).ToList();
            foreach (var soffit in soffits)
            {
                var c = soffit.Footprint.Corners();
                for (int k = 0; k < 4; k++)
                {
                    Vector2 p = c[k], e = c[(k + 1) % 4];
                    float length = Vector2.Distance(p, e);
                    if (length < 0.05f) continue;
                    var u = (e - p) / length;
                    var outward = Vector2.Normalize((p + e) * 0.5f - soffit.Footprint.Center);
                    if (soffits.Any(o => !o.Equals(soffit) && o.Footprint.Contains((p + e) * 0.5f + outward * 0.1f))) continue;
                    sides++;
                    foreach (var slab in slabs)
                    {
                        if (!SurfaceTests.Near(soffit, slab)) continue;
                        var d = slab.Footprint.Corners();
                        for (int m = 0; m < 4; m++)
                        {
                            Vector2 q = d[m], f = d[(m + 1) % 4];
                            var n = new Vector2(-u.Y, u.X);
                            if (MathF.Abs(Vector2.Dot(n, q - p)) > 0.002f || MathF.Abs(Vector2.Dot(n, f - p)) > 0.002f) continue;
                            float s0 = Vector2.Dot(u, q - p), s1 = Vector2.Dot(u, f - p);
                            float lo = MathF.Max(0f, MathF.Min(s0, s1)), hi = MathF.Min(length, MathF.Max(s0, s1));
                            if (hi - lo < 0.02f) continue;
                            float at = (lo + hi) * 0.5f, ta = at / length, tb = (at - s0) / (s1 - s0);
                            float top = soffit.TopAt(k) + (soffit.TopAt((k + 1) % 4) - soffit.TopAt(k)) * ta;
                            float bottom = slab.BottomAt(m) + (slab.BottomAt((m + 1) % 4) - slab.BottomAt(m)) * tb;
                            Assert.True(top - bottom < 0.02f, $"seed {seed}: a soffit shares {top - bottom:F2} m of a bridge slab's side at {p + u * at}");
                        }
                    }
                }
            }
        }

        Assert.True(sides > 0, "no bridges to check");
    }

    [Test]
    public static void DeadEndCanalsStopShortOfTheStreets()
    {
        // A canal that no other meets at a node stops short of the streets there, which meet on solid ground.
        int termini = 0;
        foreach (ulong seed in Seeds)
        {
            var gen = new CityGenerator(Config, seed);
            var (canals, _) = Around(gen);
            float r = Radius * 64f;
            var all = gen.Roads.CanalsNear(new Rect2(-r - 200f, -r - 200f, r + 200f, r + 200f));
            var dug = gen.CanalGroundNear(new Rect2(-r, -r, r, r));
            var streets = gen.Roads.EdgesNear(new Rect2(-r, -r, r, r), RoadClass.Local);
            streets.AddRange(gen.Roads.EdgesNear(new Rect2(-r, -r, r, r), RoadClass.Arterial));
            foreach (var canal in canals)
            foreach (var end in new[] { canal.Points[0], canal.Points[^1] })
            {
                if (all.Count(c => c.Points[0] == end || c.Points[^1] == end) != 1) continue;
                termini++;
                foreach (var e in streets.Where(e => e.Points[0] == end || e.Points[^1] == end))
                {
                    Assert.True(!dug.Any(g => g.Contains(end)), $"seed {seed}: a street meets the end of canal {canal.Id} over the water at {end}");
                }
            }
        }

        Assert.True(termini > 0, "no dead-end canals to check");
    }
}

