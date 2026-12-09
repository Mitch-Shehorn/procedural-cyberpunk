using System.Numerics;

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

public enum ParkingKind
{
    /// <summary>A paved lot with painted bays, at ground level.</summary>
    SurfaceLot,
    /// <summary>Open-sided decks joined by ramps, walkable from the ground to the roof deck.</summary>
    Garage,
}

/// <summary>
/// A parking lot or garage on one lot. Its frame's X axis runs along its long side. Deck k's
/// top is at <see cref="DeckTop"/>(k): the ground deck is 0, the roof deck is <see cref="Levels"/>.
/// The ground deck is level with the sidewalk along <see cref="Lot"/>'s front (the side facing
/// <see cref="Front"/>); behind that it is dug into the hill or stands on a foundation reaching down
/// to <see cref="Foundation"/>. The whole lot is cut out of the ground and ringed by a retaining wall.
/// </summary>
public readonly record struct ParkingSite(Obb2 Footprint, ulong Id, ParkingKind Kind, float Base, int Levels, float Foundation,
    Obb2 Lot = default, Vector2 Front = default)
{
    /// <summary>Height from one garage deck to the next.</summary>
    public const float LevelHeight = 3.2f;

    /// <summary>Decks sit this far above the ground they stand on, so the two never flicker.</summary>
    public const float DeckLift = 0.02f;

    public float DeckTop(int level) => Base + DeckLift + level * LevelHeight;

    public float Top => DeckTop(Levels);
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
    public required IReadOnlyList<ParkingSite> Parking { get; init; }
    public required IReadOnlyList<Entrance> Entrances { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }

    /// <summary>The open ground of the whole column (see <see cref="GroundBuilder"/>).</summary>
    public required GroundMesh Ground { get; init; }
}

/// <summary>The blocks and ground of one chunk band, ready to turn into meshes.</summary>
public sealed class ChunkData
{
    public required ChunkCoord Coord { get; init; }
    public required DistrictType District { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }

    /// <summary>The ground triangles this band holds: each belongs to the band holding its lowest point (never below band 0).</summary>
    public GroundMesh Ground { get; init; } = GroundMesh.Empty;
}
