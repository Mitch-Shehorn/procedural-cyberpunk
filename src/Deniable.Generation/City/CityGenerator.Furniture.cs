using System.Numerics;

namespace Deniable.Generation;

// What every builder furnishes the city with: lamps, benches, planters and trees, railings with a way through, and
// stairs (single flights over a walkable slope, switchback stair cores).
public sealed partial class CityGenerator
{
    // ---- street furniture

    /// <summary>A lamp post with a lit head.</summary>
    private void AddLamp(List<Block> blocks, Vector2 at, float yaw, byte color, float height = 4.5f, float? floor = null)
    {
        var pole = new Obb2(at, new Vector2(0.09f), yaw);
        var (low, high) = Terrain.RangeUnder(pole);
        high = floor ?? high;
        Add(blocks, pole, low - 0.2f, high + height, BlockKind.Column);
        Add(blocks, new Obb2(at, new Vector2(0.3f, 0.18f), yaw), high + height, high + height + 0.22f, BlockKind.Sign, color);
    }

    /// <summary>A concrete bench whose seat faces along its local +Y, with a backrest behind it.</summary>
    private void AddBench(List<Block> blocks, Vector2 at, float yaw, float? floor = null)
    {
        var seat = new Obb2(at, new Vector2(0.9f, 0.22f), yaw);
        var (low, high) = Terrain.RangeUnder(seat);
        float top = (floor ?? high + PavingLift) + 0.45f;
        Add(blocks, seat, low - 0.15f, top, BlockKind.Monument, Concrete);
        Add(blocks, new Obb2(seat.ToWorld(new Vector2(0f, -0.28f)), new Vector2(0.85f, 0.06f), yaw), low - 0.15f, top + 0.45f, BlockKind.Monument, Concrete);
    }

    /// <summary>A square planter with a tree in it.</summary>
    private void AddPlanter(List<Block> blocks, Vector2 at, float half, float yaw, ref Rng rng, float scale = 1f, float? floor = null)
    {
        var box = new Obb2(at, new Vector2(half), yaw);
        float top = (floor ?? PavedTop(box)) + 0.6f;
        Add(blocks, box, Terrain.RangeUnder(box).Low - 0.15f, top, BlockKind.Median);
        AddTree(blocks, at, yaw, ref rng, top - 0.05f, scale);
    }

    /// <summary>
    /// A gray-box tree: a trunk and a crown of two squares turned 45° apart (an octagon) with a smaller one on
    /// top, reaching up to 2.75 m (times <paramref name="scale"/>) from the trunk. The crown starts at least
    /// 2.1 m over the ground under it, so people walk under it.
    /// </summary>
    private void AddTree(List<Block> blocks, Vector2 at, float yaw, ref Rng rng, float? standsOn = null, float scale = 1f)
    {
        var trunk = new Obb2(at, new Vector2(0.18f * scale), yaw);
        float r = rng.Range(1.4f, 2.1f) * scale;
        var crown = new Obb2(at, new Vector2(r * 0.924f), yaw);
        float bottom = standsOn ?? Terrain.RangeUnder(trunk).Low - 0.15f;
        float crownBottom = MathF.Max(Terrain.RangeUnder(crown).High + 2.1f, (standsOn ?? Terrain.RangeUnder(trunk).High) + rng.Range(1.9f, 2.9f) * scale);
        float crownTop = crownBottom + rng.Range(1.8f, 2.6f) * scale;
        byte leaves = (byte)rng.Range(1, 3);
        Add(blocks, trunk, bottom, crownBottom + 0.5f, BlockKind.Tree, 0);
        Add(blocks, crown, crownBottom, crownTop, BlockKind.Tree, leaves);
        Add(blocks, crown with { Yaw = yaw + MathF.PI / 4f }, crownBottom, crownTop, BlockKind.Tree, leaves);
        Add(blocks, new Obb2(at, new Vector2(r * 0.55f), yaw + MathF.PI / 8f), crownTop, crownTop + 0.8f * scale, BlockKind.Tree, leaves);
    }

    // ---- railings

