using System.Numerics;

namespace Deniable.Generation;

/// <summary>What shape a building takes; each district builds its own (see CityGenerator.Buildings.cs).</summary>
public enum BuildingForm
{
    /// <summary>A plain block.</summary>
    Box,
    /// <summary>A podium, a slimmer shaft with setbacks, and a crown: corporate towers.</summary>
    SetbackTower,
    /// <summary>A stepped pyramid of tiers.</summary>
    Ziggurat,
    /// <summary>A housing slab raised on concrete columns, open underneath, with access galleries.</summary>
    SlabOnPilotis,
    /// <summary>A housing block with access galleries along its front.</summary>
    GalleryBlock,
    /// <summary>A narrow shop with an awning over the sidewalk and neon signs.</summary>
    Shophouse,
    /// <summary>A sawtooth-roofed shed in a fenced yard of containers and tanks.</summary>
    Shed,
    /// <summary>A half-collapsed block: broken walls above it and rubble beside it.</summary>
    Ruin,
    /// <summary>A cluster of shacks with lanes between them.</summary>
    Shanty,
}

/// <summary>
/// A building before it becomes geometry: its lot's <see cref="Footprint"/> (shrunk from the
/// lot's edges), what <see cref="Form"/> it takes there, and <see cref="Base"/>, the part that
/// is solid at ground level (null when nothing is: a shanty). It stands on <see cref="BaseHigh"/>
/// (the highest ground under its base) and its roof is <see cref="Height"/> above that; its
/// foundation reaches down to <see cref="BaseLow"/>. Up to <see cref="SolidHeight"/> its walls
/// stand on the whole base (catwalks attach only there). <see cref="Front"/> points to its
/// street; <see cref="Frontage"/> says whether it faces it directly (awnings and signs hang
/// only there).
/// </summary>
public readonly record struct BuildingMass(Obb2 Footprint, float Height, ulong Id, float BaseLow = 0f, float BaseHigh = 0f,
    BuildingForm Form = BuildingForm.Box, Obb2? Base = null, float SolidHeight = -1f, Vector2 Front = default, bool Frontage = false)
{
    public float Roof => BaseHigh + Height;

    /// <summary>Top of the part standing on the whole base.</summary>
    public float SolidTop => BaseHigh + (SolidHeight >= 0f ? SolidHeight : Height);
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
