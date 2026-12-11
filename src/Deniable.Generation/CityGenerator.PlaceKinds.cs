using System.Numerics;

namespace Deniable.Generation;

// More places to find (planned in CityGenerator.Places.cs): sports cages and community gardens in
// Residential, night markets in Market, substations and truck depots in Industrial, camps in the
// Slag. Shared pieces (hoops, lantern strings, trucks) are used by the older places too.
public sealed partial class CityGenerator
{
    // ---- sports cages

    /// <summary>How far the ground under a sports cage may fall: its court is level, at the highest point.</summary>
    private const float SportsCageRelief = 1.2f;

    /// <summary>A basketball court in a tall cage: level, on a walled base, with court paint, lines, a hoop at each end,
    /// floodlights in the corners, a bench, steps up from the gate.</summary>
    private void AddSportsCage(List<Block> blocks, Obb2 lot, Vector2 toward, Rng rng)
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
            if (rise > 0.3f) AddRailingWithGapAt(blocks, frame, -h.X + 0.25f, h.X - 0.25f, front - 0.13f, front - 0.05f, level, 0f, 1.3f);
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

    /// <summary>A railing from x0 to x1 (between y0 and y1 of the frame) on a floor, with a gap of <paramref name="half"/> either side of <paramref name="gapAt"/>.</summary>
    private static void AddRailingWithGapAt(List<Block> blocks, Obb2 frame, float x0, float x1, float y0, float y1, float floor, float gapAt, float half)
    {
        if (gapAt - half > x0 + 0.2f) Add(blocks, Local(frame, x0, gapAt - half, y0, y1), floor, floor + 1.05f, BlockKind.Railing);
        if (gapAt + half < x1 - 0.2f) Add(blocks, Local(frame, gapAt + half, x1, y0, y1), floor, floor + 1.05f, BlockKind.Railing);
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

    // ---- community gardens

    /// <summary>Raised beds in rows with paths between, some with a trellis; a shed and a water tank at the back, a compost heap, a tree by the gate.</summary>
    private void AddGardens(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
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
            AddTree(blocks, at, frame.Yaw, rng, scale: 0.8f);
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

    // ---- night markets

    /// <summary>Food stalls down both sides facing in, a line of tables with stools down the middle, strings of lights across, a lit gate.</summary>
    private void AddNightMarket(List<Block> blocks, Obb2 frame, Rng rng)
    {
        var h = frame.HalfExtents;
        Pave(blocks, frame, TilePaving);

        // The gate: two red posts and a lit banner between them.
        float gx = MathF.Min(h.X - 0.6f, 3.2f), gy = h.Y - 0.6f;
        float g = PavedTop(Local(frame, -gx, gx, gy - 0.3f, gy + 0.3f));
        foreach (float sx in new[] { -1f, 1f })
        {
            var post = Local(frame, sx * gx - 0.2f, sx * gx + 0.2f, gy - 0.2f, gy + 0.2f);
            Add(blocks, post, Terrain.RangeUnder(post).Low - 0.2f, g + 4.2f, BlockKind.Monument, Lacquer);
        }

        Add(blocks, Local(frame, -gx + 0.2f, gx - 0.2f, gy - 0.06f, gy + 0.06f), g + 3.2f, g + 4f, BlockKind.Sign, (byte)rng.Range(0, 6));

        // Stalls down the sides, in a frame turned so the stalls face across the market.
        var across = new Obb2(frame.Center, new Vector2(h.Y, h.X), frame.Yaw + MathF.PI * 0.5f); // local y = -(frame x), local x = frame y
        foreach (float s in h.X >= 4.6f ? new[] { -1f, 1f } : new[] { -1f })
        {
            for (float y = -h.Y + 1.5f; y + 1.3f <= h.Y - 2.2f; y += 2.8f)
            {
                AddStall(blocks, across, y, s * (h.X - 1.2f), -s, rng);
            }
        }

        // Tables down the middle, if the aisles either side stay 1 m wide.
        if (h.X >= 4.6f)
        {
            for (float y = -h.Y + 1.6f; y <= h.Y - 3.4f; y += 2.6f)
            {
                AddTable(blocks, frame, 0f, y, rng);
            }
        }

        // Strings of lights across, from posts behind the stalls, above the canopies.
        for (float y = -h.Y + 1.2f; y <= h.Y - 1.8f; y += rng.Range(4f, 6f))
        {
            AddLanternString(blocks, frame, y, h.X - 0.12f, rng, 3.4f);
        }
    }

    /// <summary>A table with four stools round it, at (<paramref name="cx"/>, <paramref name="cy"/>) in the frame.</summary>
    private void AddTable(List<Block> blocks, Obb2 frame, float cx, float cy, Rng rng)
    {
        var table = Local(frame, cx - 0.6f, cx + 0.6f, cy - 0.45f, cy + 0.45f);
        var (low, high) = Terrain.RangeUnder(Local(frame, cx - 1.15f, cx + 1.15f, cy - 1f, cy + 1f));
        float floor = high + PavingLift;
        Add(blocks, table, low - 0.1f, floor + 0.75f, BlockKind.Stall, (byte)rng.Range(0, 6));
        byte stools = (byte)rng.Range(0, 6);
        foreach (var at in new[] { new Vector2(cx - 0.95f, cy), new Vector2(cx + 0.95f, cy), new Vector2(cx, cy - 0.8f), new Vector2(cx, cy + 0.8f) })
        {
            Add(blocks, Local(frame, at.X - 0.17f, at.X + 0.17f, at.Y - 0.17f, at.Y + 0.17f), low - 0.1f, floor + 0.45f, BlockKind.Stall, stools);
        }
    }

    /// <summary>
    /// A string of lights across the frame at <paramref name="y"/>: posts at ±<paramref name="reach"/>, a wire
    /// <paramref name="height"/> over the highest ground under it, lanterns hanging from it (bottoms 2 m up or more).
    /// </summary>
    private void AddLanternString(List<Block> blocks, Obb2 frame, float y, float reach, Rng rng, float height = 2.9f)
    {
        var strip = Local(frame, -reach, reach, y - 0.3f, y + 0.3f);
        var (low, high) = Terrain.RangeUnder(strip);
        float wire = high + PavingLift + height;
        foreach (float x in new[] { -reach, reach })
        {
            Add(blocks, Local(frame, x - 0.06f, x + 0.06f, y - 0.06f, y + 0.06f), low - 0.1f, wire + 0.2f, BlockKind.Column);
        }

        Add(blocks, Local(frame, -reach, reach, y - 0.015f, y + 0.015f), wire, wire + 0.04f, BlockKind.Railing);
        byte[] colors = { 0, 2, 5 };
        for (float x = -reach + 0.6f; x <= reach - 0.6f; x += 1.1f)
        {
            Add(blocks, Local(frame, x - 0.12f, x + 0.12f, y - 0.12f, y + 0.12f), wire - 0.28f, wire, BlockKind.Sign, colors[rng.Range(0, colors.Length)]);
        }
    }

    // ---- substations

    /// <summary>Transformers on pads in rows, each row under a steel gantry with insulators hanging to them, a control hut by the gate, warning signs on the fence.</summary>
    private void AddSubstation(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, front, gate: 4f, height: 2.6f);

        float side = rng.Chance(0.5f) ? 1f : -1f;
        var hut = Between(frame, side * (h.X - 0.6f), side * (h.X - 4.2f), h.Y - 3.6f, h.Y - 0.8f);
        var (hutLow, hutHigh) = Terrain.RangeUnder(hut);
        Add(blocks, hut, hutLow - 0.1f, hutHigh + 3f, BlockKind.Shack, 1);
        Add(blocks, Between(frame, side * (h.X - 2f), side * (h.X - 2.6f), h.Y - 0.8f, h.Y - 0.76f), hutHigh + 2.2f, hutHigh + 2.5f, BlockKind.Sign, WarmLight);

        for (float y = -h.Y + 1.6f; y <= h.Y - 6f; y += 4.6f)
        {
            float beamY = y + 1.4f;
            var row = Local(frame, -h.X + 1f, h.X - 1f, y - 1f, beamY + 0.4f);
            var (low, high) = Terrain.RangeUnder(row);
            float beam = high + 7f;

            for (float x = -h.X + 2.4f; x <= h.X - 2.4f; x += 4f)
            {
                var pad = Local(frame, x - 1.1f, x + 1.1f, y - 0.9f, y + 0.9f);
                var (pl, ph) = Terrain.RangeUnder(pad);
                float top = ph + 0.2f;
                Add(blocks, pad, pl - 0.2f, top, BlockKind.Monument, Concrete);
                Add(blocks, Local(frame, x - 0.8f, x + 0.8f, y - 0.6f, y + 0.6f), top, top + 2.2f, BlockKind.Machine, 0);
                foreach (float fx in new[] { -0.5f, 0f, 0.5f })
                {
                    Add(blocks, Local(frame, x + fx - 0.04f, x + fx + 0.04f, y + 0.6f, y + 0.85f), top + 0.2f, top + 1.9f, BlockKind.Machine, 0);
                    Add(blocks, Local(frame, x + fx - 0.04f, x + fx + 0.04f, y - 0.85f, y - 0.6f), top + 0.2f, top + 1.9f, BlockKind.Machine, 0);
                    Add(blocks, Local(frame, x + fx - 0.08f, x + fx + 0.08f, y - 0.08f, y + 0.08f), top + 2.2f, top + 2.9f, BlockKind.Machine, 2);
                }

                // Insulators hanging from the gantry beam over the transformer.
                Add(blocks, Local(frame, x - 0.07f, x + 0.07f, beamY - 0.07f, beamY + 0.07f), beam - 1.6f, beam, BlockKind.Machine, 2);
            }

            foreach (float sx in new[] { -1f, 1f })
            {
                var post = Local(frame, sx * (h.X - 1.2f) - 0.2f, sx * (h.X - 1.2f) + 0.2f, beamY - 0.2f, beamY + 0.2f);
                Add(blocks, post, Terrain.RangeUnder(post).Low - 0.2f, beam, BlockKind.Machine, 1);
            }

            Add(blocks, Local(frame, -h.X + 1f, h.X - 1f, beamY - 0.15f, beamY + 0.15f), beam, beam + 0.4f, BlockKind.Machine, 1);
        }

        // Warning signs on the front fence, either side of the gate.
        foreach (float sx in new[] { -1f, 1f })
        {
            var sign = Local(frame, sx * 3f - 0.3f, sx * 3f + 0.3f, h.Y - 0.04f, h.Y + 0.02f);
            float bottom = Terrain.RangeUnder(sign).High + 1.1f;
            Add(blocks, sign, bottom, bottom + 0.5f, BlockKind.Sign, WarmLight);
        }
    }

    // ---- truck depots

    /// <summary>Trucks parked at the back (containers, box trailers or bare chassis), a fuel canopy over two pump islands, an office.</summary>
    private void AddTruckDepot(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, front, gate: 8f);
        Pave(blocks, frame, ConcretePaving);

        if (h.Y >= 12.5f)
        {
            // Nose out, side by side along the back.
            for (float x = -h.X + 1.8f; x <= h.X - 1.8f; x += 3.6f)
            {
                if (!rng.Chance(0.75f)) continue;
                AddTruck(blocks, frame.ToWorld(new Vector2(x, -h.Y + 8.3f)), frame.Yaw, rng);
            }
        }
        else
        {
            // Parked along the back, end to end.
            for (float x = -h.X + 1f; x + 15f <= h.X - 1f; x += 15.6f)
            {
                if (!rng.Chance(0.8f)) continue;
                AddTruck(blocks, frame.ToWorld(new Vector2(x + 7.5f, -h.Y + 2f)), frame.Yaw - MathF.PI * 0.5f, rng);
            }
        }

        // The fuel canopy on one side of the way in, the office on the other.
        float side = rng.Chance(0.5f) ? 1f : -1f;
        float cx = side * (h.X - 6.5f), y0 = h.Y - 7.5f, y1 = h.Y - 2.5f;
        var canopy = Local(frame, cx - 5f, cx + 5f, y0, y1);
        float roof = Terrain.RangeUnder(canopy).High + PavingLift + 4.6f;
        Add(blocks, canopy, roof, roof + 0.4f, BlockKind.Roof, 0);
        foreach (float px in new[] { cx - 4.5f, cx + 4.5f })
        foreach (float py in new[] { y0 + 0.5f, y1 - 0.5f })
        {
            var post = Local(frame, px - 0.2f, px + 0.2f, py - 0.2f, py + 0.2f);
            Add(blocks, post, Terrain.RangeUnder(post).Low - 0.2f, roof, BlockKind.Column);
        }

        Add(blocks, Local(frame, cx - 4.9f, cx + 4.9f, y1 - 0.06f, y1), roof - 0.25f, roof, BlockKind.Sign, (byte)rng.Range(0, 6));
        foreach (float ix in new[] { cx - 2f, cx + 2f })
        {
            var island = Local(frame, ix - 0.4f, ix + 0.4f, y0 + 1f, y1 - 1f);
            var (low, high) = Terrain.RangeUnder(island);
            float top = high + PavingLift + 0.2f;
            Add(blocks, island, low - 0.1f, top, BlockKind.Monument, Concrete);
            foreach (float py in new[] { y0 + 1.8f, y1 - 1.8f })
            {
                Add(blocks, Local(frame, ix - 0.3f, ix + 0.3f, py - 0.25f, py + 0.25f), top, top + 1.6f, BlockKind.Machine, 3);
            }
        }

        var office = Between(frame, -side * (h.X - 0.8f), -side * (h.X - 5f), h.Y - 4.2f, h.Y - 0.8f);
        float of = Terrain.RangeUnder(office).Low - 0.1f;
        Add(blocks, office, of, Terrain.RangeUnder(office).High + 2.8f, BlockKind.Shack, (byte)rng.Range(0, 6));
    }

