using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find (Residential): sports cages and community gardens.
public sealed partial class CityGenerator
{
    /// <summary>How far the ground under a sports cage may fall: its court is level, at the highest point.</summary>
    private const float SportsCageRelief = 1.2f;

    /// <summary>A basketball court in a tall cage: level, on a walled base, with court paint, lines, a hoop at each end,
    /// floodlights in the corners, a bench, steps up from the gate.</summary>
    private void AddSportsCage(List<Block> blocks, Obb2 lot, Vector2 toward, ref Rng rng)
    {
        // Work in a frame whose +Y is the front (the gate side).
        var ax = Vector2.Dot(lot.AxisZ, toward);
        var ay = Vector2.Dot(lot.AxisX, toward);
        var facing = MathF.Abs(ax) >= MathF.Abs(ay) ? lot.AxisZ * MathF.Sign(ax) : lot.AxisX * MathF.Sign(ay);
        var h0 = lot.HalfExtents;
        var h = MathF.Abs(ax) >= MathF.Abs(ay) ? h0 : new Vector2(h0.Y, h0.X);
        var frame = new Obb2(lot.Center, h, MathF.Atan2(-facing.X, facing.Y));

        // The court is level at the highest ground, on a concrete base walled where the ground falls away;
        // steps up from the gate where it stands above the ground there, behind the fence.
        var (low, high) = Terrain.RangeUnder(frame);
        float level = high + PavingLift;
        var gate = frame.ToWorld(new Vector2(0f, h.Y - 0.3f));
        float rise = level - Terrain.SurfaceAt(gate);
        int steps = rise > 0.12f ? Math.Max(1, (int)MathF.Round(rise / StairRiser)) : 0;
        float front = steps > 0 ? h.Y - 0.25f - steps * StairTread : h.Y - 0.02f;   // the base's front edge (local y)
        var floor = Local(frame, -h.X + 0.02f, h.X - 0.02f, -h.Y + 0.02f, front);
        Add(blocks, floor, low - FoundationDepth, level, BlockKind.RetainingWall);
        if (steps > 0)
        {
            var flight = Local(frame, -1.1f, 1.1f, front, h.Y - 0.25f);
            AddStairsIn(blocks, frame, -1.1f, 1.1f, front, h.Y - 0.25f, Terrain.RangeUnder(flight).Low, level, towardPositiveZ: false);
            if (rise > 0.3f) AddRailingWithGap(blocks, frame, -h.X + 0.25f, h.X - 0.25f, front - 0.13f, front - 0.05f, level, 0f, 1.3f);
        }

        AddFence(blocks, frame, facing, gate: 2.4f, top: level + 4f);

        float cx = h.X - 1.2f, cy = (front + h.Y) * 0.5f - 1.2f;
        float shift = (front - h.Y) * 0.5f;    // the court centered on the base, not the lot
        float courtTop = level + 0.01f;
        for (float x0 = -cx; x0 < cx - 0.01f; x0 += 8f)
        for (float y0 = -cy; y0 < cy - 0.01f; y0 += 8f)
        {
            Add(blocks, Local(frame, x0, MathF.Min(x0 + 8f, cx), y0 + shift, MathF.Min(y0 + 8f, cy) + shift), level - 0.01f, courtTop,
                BlockKind.Paving, CourtPaving);
        }

        // Lines a hair over the paint: the edge and the middle.
        void Line(float x0, float x1, float y0, float y1)
        {
            Add(blocks, Local(frame, x0, x1, y0 + shift, y1 + shift), courtTop + 0.002f, courtTop + 0.012f, BlockKind.Railing);
        }

        float e = 0.3f, w = 0.08f;
        Line(-cx + e, cx - e, -cy + e, -cy + e + w);
        Line(-cx + e, cx - e, cy - e - w, cy - e);
        Line(-cx + e, -cx + e + w, -cy + e + w, cy - e - w);
        Line(cx - e - w, cx - e, -cy + e + w, cy - e - w);

        // Hoops at the ends of the long side.
        bool alongY = cy >= cx;
        if (alongY) Line(-cx + e + w, cx - e - w, -w * 0.5f, w * 0.5f);
        else Line(-w * 0.5f, w * 0.5f, -cy + e + w, cy - e - w);
        var middle = frame.ToWorld(new Vector2(0f, shift));
        foreach (float s in new[] { -1f, 1f })
        {
            var at = frame.ToWorld(alongY ? new Vector2(0f, s * (cy - 0.1f) + shift) : new Vector2(s * (cx - 0.1f), shift));
            AddHoop(blocks, at, middle - at, courtTop);
        }

        // Floodlights in the corners, on the base.
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sy in new[] { -1f, 1f })
        {
            float py = sy > 0f ? front - 0.5f : -h.Y + 0.5f;
            var pole = Local(frame, sx * (h.X - 0.5f) - 0.15f, sx * (h.X - 0.5f) + 0.15f, py - 0.15f, py + 0.15f);
            Add(blocks, pole, Terrain.RangeUnder(pole).Low - 0.2f, level + 8f, BlockKind.Stack);
            Add(blocks, Local(frame, sx * (h.X - 0.5f) - 0.5f, sx * (h.X - 0.5f) + 0.5f, py - 0.25f, py + 0.25f),
                level + 8f, level + 8.4f, BlockKind.Sign, ColdLight);
        }

