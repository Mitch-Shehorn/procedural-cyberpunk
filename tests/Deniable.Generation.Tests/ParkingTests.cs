using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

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
