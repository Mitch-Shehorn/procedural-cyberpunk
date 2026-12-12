using System.Numerics;

namespace Deniable.Generation;

/// <summary>
/// Axis-aligned box in world space (meters). For a rotated <see cref="Block"/> this is
/// the box before its yaw is applied around the box's center.
/// </summary>
public readonly record struct Aabb(Vector3 Min, Vector3 Max)
{
    public static Aabb FromRect(Rect2 rect, float minY, float maxY) =>
        new(new Vector3(rect.MinX, minY, rect.MinZ), new Vector3(rect.MaxX, maxY, rect.MaxZ));

    public Vector3 Size => Max - Min;

    public Vector3 Center => (Min + Max) * 0.5f;

    public float Volume => Size.X * Size.Y * Size.Z;

    public bool IsEmpty => Max.X <= Min.X || Max.Y <= Min.Y || Max.Z <= Min.Z;

    /// <summary>The part of this box between two heights, or null if none.</summary>
    public Aabb? ClipY(float minY, float maxY)
    {
        var clipped = new Aabb(
            new Vector3(Min.X, MathF.Max(Min.Y, minY), Min.Z),
            new Vector3(Max.X, MathF.Min(Max.Y, maxY), Max.Z));
        return clipped.IsEmpty ? null : clipped;
    }
}

/// <summary>Axis-aligned rectangle on the ground plane (X by Z).</summary>
public readonly record struct Rect2(float MinX, float MinZ, float MaxX, float MaxZ)
{
    public float Width => MaxX - MinX;

    public float Depth => MaxZ - MinZ;

    public bool IsEmpty => Width <= 0f || Depth <= 0f;

    public Vector2 Center => new((MinX + MaxX) * 0.5f, (MinZ + MaxZ) * 0.5f);


    public Rect2 Shrink(float amount) => new(MinX + amount, MinZ + amount, MaxX - amount, MaxZ - amount);

    public Rect2 Expand(float amount) => Shrink(-amount);

    public bool Overlaps(Rect2 other) =>
        MinX < other.MaxX && other.MinX < MaxX && MinZ < other.MaxZ && other.MinZ < MaxZ;

    /// <summary>Half-open containment, so a point on a shared chunk edge belongs to exactly one chunk.</summary>
    public bool Contains(Vector2 p) => p.X >= MinX && p.X < MaxX && p.Y >= MinZ && p.Y < MaxZ;

    public static Rect2 Around(Vector2 a, Vector2 b, float pad) => new(
        MathF.Min(a.X, b.X) - pad, MathF.Min(a.Y, b.Y) - pad,
        MathF.Max(a.X, b.X) + pad, MathF.Max(a.Y, b.Y) + pad);
}

