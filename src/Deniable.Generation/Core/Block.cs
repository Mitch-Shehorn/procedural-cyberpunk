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
    /// <summary>Retired: no longer built. (Values are append-only, so retired kinds keep their places.)</summary>
    Earth,
    /// <summary>Retired: no longer built.</summary>
    TunnelFloor,
    /// <summary>Retired: the walkable slope of terrace stairs, gone with the terraces.</summary>
    Ramp,
    Ground,
    EntranceDoor,
    EntranceFrame,
    EntranceSign,
    /// <summary>The walkable slope of any staircase: solid but not drawn; its <see cref="Stairs"/> are drawn instead.</summary>
    EntranceStairs,
    Railing,
    GarageDeck,
    GaragePillar,
    GarageWall,
    ParkingLot,
    ParkingMarking,
    GarageRamp,

    /// <summary>The steps of a staircase, drawn only: people walk on its slope (an <see cref="EntranceStairs"/> wedge), which is not drawn.</summary>
    Stairs,

    /// <summary>The solid side wall of a staircase or car ramp.</summary>
    StairWall,

    /// <summary>A concrete retaining wall around something dug into the ground or raised above it, with a parapet where it drops away.</summary>
    RetainingWall,

    /// <summary>A raised planted strip down the middle of an arterial or a corporate boulevard.</summary>
    Median,

    /// <summary>A market lane: the carriageway of a street too narrow for traffic, paved for people.</summary>
    Lane,

    /// <summary>A concrete column: the pilotis a slab block stands on.</summary>
    Column,

    /// <summary>A concrete gallery or ledge along a facade: the access decks of a slab block.</summary>
    Ledge,

    /// <summary>A shop awning over the sidewalk. <see cref="Block.Style"/> picks its color.</summary>
    Awning,

    /// <summary>A neon sign. <see cref="Block.Style"/> picks its color.</summary>
    Sign,

    /// <summary>A shack of scrap and sheet metal. <see cref="Block.Style"/> picks its color.</summary>
    Shack,

    /// <summary>The body and sawtooth roof of an industrial shed.</summary>
    Shed,

    /// <summary>A chimney stack.</summary>
    Stack,

    /// <summary>A storage tank (two square boxes turned 45° apart make an octagon).</summary>
    Tank,

    /// <summary>A shipping container. <see cref="Block.Style"/> picks its color.</summary>
    Container,

    /// <summary>A chain-link or sheet fence around a yard.</summary>
    Fence,

    /// <summary>A heap of rubble from a fallen building.</summary>
    Rubble,

    /// <summary>Paving laid over the ground: plazas, market hall floors, shrine paths, passages. <see cref="Block.Style"/>:
    /// 0 concrete, 1 stone, 2 tile, 3 brick, 4 dirt, 5 court.</summary>
    Paving,

    /// <summary>Monuments, plinths, benches and shrine woodwork. <see cref="Block.Style"/>: 0 concrete, 1 dark bronze, 2 red lacquer, 3 dark roof.</summary>
    Monument,

    /// <summary>A crane: tower cranes, gantries, scrapyard cranes. <see cref="Block.Style"/>: 0 yellow, 1 orange.</summary>
    Crane,

    /// <summary>A wrecked or crushed car. <see cref="Block.Style"/> picks its faded color.</summary>
    Wreck,

    /// <summary>A market stall's counter or shelves. <see cref="Block.Style"/> picks its color.</summary>
    Stall,

    /// <summary>A tree. <see cref="Block.Style"/>: 0 trunk, 1 canopy, 2 dark canopy.</summary>
    Tree,

    /// <summary>The raw concrete frame of a building going up: columns and floor slabs.</summary>
    Skeleton,

    /// <summary>A roof on columns, seen from underneath: market halls. <see cref="Block.Style"/>: 0 metal, 1 rusted.</summary>
    Roof,

    /// <summary>Painted machinery: transformers, truck cabs, vending machines, an excavator's tracks. <see cref="Block.Style"/>:
    /// 0 utility green, 1 dark gray, 2 white, 3 red, 4 blue, 5 yellow.</summary>
    Machine,

    /// <summary>Water: canals and fountains. Drawn (dark and glossy) but not solid; it rests on a bed.</summary>
    Water,
}

/// <summary>Which way a ramp climbs. A ramp is a wedge inside its bounding box.</summary>
public enum RampRise
{
    None,
    TowardNegativeZ,
    TowardPositiveZ,
    TowardNegativeX,
    TowardPositiveX,

    /// <summary>Each top corner has its own height (<see cref="Block.Tops"/>): a surface draped over the ground.</summary>
    PerCorner,
}

