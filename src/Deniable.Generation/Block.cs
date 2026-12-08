using System.Numerics;

namespace Deniable.Generation;

/// <summary>What a gray-box block represents. The renderer maps each kind to a placeholder material.</summary>
public enum BlockKind
{
    Road,
    Sidewalk,
    Building,
    Catwalk,
    HighwayDeck,
    HighwayPillar,
    Earth,
    TunnelFloor,
    Ramp,
    Ground,
}

/// <summary>Which way a ramp climbs. A ramp is a wedge inside its bounding box.</summary>
public enum RampRise
{
    None,
    TowardNegativeZ,
    TowardPositiveZ,
    TowardNegativeX,
    TowardPositiveX,
}

/// <summary>
/// One gray-box primitive: a box (or a wedge, for ramps) turned by <see cref="Yaw"/>
/// radians around the vertical axis through its center.
/// </summary>
public readonly record struct Block(Aabb Bounds, BlockKind Kind, RampRise Rise = RampRise.None, float Yaw = 0f)
{
    /// <summary>A block standing on an oriented footprint, from <paramref name="minY"/> to <paramref name="maxY"/>.</summary>
    public static Block FromFootprint(Obb2 footprint, float minY, float maxY, BlockKind kind)
    {
        var half = footprint.HalfExtents;
        var bounds = new Aabb(
            new Vector3(footprint.Center.X - half.X, minY, footprint.Center.Y - half.Y),
            new Vector3(footprint.Center.X + half.X, maxY, footprint.Center.Y + half.Y));
        return new Block(bounds, kind, RampRise.None, footprint.Yaw);
    }

    /// <summary>The block's ground footprint as an oriented rectangle.</summary>
    public Obb2 Footprint
    {
        get
        {
            var center = Bounds.Center;
            var size = Bounds.Size;
            return new Obb2(new Vector2(center.X, center.Z), new Vector2(size.X, size.Z) * 0.5f, Yaw);
        }
    }
}
