using System.Numerics;

namespace Deniable.Generation;

// The shapes every builder makes its blocks with: boxes in a frame (Local, Between, Add, Stand), slabs draped over a
// height surface (AddDraped), paving, and the shared styles (paving, monument finishes, lights).
public sealed partial class CityGenerator
{
    // ---- styles and measures

    /// <summary>Paving lies this far above the ground: 1 cm under the natural surface, so between the ground and every street layer.</summary>
    private const float PavingLift = 0.07f;

    private const float PavingThickness = 0.6f;

    /// <summary>Paving styles.</summary>
    private const byte ConcretePaving = 0, StonePaving = 1, TilePaving = 2, BrickPaving = 3, DirtPaving = 4, CourtPaving = 5;

    /// <summary>Monument styles (see <see cref="BlockKind.Monument"/>).</summary>
    private const byte Concrete = 0, Bronze = 1, Lacquer = 2, DarkRoof = 3;

    /// <summary>Sign colors used for lights (see the renderer's neon palette): cold cyan, warm amber.</summary>
    private const byte ColdLight = 1, WarmLight = 2;

    /// <summary>Largest side of one draped tile.</summary>
    private const float MaxDrapedTile = 8f;

    /// <summary>Draped tiles are split until their flat triangles stay this close to the surface everywhere...</summary>
    private const float DrapeTolerance = 0.004f;

    /// <summary>...or until they are this small.</summary>
    private const float MinDrapedTile = 0.5f;

    // ---- frames: boxes placed in a footprint's local axes