/// <summary>
/// One gray-box primitive turned by <see cref="Yaw"/> radians around the vertical axis
/// through its center. Its shape depends on <see cref="Rise"/>:
/// <list type="bullet">
/// <item>no rise: a box filling <see cref="Bounds"/>;</item>
/// <item>a rise toward one side: a wedge, flat underneath, whose top climbs from
/// Bounds.Min.Y on one side to Bounds.Max.Y on the side named by the rise (ramps, stairs);</item>
/// <item><see cref="RampRise.PerCorner"/>: a draped slab whose four top corners sit at
/// <see cref="Tops"/> (X, Y, Z, W in corner order) with the underside <see cref="Thickness"/>
/// below (every paved surface: streets, sidewalks, verges, junction pads, highway decks).</item>
/// </list>
/// The top of a non-flat block is two triangles, corners (0, 1, 2) and (0, 2, 3).
/// </summary>
/// <param name="Style">Which variant of its kind to draw: a shade for buildings, a color for signs, awnings, shacks and containers.</param>
public readonly record struct Block(
    Aabb Bounds, BlockKind Kind, RampRise Rise = RampRise.None, float Yaw = 0f, float Thickness = 0f, Vector4 Tops = default, byte Style = 0)
{
    /// <summary>
    /// A slab draped over a height surface: each top corner sits at <paramref name="heightAt"/>
    /// of that corner plus <paramref name="lift"/>, the underside <paramref name="thickness"/> below.
    /// </summary>
    public static Block Draped(Obb2 footprint, Func<Vector2, float> heightAt, float lift, float thickness, BlockKind kind)
    {
        var c = footprint.Corners();
        return Draped(footprint, new Vector4(heightAt(c[0]) + lift, heightAt(c[1]) + lift, heightAt(c[2]) + lift, heightAt(c[3]) + lift),
            thickness, kind);
    }

    /// <summary>A draped slab whose top corners (in <see cref="Obb2.Corners"/> order) sit at <paramref name="tops"/>.</summary>
    public static Block Draped(Obb2 footprint, Vector4 tops, float thickness, BlockKind kind)
    {
        float low = MathF.Min(MathF.Min(tops.X, tops.Y), MathF.Min(tops.Z, tops.W));
        float high = MathF.Max(MathF.Max(tops.X, tops.Y), MathF.Max(tops.Z, tops.W));
        return FromFootprint(footprint, low - thickness, high, kind) with
        {
            Rise = RampRise.PerCorner, Thickness = thickness, Tops = tops,
        };
    }

    /// <summary>A block standing on an oriented footprint, from <paramref name="minY"/> to <paramref name="maxY"/>.</summary>
    public static Block FromFootprint(Obb2 footprint, float minY, float maxY, BlockKind kind)
    {
        var half = footprint.HalfExtents;
        var bounds = new Aabb(
            new Vector3(footprint.Center.X - half.X, minY, footprint.Center.Y - half.Y),
            new Vector3(footprint.Center.X + half.X, maxY, footprint.Center.Y + half.Y));
        return new Block(bounds, kind, RampRise.None, footprint.Yaw);
    }

    /// <summary>Whether this is a draped slab (see <see cref="Draped"/>), whose underside follows its top.</summary>
    public bool IsDraped => Rise == RampRise.PerCorner;

    /// <summary>
    /// Top height at a footprint corner, in the local corner order of <see cref="Obb2.Corners"/>:
    /// (-x,-z), (+x,-z), (+x,+z), (-x,+z).
    /// </summary>
    public float TopAt(int corner)
    {
        if (Rise == RampRise.PerCorner)
        {
            return corner switch { 0 => Tops.X, 1 => Tops.Y, 2 => Tops.Z, _ => Tops.W };
        }

        bool high = Rise switch
        {
            RampRise.TowardNegativeZ => corner is 0 or 1,
            RampRise.TowardPositiveZ => corner is 2 or 3,
            RampRise.TowardNegativeX => corner is 0 or 3,
            RampRise.TowardPositiveX => corner is 1 or 2,
            _ => true,
        };

        return high ? Bounds.Max.Y : Bounds.Min.Y;
    }

    /// <summary>Underside height at a footprint corner (same order as <see cref="TopAt"/>).</summary>
    public float BottomAt(int corner) => IsDraped ? TopAt(corner) - Thickness : Bounds.Min.Y;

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

/// <summary>What the renderer needs to know about block kinds.</summary>
public static class BlockKinds
{
    /// <summary>
    /// Kinds that always rest on the ground, on paving or on other blocks, so their undersides are never
    /// seen: the renderer gives them none, drawn or solid. A kind that can hang in the air or be seen from
    /// below stays out of this list (<c>NothingRestingHangsInTheAir</c> checks).
    /// </summary>
    public static bool RestsOnGround(BlockKind kind) => kind is BlockKind.Ground or BlockKind.Road or BlockKind.Sidewalk
        or BlockKind.ParkingLot or BlockKind.ParkingMarking or BlockKind.Stairs or BlockKind.RetainingWall or BlockKind.Median
        or BlockKind.Lane or BlockKind.Rubble or BlockKind.Fence or BlockKind.Column or BlockKind.Shed or BlockKind.Stack or BlockKind.Tank
        or BlockKind.Paving or BlockKind.Wreck or BlockKind.Stall or BlockKind.Water;
}
