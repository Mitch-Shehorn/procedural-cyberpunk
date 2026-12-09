namespace Deniable.Generation;

/// <summary>
/// A building before it becomes geometry. It stands on <see cref="BaseHigh"/> (the highest
/// ground under it) and rises <see cref="Height"/> from there; its foundation reaches down
/// to <see cref="BaseLow"/>.
/// </summary>
public readonly record struct BuildingMass(Obb2 Footprint, float Height, ulong Id, float BaseLow = 0f, float BaseHigh = 0f)
{
    public float Roof => BaseHigh + Height;
}

/// <summary>
/// Everything generated for one chunk column (all bands at one X, Z), in world space.
/// Bands are cut from this plan, so a building that spans bands stays one building.
/// A column owns the roads whose midpoints and the buildings whose centers fall inside
/// it; owned geometry may hang over into neighboring columns.
/// </summary>
public sealed class ColumnPlan
{
    public required int ChunkX { get; init; }
    public required int ChunkZ { get; init; }
    public required DistrictType District { get; init; }
    public required IReadOnlyList<RoadSegment> Roads { get; init; }
    public required IReadOnlyList<BuildingMass> Buildings { get; init; }
    public required IReadOnlyList<Entrance> Entrances { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }
}

/// <summary>The blocks of one chunk band, ready to turn into meshes.</summary>
public sealed class ChunkData
{
    public required ChunkCoord Coord { get; init; }
    public required DistrictType District { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }
}
