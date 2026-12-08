namespace Deniable.Generation;

/// <summary>A building's footprint and height before it becomes geometry.</summary>
public readonly record struct BuildingMass(Rect2 Footprint, float Height);

/// <summary>
/// Everything generated for one chunk column (all bands at one X, Z), in world space.
/// Bands are cut from this plan, so a building that spans bands stays one building.
/// </summary>
public sealed class ColumnPlan
{
    public required int ChunkX { get; init; }
    public required int ChunkZ { get; init; }
    public required DistrictType District { get; init; }
    public required bool HasTunnelAccess { get; init; }
    public required IReadOnlyList<Rect2> Lots { get; init; }
    public required IReadOnlyList<BuildingMass> Buildings { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }
}

/// <summary>The blocks of one chunk band, ready to turn into meshes.</summary>
public sealed class ChunkData
{
    public required ChunkCoord Coord { get; init; }
    public required DistrictType District { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }
}
