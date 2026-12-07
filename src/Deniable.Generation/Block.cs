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

/// <summary>One gray-box primitive. Solid boxes, except ramps, which are wedges.</summary>
public readonly record struct Block(Aabb Bounds, BlockKind Kind, RampRise Rise = RampRise.None);
