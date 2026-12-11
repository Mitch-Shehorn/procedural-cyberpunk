using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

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
