using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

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