    /// <summary>A railing along a frame's x from <paramref name="x0"/> to <paramref name="x1"/> (across from <paramref name="y0"/> to
    /// <paramref name="y1"/>), standing on <paramref name="floor"/>, with a gap <paramref name="gapHalf"/> either side of
    /// <paramref name="gapAt"/> (a way through: a gate, a bridge's landing).</summary>
    private static void AddRailingWithGap(List<Block> blocks, Obb2 frame, float x0, float x1, float y0, float y1, float floor, float gapAt, float gapHalf)
    {
        float g0 = gapAt - gapHalf, g1 = gapAt + gapHalf;
        if (g0 > x0 + 0.2f) Add(blocks, Local(frame, x0, MathF.Min(g0, x1), y0, y1), floor, floor + 1.05f, BlockKind.Railing);
        if (g1 < x1 - 0.2f) Add(blocks, Local(frame, MathF.Max(g1, x0), x1, y0, y1), floor, floor + 1.05f, BlockKind.Railing);
    }

    // ---- stairs

    private const float StairRiser = 0.2f;

    private const float StairWallThickness = 0.25f;

    private const float StairWallHeight = 1f;

    /// <summary>
    /// A staircase from <paramref name="low"/> to <paramref name="high"/> over the axis-aligned
    /// <paramref name="run"/>, climbing toward <paramref name="climb"/>: about 20 cm risers, drawn
    /// as solid steps (<see cref="BlockKind.Stairs"/>), with solid side walls if asked.
    ///
    /// People walk on a smooth slope instead (a wedge of <paramref name="slopeKind"/>, solid but
    /// not drawn), since the player cannot climb steps. It is shifted half a tread toward the
    /// foot so it runs through the middle of every riser: the steps stand at most half a riser
    /// above or below it.
    /// </summary>
    private static void AddStairs(List<Block> blocks, Rect2 run, float low, float high, RampRise climb, BlockKind slopeKind, bool walls)
    {
        bool alongX = climb is RampRise.TowardPositiveX or RampRise.TowardNegativeX;
        float sign = climb is RampRise.TowardPositiveX or RampRise.TowardPositiveZ ? 1f : -1f;
        float length = alongX ? run.MaxX - run.MinX : run.MaxZ - run.MinZ;
        float foot = alongX ? (sign > 0f ? run.MinX : run.MaxX) : (sign > 0f ? run.MinZ : run.MaxZ);
        float acrossMin = alongX ? run.MinZ : run.MinX, acrossMax = alongX ? run.MaxZ : run.MaxX;

        int steps = Math.Max(1, (int)MathF.Round((high - low) / StairRiser));
        float tread = length / steps, riser = (high - low) / steps;

        // From a to b along the climb (0 at the foot), and c to d across it.
        Rect2 Span(float a, float b, float c, float d)
        {
            float p = foot + sign * a, q = foot + sign * b;
            return alongX
                ? new Rect2(MathF.Min(p, q), c, MathF.Max(p, q), d)
                : new Rect2(c, MathF.Min(p, q), d, MathF.Max(p, q));
        }

        blocks.Add(new Block(Aabb.FromRect(Span(-tread * 0.5f, length - tread * 0.5f, acrossMin, acrossMax), low, high), slopeKind, climb));

        float inset = walls ? StairWallThickness : 0f;
        for (int k = 0; k < steps; k++)
        {
            var step = Span(k * tread, (k + 1) * tread, acrossMin + inset, acrossMax - inset);
            blocks.Add(new Block(Aabb.FromRect(step, low, low + (k + 1) * riser), BlockKind.Stairs));
        }

        if (!walls) return;

        foreach (var (c, d) in new[] { (acrossMin, acrossMin + inset), (acrossMax - inset, acrossMax) })
        {
            var strip = Span(0f, length, c, d);
            blocks.Add(new Block(Aabb.FromRect(strip, low, low + StairWallHeight), BlockKind.StairWall));
            blocks.Add(new Block(Aabb.FromRect(strip, low + StairWallHeight, high + StairWallHeight), BlockKind.StairWall, climb));
        }
    }

    /// <summary>Site stairs are steep: 20 cm risers on 25 cm treads, a flight of 20 between floors 4 m apart.</summary>
    private const float StairTread = 0.25f;

    /// <summary>Where a stair core's flights run in its frame: lanes 1.4 m wide from 0.8 m in from its -X side, 0.3 m apart...</summary>
    private const float StairLaneInset = 0.8f, StairLane = 1.4f, StairLaneGap = 0.3f;

    /// <summary>...from 1.5 m in from its -Y side, each flight 20 treads long (5 m).</summary>
    private const float StairBayStart = 1.5f, StairRun = 20f * StairTread;

