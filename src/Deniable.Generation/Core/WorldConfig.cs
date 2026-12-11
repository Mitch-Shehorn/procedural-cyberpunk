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

    /// <summary>Lowest band index (inclusive). Band -1 spans y = -32 to 0.</summary>
    public int MinBand { get; init; } = -1;

    /// <summary>Highest band index (inclusive). Band 9 tops out at y = 320: hills plus the tallest towers.</summary>
    public int MaxBand { get; init; } = 9;

    /// <summary>Building heights snap to whole floors.</summary>
    public float FloorHeight { get; init; } = 4f;

    /// <summary>Size of a district region; districts are jittered Voronoi cells on this grid.</summary>
    public float DistrictRegionSize { get; init; } = 256f;

    /// <summary>Spacing of the local street lattice. District rules bend, break and thin it.</summary>
    public float LocalCellSize { get; init; } = 72f;

    /// <summary>Spacing of the arterial lattice: wide, sweeping roads that cut across districts.</summary>
    public float ArterialCellSize { get; init; } = 288f;

    /// <summary>Spacing of the highway lattice: long curves above the city.</summary>
    public float HighwayCellSize { get; init; } = 768f;

    /// <summary>Height of the elevated highway deck above the terrain at its intersections.</summary>
    public float HighwayDeckHeight { get; init; } = 30f;

    /// <summary>Site cells: the square lattice undercity entrances are laid out on (see <see cref="TerrainMap"/>).</summary>
    public float TerrainCellSize { get; init; } = 4f;

    /// <summary>Spacing of the ground mesh's points (see <see cref="GroundBuilder"/>). Must divide <see cref="ChunkSize"/>.</summary>
    public float GroundGridSpacing { get; init; } = 2f;

    /// <summary>Highest the ground rises. The lowlands sit at y = 0; the undercity stays below that.</summary>
    public float TerrainMaxHeight { get; init; } = 64f;

    /// <summary>
    /// Hill shape: ground = (hill noise in 0..1 - LowlandCutoff) × HillAmplitude + ridge noise × RidgeAmplitude,
    /// eased into 0..TerrainMaxHeight (see <see cref="TerrainEdgeSoftness"/>). Raising LowlandCutoff flattens
    /// more of the city to street level.
    /// </summary>
    public float HillWavelength { get; init; } = 600f;
    public float HillAmplitude { get; init; } = 110f;
    public float LowlandCutoff { get; init; } = 0.3f;
    public float RidgeWavelength { get; init; } = 220f;
    public float RidgeAmplitude { get; init; } = 12f;

    /// <summary>
    /// How gently hills meet the lowlands and their flat tops, in meters of height: within this
    /// much of 0 or <see cref="TerrainMaxHeight"/> the ground eases in instead of being cut off.
    /// A hard cut leaves a crease that draped paving cannot follow.
    /// </summary>
    public float TerrainEdgeSoftness { get; init; } = 6f;

    /// <summary>How far down highway pillars reach: well below the ground and any stairwell floor.</summary>
    public float TerrainBottom { get; init; } = -8f;

    /// <summary>Each region of this size gets at most one undercity entrance, at the best spot in it.</summary>
    public float EntranceRegionSize { get; init; } = 160f;

    /// <summary>Share of regions that get an entrance at all.</summary>
    public float EntranceChance { get; init; } = 0.7f;

    /// <summary>Gap between a road's edge and the buildings facing it (the sidewalk).</summary>
    public float StreetSetback { get; init; } = 3f;

    /// <summary>Wavelength and strength of the gentle bend applied to the whole street lattice.</summary>
    public float StreetWarpWavelength { get; init; } = 420f;
    public float StreetWarpStrength { get; init; } = 22f;

    public static WorldConfig Default { get; } = new();

    /// <summary>Bottom of a band in world space.</summary>
    public float BandBottom(int band) => band * BandHeight;

    /// <summary>Top of a band in world space.</summary>
    public float BandTop(int band) => (band + 1) * BandHeight;

    /// <summary>The ground area of chunk (cx, cz).</summary>
    public Rect2 ChunkRect(int cx, int cz) =>
        new(cx * ChunkSize, cz * ChunkSize, (cx + 1) * ChunkSize, (cz + 1) * ChunkSize);
}