    /// <summary>A box in <paramref name="frame"/>'s local coordinates (x along it, z across), turned with it.</summary>
    private static Obb2 Local(Obb2 frame, float x0, float x1, float z0, float z1) =>
        new(frame.ToWorld(new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f)), new Vector2((x1 - x0) * 0.5f, (z1 - z0) * 0.5f), frame.Yaw);

    /// <summary>Like <see cref="Local"/>, whichever way round the bounds are given.</summary>
    private static Obb2 Between(Obb2 frame, float xa, float xb, float za, float zb) =>
        Local(frame, MathF.Min(xa, xb), MathF.Max(xa, xb), MathF.Min(za, zb), MathF.Max(za, zb));

    /// <summary>The box turned so its local +Y side faces <paramref name="front"/> (the same rectangle).</summary>
    private static Obb2 Facing(Obb2 box, Vector2 front) => FrontSign(box, front) > 0f ? box : box with { Yaw = box.Yaw + MathF.PI };

    /// <summary>+1 if the box's local +Y side faces <paramref name="front"/>, otherwise -1.</summary>
    private static float FrontSign(Obb2 box, Vector2 front) => Vector2.Dot(box.AxisZ, front) >= 0f ? 1f : -1f;

    // ---- blocks

    private static void Add(List<Block> blocks, Obb2 footprint, float bottom, float top, BlockKind kind, byte style = 0) =>
        blocks.Add(Block.FromFootprint(footprint, bottom, top, kind) with { Style = style });

    /// <summary>A box standing on the ground, sunk a little into it, <paramref name="height"/> above its highest point.</summary>
    private void Stand(List<Block> blocks, Obb2 footprint, float height, BlockKind kind, byte style = 0)
    {
        var (low, high) = Terrain.RangeUnder(footprint);
        Add(blocks, footprint, low - 0.15f, high + PavingLift + height, kind, style);
    }

    private static float Snap(float value, float step) => MathF.Round(value / step) * step;

    // ---- draped slabs

    /// <summary>
    /// A slab draped over a height surface, split into tiles of at most <see cref="MaxDrapedTile"/>,
    /// and smaller where the surface curves, until every tile's top (two flat triangles) stays
    /// within <see cref="DrapeTolerance"/> of the surface. Overlapping paving (crossing streets,
    /// junction pads, sidewalks under roads) is then always within a centimeter of the same
    /// height, so the few centimeters between layers (road over sidewalk over ground) keep each
    /// one hidden under the next.
    /// </summary>
    private static void AddDraped(List<Block> blocks, Obb2 footprint, Func<Vector2, float> ground, float lift, BlockKind kind,
        float thickness = StreetSlabThickness)
    {
        var half = footprint.HalfExtents;
        int nx = Math.Max(1, (int)MathF.Ceiling(half.X * 2f / MaxDrapedTile));
        int nz = Math.Max(1, (int)MathF.Ceiling(half.Y * 2f / MaxDrapedTile));
        var tileHalf = new Vector2(half.X / nx, half.Y / nz);

        for (int z = 0; z < nz; z++)
        for (int x = 0; x < nx; x++)
        {
            var local = new Vector2(-half.X + tileHalf.X * (2 * x + 1), -half.Y + tileHalf.Y * (2 * z + 1));
            AddDrapedTile(blocks, new Obb2(footprint.ToWorld(local), tileHalf, footprint.Yaw), ground, lift, kind, thickness);
        }
    }

    private static void AddDrapedTile(List<Block> blocks, Obb2 tile, Func<Vector2, float> ground, float lift, BlockKind kind,
        float thickness)
    {
        var half = tile.HalfExtents;
        var c = tile.Corners();
        float h0 = ground(c[0]), h1 = ground(c[1]), h2 = ground(c[2]), h3 = ground(c[3]);
        bool canSplitX = half.X * 2f >= MinDrapedTile * 2f, canSplitZ = half.Y * 2f >= MinDrapedTile * 2f;
        if ((canSplitX || canSplitZ) && DrapeError(c, h0, h1, h2, h3, ground) > DrapeTolerance)
        {
            // Halve the long side (both, if the tile is about square).
            bool splitX = canSplitX && half.X >= half.Y * 0.7f;
            bool splitZ = canSplitZ && half.Y >= half.X * 0.7f;
            int nx = splitX ? 2 : 1, nz = splitZ ? 2 : 1;
            var subHalf = new Vector2(half.X / nx, half.Y / nz);
            for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                var local = new Vector2(-half.X + subHalf.X * (2 * x + 1), -half.Y + subHalf.Y * (2 * z + 1));
                AddDrapedTile(blocks, new Obb2(tile.ToWorld(local), subHalf, tile.Yaw), ground, lift, kind, thickness);
            }

            return;
        }

        blocks.Add(Block.Draped(tile, new Vector4(h0 + lift, h1 + lift, h2 + lift, h3 + lift), thickness, kind));
    }

    /// <summary>
    /// How far the tile's top, two flat triangles (0, 1, 2) and (0, 2, 3) through its corners,
    /// strays from the surface: checked at the middle of each side and at the center.
    /// </summary>
    private static float DrapeError(Vector2[] c, float h0, float h1, float h2, float h3, Func<Vector2, float> ground)
    {
        float error = MathF.Abs(ground((c[0] + c[2]) * 0.5f) - (h0 + h2) * 0.5f);
        error = MathF.Max(error, MathF.Abs(ground((c[0] + c[1]) * 0.5f) - (h0 + h1) * 0.5f));
        error = MathF.Max(error, MathF.Abs(ground((c[1] + c[2]) * 0.5f) - (h1 + h2) * 0.5f));
        error = MathF.Max(error, MathF.Abs(ground((c[2] + c[3]) * 0.5f) - (h2 + h3) * 0.5f));
        return MathF.Max(error, MathF.Abs(ground((c[3] + c[0]) * 0.5f) - (h3 + h0) * 0.5f));
    }

    // ---- paving

    /// <summary>Paving draped over the ground (see <see cref="PavingLift"/>).</summary>
    private void Pave(List<Block> blocks, Obb2 area, byte style)
    {
        int first = blocks.Count;
        AddDraped(blocks, area, Terrain.SurfaceAt, PavingLift, BlockKind.Paving, PavingThickness);
        for (int i = first; i < blocks.Count; i++) blocks[i] = blocks[i] with { Style = style };
    }

    /// <summary>The top of the paving at the highest point under a footprint.</summary>
    private float PavedTop(Obb2 footprint) => Terrain.RangeUnder(footprint).High + PavingLift;
}