        // A bench beside the court along a long side, facing it (if there is room between court and cage).
        if (rng.Chance(0.7f) && (alongY ? h.X - cx : h.Y - cy) >= 1.1f && alongY)
        {
            float side = rng.Chance(0.5f) ? 1f : -1f;
            var at = frame.ToWorld(new Vector2(side * (h.X - 0.62f), shift));
            float yaw = frame.Yaw + (side > 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f);
            AddBench(blocks, at, yaw, level);
        }
    }

    /// <summary>A basketball hoop: a pole at <paramref name="at"/>, an arm, a backboard and a rim reaching toward <paramref name="toward"/>.</summary>
    private void AddHoop(List<Block> blocks, Vector2 at, Vector2 toward, float? floor = null)
    {
        var d = Vector2.Normalize(toward);
        var hoop = new Obb2(at, Vector2.One, MathF.Atan2(-d.X, d.Y)); // local +Y toward the court
        var pole = Local(hoop, -0.08f, 0.08f, -0.08f, 0.08f);
        var (low, high) = Terrain.RangeUnder(Local(hoop, -0.9f, 0.9f, -0.1f, 1.2f));
        float g = floor ?? high + PavingLift;
        Add(blocks, pole, low - 0.2f, g + 3.3f, BlockKind.Column);
        Add(blocks, Local(hoop, -0.06f, 0.06f, 0.08f, 0.6f), g + 3.2f, g + 3.3f, BlockKind.Machine, 1);
        Add(blocks, Local(hoop, -0.9f, 0.9f, 0.6f, 0.66f), g + 2.85f, g + 3.9f, BlockKind.Machine, 2);
        Add(blocks, Local(hoop, -0.23f, 0.23f, 0.66f, 1.12f), g + 3.03f, g + 3.07f, BlockKind.Railing);
    }

    /// <summary>Raised beds in rows with paths between, some with a trellis; a shed and a water tank at the back, a compost heap, a tree by the gate.</summary>
    private void AddGardens(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, front, gate: 2f, height: 1.4f);
        var taken = new List<Obb2>();

        float side = rng.Chance(0.5f) ? 1f : -1f;
        if (h.X >= 6f && h.Y >= 5f)
        {
            var shed = Between(frame, side * (h.X - 0.5f), side * (h.X - 3f), -h.Y + 0.5f, -h.Y + 2.6f);
            taken.Add(shed.Shrink(-0.5f));
            float floor = Terrain.RangeUnder(shed).Low - 0.1f;
            Add(blocks, shed, floor, Terrain.RangeUnder(shed).High + 2.4f, BlockKind.Shack, (byte)rng.Range(0, 6));
            var tank = frame.ToWorld(new Vector2(side * (h.X - 4.2f), -h.Y + 1.5f));
            taken.Add(new Obb2(tank, new Vector2(1.5f), frame.Yaw));
            AddTank(blocks, tank, 0.9f, 2.2f, frame.Yaw);

            var heap = Between(frame, -side * (h.X - 0.6f), -side * (h.X - 2.4f), -h.Y + 0.6f, -h.Y + 2f);
            taken.Add(heap.Shrink(-0.3f));
            float hl = Terrain.RangeUnder(heap).Low - 0.3f;
            Add(blocks, heap, hl, hl + 1.2f, BlockKind.Rubble);
        }

        if (h.X >= 5f && h.Y >= 6f)
        {
            var at = frame.ToWorld(new Vector2(-side * (h.X - 2.4f), h.Y - 2.4f));
            taken.Add(new Obb2(at, new Vector2(2.3f), frame.Yaw));
            AddTree(blocks, at, frame.Yaw, ref rng, scale: 0.8f);
        }

        // Beds 1.2 m deep with 1 m paths, as long as fits (up to 4 m), the middle path to the gate kept clear.
        taken.Add(Local(frame, -1f, 1f, -h.Y, h.Y));
        float length = MathF.Min(4f, h.X - 1.8f);
        for (float y = -h.Y + 1f; y + 1.2f <= h.Y - 1.2f; y += 2.2f)
        for (float x = -h.X + 0.8f; x + length <= h.X - 0.8f; x += length + 1f)
        {
            var bed = Local(frame, x, x + length, y, y + 1.2f);
            if (taken.Any(t => t.Overlaps(bed, 0f))) continue;
            var (low, high) = Terrain.RangeUnder(bed);
            float top = high + 0.45f;
            Add(blocks, bed, low - 0.1f, top, BlockKind.Median);
            if (rng.Chance(0.3f))
            {
                // A trellis: two posts and a bar along the bed.
                foreach (float px in new[] { x + 0.3f, x + length - 0.3f })
                {
                    Add(blocks, Local(frame, px - 0.04f, px + 0.04f, y + 0.56f, y + 0.64f), top - 0.1f, top + 1.6f, BlockKind.Railing);
                }

                Add(blocks, Local(frame, x + 0.2f, x + length - 0.2f, y + 0.57f, y + 0.63f), top + 1.6f, top + 1.66f, BlockKind.Railing);
            }
        }
    }
}