/// <summary>
/// Oriented rectangle on the ground plane. Vector2.Y is world Z. Yaw turns local +X
/// toward world +Z; local X is a lot's street frontage, local Z its depth.
/// </summary>
public readonly record struct Obb2(Vector2 Center, Vector2 HalfExtents, float Yaw)
{
    public Vector2 AxisX => new(MathF.Cos(Yaw), MathF.Sin(Yaw));

    public Vector2 AxisZ => new(-MathF.Sin(Yaw), MathF.Cos(Yaw));

    public float BoundingRadius => HalfExtents.Length();

    /// <summary>A rectangle running along a segment, extended past both ends by <paramref name="endExtension"/>.</summary>
    public static Obb2 AlongSegment(Vector2 a, Vector2 b, float halfWidth, float endExtension)
    {
        var d = b - a;
        float length = d.Length();
        return new Obb2((a + b) * 0.5f, new Vector2(length * 0.5f + endExtension, halfWidth), MathF.Atan2(d.Y, d.X));
    }

    /// <summary>
    /// Fills the outside of a bend where a strip of <paramref name="halfWidth"/> along a→p turns
    /// onto p→b. With both pieces ending exactly at p (no extension), the inside of the bend
    /// already meets cleanly and the outside leaves a wedge between the two pieces' end corners;
    /// this rectangle, turned halfway between the two directions, fills exactly that wedge and
    /// bevels the corner with a straight edge from one end corner to the other. Nothing pokes
    /// past either strip's edges. Null when the strip runs straight on.
    /// </summary>
    public static Obb2? Joint(Vector2 a, Vector2 p, Vector2 b, float halfWidth)
    {
        var d1 = Vector2.Normalize(p - a);
        var d2 = Vector2.Normalize(b - p);
        float cos = Math.Clamp(Vector2.Dot(d1, d2), -1f, 1f);
        float halfTurn = MathF.Acos(cos) * 0.5f;
        float halfLength = halfWidth * MathF.Sin(halfTurn);
        if (halfLength < 1e-3f) return null;

        var along = Vector2.Normalize(d1 + d2);
        var left = new Vector2(-along.Y, along.X);
        float turn = d1.X * d2.Y - d1.Y * d2.X;          // > 0: turning toward left
        var outside = turn > 0f ? -left : left;
        float depth = halfWidth * MathF.Cos(halfTurn);   // out to the chord between the two end corners
        return new Obb2(p + outside * (depth * 0.5f), new Vector2(halfLength, depth * 0.5f), MathF.Atan2(along.Y, along.X));
    }

    public Vector2 ToWorld(Vector2 local) => Center + AxisX * local.X + AxisZ * local.Y;

    public Vector2 ToLocal(Vector2 world)
    {
        var d = world - Center;
        return new Vector2(Vector2.Dot(d, AxisX), Vector2.Dot(d, AxisZ));
    }

    /// <summary>Corners in local order: (-x,-z), (+x,-z), (+x,+z), (-x,+z).</summary>
    public Vector2[] Corners() => new[]
    {
        ToWorld(new Vector2(-HalfExtents.X, -HalfExtents.Y)),
        ToWorld(new Vector2(HalfExtents.X, -HalfExtents.Y)),
        ToWorld(new Vector2(HalfExtents.X, HalfExtents.Y)),
        ToWorld(new Vector2(-HalfExtents.X, HalfExtents.Y)),
    };

    public Rect2 Bounds()
    {
        float ex = MathF.Abs(AxisX.X) * HalfExtents.X + MathF.Abs(AxisZ.X) * HalfExtents.Y;
        float ez = MathF.Abs(AxisX.Y) * HalfExtents.X + MathF.Abs(AxisZ.Y) * HalfExtents.Y;
        return new Rect2(Center.X - ex, Center.Y - ez, Center.X + ex, Center.Y + ez);
    }

    public Obb2 Shrink(float amount) =>
        this with { HalfExtents = Vector2.Max(HalfExtents - new Vector2(amount), Vector2.Zero) };

    public bool Contains(Vector2 point)
    {
        var l = ToLocal(point);
        return MathF.Abs(l.X) <= HalfExtents.X && MathF.Abs(l.Y) <= HalfExtents.Y;
    }

    /// <summary>
    /// Separating-axis test. Rectangles that only touch, or overlap by less than
    /// <paramref name="tolerance"/>, do not count as overlapping.
    /// </summary>
    public bool Overlaps(Obb2 other, float tolerance = 0.05f)
    {
        var offset = other.Center - Center;
        float reach = BoundingRadius + other.BoundingRadius;
        if (offset.LengthSquared() >= reach * reach) return false;

        var self = this;
        return !Separated(AxisX) && !Separated(AxisZ) && !Separated(other.AxisX) && !Separated(other.AxisZ);

        bool Separated(Vector2 axis)
        {
            float ra = self.HalfExtents.X * MathF.Abs(Vector2.Dot(self.AxisX, axis)) +
                       self.HalfExtents.Y * MathF.Abs(Vector2.Dot(self.AxisZ, axis));
            float rb = other.HalfExtents.X * MathF.Abs(Vector2.Dot(other.AxisX, axis)) +
                       other.HalfExtents.Y * MathF.Abs(Vector2.Dot(other.AxisZ, axis));
            return MathF.Abs(Vector2.Dot(offset, axis)) >= ra + rb - tolerance;
        }
    }

    /// <summary>
    /// Whether the segment a-b passes within <paramref name="inflate"/> of this rectangle
    /// (the rectangle grown by <paramref name="inflate"/> on every side; corners stay square).
    /// </summary>
    public bool IntersectsSegment(Vector2 a, Vector2 b, float inflate)
    {
        var la = ToLocal(a);
        var d = ToLocal(b) - la;
        float hx = HalfExtents.X + inflate, hz = HalfExtents.Y + inflate;
        float tMin = 0f, tMax = 1f;

        return Clip(la.X, d.X, hx) && Clip(la.Y, d.Y, hz);

        bool Clip(float start, float delta, float half)
        {
            if (MathF.Abs(delta) < 1e-6f) return start >= -half && start <= half;

            float t1 = (-half - start) / delta, t2 = (half - start) / delta;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            return tMin <= tMax;
        }
    }
}

public static class GeometryMath
{
    /// <summary>Integer division rounding toward negative infinity (grid cells left of or below 0 included).</summary>
    public static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared < 1e-9f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>Unit vector 90° counterclockwise from <paramref name="v"/> (looking down with X right, Z up).</summary>
    public static Vector2 Perpendicular(Vector2 v) => new(-v.Y, v.X);

    /// <summary>The closest point to <paramref name="p"/> on segment a–b.</summary>
    public static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        if (lengthSquared < 1e-12f) return a;
        return a + ab * Math.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0f, 1f);
    }

    /// <summary>
    /// Where segment p–q crosses segment a–b, as the fraction of the way from p to q (0..1),
    /// or null if they do not cross. Touching only at an end counts.
    /// </summary>
    public static float? SegmentCrossing(Vector2 p, Vector2 q, Vector2 a, Vector2 b)
    {
        var r = q - p;
        var s = b - a;
        float denominator = r.X * s.Y - r.Y * s.X;
        if (MathF.Abs(denominator) < 1e-9f) return null; // parallel

        var ap = a - p;
        float t = (ap.X * s.Y - ap.Y * s.X) / denominator;
        float u = (ap.X * r.Y - ap.Y * r.X) / denominator;
        return t >= 0f && t <= 1f && u >= 0f && u <= 1f ? t : null;
    }
}
