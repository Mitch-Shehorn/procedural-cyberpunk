namespace Deniable.Generation;

/// <summary>
/// World dimensions shared by every generation stage. All distances are meters.
/// Street level is y = 0; the undercity is negative y.
/// </summary>
public sealed record WorldConfig
{
    /// <summary>Horizontal size of a chunk (square, X by Z).</summary>
    public float ChunkSize { get; init; } = 64f;

    /// <summary>Vertical size of one band. Chunks are split into bands like Minecraft sub-chunks.</summary>
    public float BandHeight { get; init; } = 32f;

    /// <summary>Lowest band index (inclusive). Band -1 spans y = -32 to 0: tunnels and maintenance.</summary>
    public int MinBand { get; init; } = -1;

    /// <summary>Highest band index (inclusive). Band 7 tops out at y = 256.</summary>
    public int MaxBand { get; init; } = 7;

    /// <summary>Width of the road strip each chunk owns along each of its edges. Two neighbors make one full road.</summary>
    public float EdgeRoadWidth { get; init; } = 6f;

    /// <summary>Sidewalk between the edge road and the building lots.</summary>
    public float SidewalkWidth { get; init; } = 2f;

    /// <summary>Building heights snap to whole floors.</summary>
    public float FloorHeight { get; init; } = 4f;

    /// <summary>Size of a district region; districts are jittered Voronoi cells on this grid.</summary>
    public float DistrictRegionSize { get; init; } = 256f;

    /// <summary>Elevated highways run along every Nth chunk boundary on the Z axis.</summary>
    public int HighwayEveryNChunks { get; init; } = 4;

    /// <summary>Height of the elevated highway deck surface.</summary>
    public float HighwayDeckHeight { get; init; } = 28f;

    /// <summary>Tunnel floor surface under the edge roads.</summary>
    public float TunnelFloorY { get; init; } = -10f;

    /// <summary>Chance that a chunk gets a ramp down from the street into its tunnel.</summary>
    public float TunnelAccessChance { get; init; } = 0.35f;

    public static WorldConfig Default { get; } = new();

    /// <summary>Bottom of a band in world space.</summary>
    public float BandBottom(int band) => band * BandHeight;

    /// <summary>Top of a band in world space.</summary>
    public float BandTop(int band) => (band + 1) * BandHeight;

    /// <summary>Lot area: everything inside the edge roads and sidewalks.</summary>
    public float LotMargin => EdgeRoadWidth + SidewalkWidth;
}
