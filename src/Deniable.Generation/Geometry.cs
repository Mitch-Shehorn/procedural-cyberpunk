using System.Numerics;

namespace Deniable.Generation;

/// <summary>Axis-aligned box in world space (meters).</summary>
public readonly record struct Aabb(Vector3 Min, Vector3 Max)
{
    public static Aabb FromRect(Rect2 rect, float minY, float maxY) =>
        new(new Vector3(rect.MinX, minY, rect.MinZ), new Vector3(rect.MaxX, maxY, rect.MaxZ));

    public Vector3 Size => Max - Min;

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

    public Rect2 Offset(float x, float z) => new(MinX + x, MinZ + z, MaxX + x, MaxZ + z);

    public Rect2 Shrink(float amount) => new(MinX + amount, MinZ + amount, MaxX - amount, MaxZ - amount);

    public bool Overlaps(Rect2 other) =>
        MinX < other.MaxX && other.MinX < MaxX && MinZ < other.MaxZ && other.MinZ < MaxZ;

    /// <summary>
    /// This rectangle with a hole cut out, as up to four non-overlapping pieces.
    /// Used for slabs with openings (stairwells, shafts).
    /// </summary>
    public IEnumerable<Rect2> Subtract(Rect2 hole)
    {
        if (!Overlaps(hole))
        {
            yield return this;
            yield break;
        }

        float hx0 = MathF.Max(MinX, hole.MinX), hx1 = MathF.Min(MaxX, hole.MaxX);
        float hz0 = MathF.Max(MinZ, hole.MinZ), hz1 = MathF.Min(MaxZ, hole.MaxZ);

        var pieces = new[]
        {
            new Rect2(MinX, MinZ, MaxX, hz0), // south strip, full width
            new Rect2(MinX, hz1, MaxX, MaxZ), // north strip, full width
            new Rect2(MinX, hz0, hx0, hz1),   // west of the hole
            new Rect2(hx1, hz0, MaxX, hz1),   // east of the hole
        };

        foreach (var piece in pieces)
        {
            if (!piece.IsEmpty) yield return piece;
        }
    }
}