    /// <summary>
    /// A staircase from <paramref name="low"/> to <paramref name="high"/> over the rectangle (x0..x1, z0..z1)
    /// of <paramref name="frame"/>, climbing along its local Z: the same as <see cref="AddStairs"/>, turned
    /// with the frame (about 20 cm risers drawn as steps over a smooth slope people walk on).
    /// </summary>
    private static void AddStairsIn(List<Block> blocks, Obb2 frame, float x0, float x1, float z0, float z1, float low, float high, bool towardPositiveZ)
    {
        float sign = towardPositiveZ ? 1f : -1f;
        float length = z1 - z0;
        float foot = towardPositiveZ ? z0 : z1;
        int steps = Math.Max(1, (int)MathF.Round((high - low) / StairRiser));
        float tread = length / steps, riser = (high - low) / steps;

        Obb2 Span(float a, float b)
        {
            float p = foot + sign * a, q = foot + sign * b;
            return Local(frame, x0, x1, MathF.Min(p, q), MathF.Max(p, q));
        }

        var climb = towardPositiveZ ? RampRise.TowardPositiveZ : RampRise.TowardNegativeZ;
        blocks.Add(Block.FromFootprint(Span(-tread * 0.5f, length - tread * 0.5f), low, high, BlockKind.EntranceStairs) with { Rise = climb });
        for (int k = 0; k < steps; k++)
        {
            blocks.Add(Block.FromFootprint(Span(k * tread, (k + 1) * tread), low, low + (k + 1) * riser, BlockKind.Stairs));
        }
    }

    /// <summary>
    /// Switchback stairs through a stack of floor slabs, used by construction sites and megastructures' stair
    /// towers: two lanes side by side at the frame's -X end, flights alternating between them (A climbs toward
    /// +Y, B back toward -Y) so each starts where the one before arrived; flight k runs from
    /// <paramref name="levels"/>[k] to [k + 1] (any rise: the treads share the run). Every slab above the first
    /// covers the frame, holed over the flight arriving from below and railed round the hole except where people
    /// step off. The first level's floor is left to the caller. The frame needs 1.5 m landings past the lanes'
    /// ends (8.2 m deep at least) and 4.3 m for the lanes across.
    /// </summary>
    private static void AddStairCore(List<Block> blocks, Obb2 frame, IReadOnlyList<float> levels, BlockKind slab)
    {
        var s = frame.HalfExtents;
        float ax0 = -s.X + StairLaneInset, ax1 = ax0 + StairLane, bx0 = ax1 + StairLaneGap, bx1 = bx0 + StairLane;
        float ya = -s.Y + StairBayStart, yb = ya + StairRun;
        for (int k = 0; k + 1 < levels.Count; k++)
        {
            bool laneA = k % 2 == 0;
            AddStairsIn(blocks, frame, laneA ? ax0 : bx0, laneA ? ax1 : bx1, ya, yb, levels[k], levels[k + 1], towardPositiveZ: laneA);
        }

        for (int k = 1; k < levels.Count; k++)
        {
            bool fromA = (k - 1) % 2 == 0;
            float hx0 = fromA ? ax0 : bx0, hx1 = fromA ? ax1 : bx1;
            float top = levels[k], bottom = top - 0.3f;
            Add(blocks, Local(frame, -s.X, hx0, -s.Y, s.Y), bottom, top, slab);
            Add(blocks, Local(frame, hx1, s.X, -s.Y, s.Y), bottom, top, slab);
            Add(blocks, Local(frame, hx0, hx1, -s.Y, ya), bottom, top, slab);
            Add(blocks, Local(frame, hx0, hx1, yb, s.Y), bottom, top, slab);

            float rail = top + 1.05f;
            Add(blocks, Local(frame, hx0 - 0.15f, hx0 - 0.05f, ya, yb), top, rail, BlockKind.Railing);
            Add(blocks, Local(frame, hx1 + 0.05f, hx1 + 0.15f, ya, yb), top, rail, BlockKind.Railing);
            // The flight from A arrives at yb, from B at ya: rail the other end.
            if (fromA) Add(blocks, Local(frame, hx0 - 0.15f, hx1 + 0.15f, ya - 0.15f, ya - 0.05f), top, rail, BlockKind.Railing);
            else Add(blocks, Local(frame, hx0 - 0.15f, hx1 + 0.15f, yb + 0.05f, yb + 0.15f), top, rail, BlockKind.Railing);
        }
    }
}