    /// <summary>
    /// A truck 15 m long centered on <paramref name="at"/>, its cab toward local +Y of <paramref name="yaw"/>: a chassis, a
    /// load (a container, a box trailer, or nothing) and a cab with a dark windscreen.
    /// </summary>
    private void AddTruck(List<Block> blocks, Vector2 at, float yaw, Rng rng)
    {
        var t = new Obb2(at, new Vector2(1.25f, 7.5f), yaw);
        var (low, high) = Terrain.RangeUnder(t);
        float g = high + PavingLift, bottom = low - 0.1f;
        Add(blocks, Local(t, -1.2f, 1.2f, -7.5f, 4.9f), bottom, g + 1.25f, BlockKind.Machine, 1);
        float load = rng.NextFloat();
        if (load < 0.5f) Add(blocks, Local(t, -1.22f, 1.22f, -7.45f, 4.75f), g + 1.25f, g + 3.85f, BlockKind.Container, (byte)rng.Range(0, 6));
        else if (load < 0.8f) Add(blocks, Local(t, -1.22f, 1.22f, -7.45f, 4.75f), g + 1.25f, g + 3.95f, BlockKind.Machine, 2);
        byte[] cabs = { 0, 2, 3, 4, 5 };
        Add(blocks, Local(t, -1.25f, 1.25f, 5.1f, 7.5f), bottom, g + 3.1f, BlockKind.Machine, cabs[rng.Range(0, cabs.Length)]);
        Add(blocks, Local(t, -1f, 1f, 7.5f, 7.54f), g + 1.9f, g + 2.7f, BlockKind.Machine, 1);
    }

