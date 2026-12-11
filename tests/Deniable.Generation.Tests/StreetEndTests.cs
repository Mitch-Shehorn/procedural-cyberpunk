using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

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