    // ---- camps

    /// <summary>Tents pitched where they fit, lean-to tarps on poles, burning barrels, a shack or two, heaps.</summary>
    private void AddCamp(List<Block> blocks, Obb2 frame, Rng rng)
    {
        var h = frame.HalfExtents;
        var taken = new List<Obb2>();
        bool Fits(Obb2 box)
        {
            foreach (var corner in box.Corners())
            {
                var l = frame.ToLocal(corner);
                if (MathF.Abs(l.X) > h.X - 0.2f || MathF.Abs(l.Y) > h.Y - 0.2f) return false;
            }

            return !taken.Any(t => box.Overlaps(t, -0.7f));
        }

        Obb2 Somewhere(Vector2 half) => new(frame.ToWorld(new Vector2(rng.Range(-h.X, h.X), rng.Range(-h.Y, h.Y))), half, rng.Range(0f, MathF.PI * 2f));

        int tries = (int)(h.X * h.Y / 6f) + 6;
        for (int i = 0; i < tries; i++)
        {
            float roll = rng.NextFloat();
            if (roll < 0.45f)
            {
                // A tent: two sloping sheets meeting at a ridge.
                var tent = Somewhere(new Vector2(1.1f, 1.6f));
                if (!Fits(tent)) continue;
                taken.Add(tent);
                var (low, high) = Terrain.RangeUnder(tent);
                float eave = low + 0.12f, ridge = high + 1.7f;
                byte color = (byte)rng.Range(0, 6);
                blocks.Add(Block.Draped(Local(tent, -1.1f, 0f, -1.6f, 1.6f), new Vector4(eave, ridge, ridge, eave), 0.06f, BlockKind.Awning) with { Style = color });
                blocks.Add(Block.Draped(Local(tent, 0f, 1.1f, -1.6f, 1.6f), new Vector4(ridge, eave, eave, ridge), 0.06f, BlockKind.Awning) with { Style = color });
            }
            else if (roll < 0.65f)
            {
                // A lean-to: a tarp on four poles.
                var tarp = Somewhere(new Vector2(rng.Range(1f, 1.6f), rng.Range(1f, 1.4f)));
                if (!Fits(tarp)) continue;
                taken.Add(tarp);
                var (low, high) = Terrain.RangeUnder(tarp);
                float top = high + 2.1f;
                var t = tarp.HalfExtents;
                Add(blocks, tarp, top, top + 0.04f, BlockKind.Awning, (byte)rng.Range(0, 6));
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sy in new[] { -1f, 1f })
                {
                    float px = sx * (t.X - 0.1f), py = sy * (t.Y - 0.1f);
                    Add(blocks, Local(tarp, px - 0.05f, px + 0.05f, py - 0.05f, py + 0.05f), low - 0.1f, top, BlockKind.Column);
                }
            }
            else if (roll < 0.85f)
            {
                // A burning barrel.
                var barrel = Somewhere(new Vector2(0.3f));
                if (!Fits(barrel)) continue;
                taken.Add(barrel);
                var (low, high) = Terrain.RangeUnder(barrel);
                Add(blocks, barrel, low - 0.1f, high + 0.9f, BlockKind.Stack);
                Add(blocks, new Obb2(barrel.Center, new Vector2(0.22f), barrel.Yaw), high + 0.9f, high + 1.15f, BlockKind.Sign, rng.Chance(0.5f) ? (byte)5 : WarmLight);
            }
            else if (roll < 0.93f)
            {
                var shack = Somewhere(new Vector2(rng.Range(1.2f, 2f), rng.Range(1f, 1.6f)));
                if (!Fits(shack)) continue;
                taken.Add(shack);
                var (low, high) = Terrain.RangeUnder(shack);
                Add(blocks, shack, low - 0.1f, high + rng.Range(2.1f, 2.6f), BlockKind.Shack, (byte)rng.Range(0, 6));
            }
            else
            {
                var heap = Somewhere(new Vector2(rng.Range(0.6f, 1.4f), rng.Range(0.5f, 1.1f)));
                if (!Fits(heap)) continue;
                taken.Add(heap);
                float floor = Terrain.RangeUnder(heap).Low - 0.3f;
                Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.5f, 1.3f), BlockKind.Rubble);
            }
        }
    }
}
