using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: fenced yards. Junkyards (Industrial, the Slag), container yards, substations and truck depots (Industrial).
public sealed partial class CityGenerator
{
    /// <summary>
    /// A fenced scrapyard: crushed cars stacked along the back and sides, wrecks and heaps in the middle,
    /// an office by the gate, and in a big yard a crane with a magnet and a car crusher. A lane runs in
    /// from the gate.
    /// </summary>
    private void AddJunkyard(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
    {
        var h = frame.HalfExtents;
        bool large = h.X >= 11f && h.Y >= 9f;
        AddFence(blocks, frame, front, gate: 6f);
        var taken = new List<Obb2> { Local(frame, -2.8f, 2.8f, -h.Y * 0.2f, h.Y) };

        bool Fits(Obb2 box, float margin)
        {
            foreach (var corner in box.Corners())
            {
                var l = frame.ToLocal(corner);
                if (MathF.Abs(l.X) > h.X - 0.45f || MathF.Abs(l.Y) > h.Y - 0.45f) return false;
            }

            foreach (var t in taken)
            {
                if (box.Overlaps(t, -margin)) return false;
            }

            return true;
        }

        if (large)
        {
            float side = rng.Chance(0.5f) ? 1f : -1f;
            var craneBase = Between(frame, side * (h.X - 8f), side * (h.X - 5f), -h.Y + 4.5f, -h.Y + 7.5f);
            if (Fits(craneBase, 0.5f))
            {
                taken.Add(craneBase);
                AddScrapCrane(blocks, frame, craneBase, ref rng);
            }

            var crusher = Between(frame, -side * (h.X - 3.2f), -side * (h.X - 9.2f), -h.Y + 4.2f, -h.Y + 7f);
            if (Fits(crusher, 0.5f))
            {
                taken.Add(crusher);
                Stand(blocks, crusher, 2.6f, BlockKind.Crane, 0);
                float bed = PavedTop(crusher) + 2.6f;
                Add(blocks, new Obb2(crusher.Center, new Vector2(1.9f, 0.85f), frame.Yaw + 0.04f), bed, bed + 0.5f, BlockKind.Wreck, (byte)rng.Range(0, 6));
            }
        }

        // Crushed cars stacked along the back...
        for (float x = -h.X + 1.2f; x + 4f <= h.X - 1.2f; x += 4.4f)
        {
            var spot = Local(frame, x, x + 4f, -h.Y + 0.7f, -h.Y + 2.6f);
            if (!Fits(spot, 0.1f)) continue;
            taken.Add(spot);
            AddCrushedStack(blocks, spot, ref rng, large ? rng.Range(2, 7) : rng.Range(1, 5));
        }

        // ...and the sides.
        foreach (float side in new[] { -1f, 1f })
        {
            for (float y = -h.Y + 3.2f; y + 4f <= h.Y - 2.5f; y += 4.4f)
            {
                var spot = new Obb2(frame.ToWorld(new Vector2(side * (h.X - 1.5f), y + 2f)), new Vector2(2f, 0.95f), frame.Yaw + MathF.PI * 0.5f);
                if (!Fits(spot, 0.1f)) continue;
                taken.Add(spot);
                AddCrushedStack(blocks, spot, ref rng, large ? rng.Range(2, 6) : rng.Range(1, 4));
            }
        }

        // The office by the gate.
        foreach (float side in rng.Chance(0.5f) ? new[] { 1f, -1f } : new[] { -1f, 1f })
        {
            float w = MathF.Min(4f, h.X - 4.2f);
            if (w < 2.5f) break;
            var office = Local(frame, side > 0f ? 3.4f : -3.4f - w, side > 0f ? 3.4f + w : -3.4f, h.Y - 3.6f, h.Y - 0.7f);
            if (!Fits(office, 0.2f)) continue;
            taken.Add(office);
            float floor = Terrain.RangeUnder(office).Low - 0.1f;
            Add(blocks, office, floor, floor + 2.8f, BlockKind.Shack, (byte)rng.Range(0, 6));
            break;
        }

        // A bus or a truck body or two in a big yard.
        for (int i = 0; large && i < 3; i++)
        {
            var bus = new Obb2(frame.ToWorld(new Vector2(rng.Range(-h.X, h.X), rng.Range(-h.Y, h.Y))), new Vector2(5.6f, 1.3f), rng.Range(0f, MathF.PI * 2f));
            if (!Fits(bus, 0.6f)) continue;
            taken.Add(bus);
            float floor = Terrain.RangeUnder(bus).Low - 0.05f;
            Add(blocks, bus, floor, floor + 2.9f, BlockKind.Wreck, (byte)rng.Range(0, 6));
            Add(blocks, Local(bus, -5f, 5f, 1.3f, 1.34f), floor + 1.7f, floor + 2.4f, BlockKind.Machine, 1);
            Add(blocks, Local(bus, -5f, 5f, -1.34f, -1.3f), floor + 1.7f, floor + 2.4f, BlockKind.Machine, 1);
        }

        // Wrecks, tire stacks and heaps in the middle.
        int tries = large ? 40 : 12;
        for (int i = 0; i < tries; i++)
        {
            var at = frame.ToWorld(new Vector2(rng.Range(-h.X, h.X), rng.Range(-h.Y, h.Y)));
            float pick = rng.NextFloat();
            if (pick < 0.15f)
            {
                var stack = new Obb2(at, new Vector2(0.45f), rng.Range(0f, MathF.PI * 0.5f));
                if (!Fits(stack, 0.4f)) continue;
                taken.Add(stack);
                float floor = Terrain.RangeUnder(stack).Low - 0.05f;
                int tires = rng.Range(3, 9);
                for (int k = 0; k < tires; k++)
                {
                    Add(blocks, new Obb2(at, new Vector2(0.37f), stack.Yaw), floor + k * 0.25f, floor + (k + 1) * 0.25f, BlockKind.Wreck, 5);
                    Add(blocks, new Obb2(at, new Vector2(0.37f), stack.Yaw + MathF.PI / 4f), floor + k * 0.25f, floor + (k + 1) * 0.25f, BlockKind.Wreck, 5);
                }
            }
            else if (pick < 0.7f)
            {
                var car = new Obb2(at, new Vector2(2.1f, 0.9f), rng.Range(0f, MathF.PI * 2f));
                if (!Fits(car, 0.6f)) continue;
                taken.Add(car);
                AddWreck(blocks, car, ref rng);
            }
            else
            {
                var heap = new Obb2(at, new Vector2(rng.Range(0.8f, 2.2f), rng.Range(0.6f, 1.6f)), rng.Range(0f, MathF.PI * 2f));
                if (!Fits(heap, 0.6f)) continue;
                taken.Add(heap);
                float floor = Terrain.RangeUnder(heap).Low - 0.3f;
                Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.6f, 2f), BlockKind.Rubble);
            }
        }
    }

    /// <summary>Crushed cars stacked in a spot, each turned a little against the one under it.</summary>
    private void AddCrushedStack(List<Block> blocks, Obb2 spot, ref Rng rng, int count)
    {
        float floor = Terrain.RangeUnder(spot).Low - 0.05f;
        for (int k = 0; k < count; k++)
        {
            float tilt = (k % 2 == 0 ? 0.05f : -0.05f) + rng.Range(-0.015f, 0.015f);
            var center = spot.ToWorld(new Vector2(rng.Range(-0.04f, 0.04f), rng.Range(-0.04f, 0.04f)));
            Add(blocks, new Obb2(center, new Vector2(1.9f, 0.85f), spot.Yaw + tilt), floor + k * 0.55f, floor + (k + 1) * 0.55f,
                BlockKind.Wreck, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>A wrecked car: a body and a cabin, sometimes another wreck dumped on top.</summary>
    private void AddWreck(List<Block> blocks, Obb2 car, ref Rng rng)
    {
        float floor = Terrain.RangeUnder(car).Low - 0.05f;
        byte color = (byte)rng.Range(0, 6);
        var body = new Obb2(car.Center, new Vector2(2.05f, 0.88f), car.Yaw);
        Add(blocks, body, floor, floor + 0.95f, BlockKind.Wreck, color);
        Add(blocks, new Obb2(body.ToWorld(new Vector2(-0.2f, 0f)), new Vector2(1.1f, 0.78f), car.Yaw), floor + 0.95f, floor + 1.55f, BlockKind.Wreck, color);
        if (rng.Chance(0.25f))
        {
            Add(blocks, new Obb2(car.Center, new Vector2(1.9f, 0.85f), car.Yaw + rng.Range(0.2f, 0.5f)), floor + 1.55f, floor + 2.1f,
                BlockKind.Wreck, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>A scrapyard crane: a base and cab, a mast, a boom swung over the yard and a magnet hanging from it.</summary>
    private void AddScrapCrane(List<Block> blocks, Obb2 frame, Obb2 craneBase, ref Rng rng)
    {
        var at = craneBase.Center;
        var (low, high) = Terrain.RangeUnder(craneBase);
        float deck = high + 1.2f;
        Add(blocks, craneBase, low - 0.2f, deck, BlockKind.Crane, 1);
        Add(blocks, new Obb2(craneBase.ToWorld(new Vector2(0.5f, 0.6f)), new Vector2(0.9f, 0.7f), craneBase.Yaw), deck, deck + 2.4f, BlockKind.Crane, 0);
        float mastTop = deck + rng.Range(8f, 11f);
        Add(blocks, new Obb2(craneBase.ToWorld(new Vector2(-0.7f, -0.6f)), new Vector2(0.45f), craneBase.Yaw), deck, mastTop, BlockKind.Crane, 0);

        // The boom reaches toward the middle of the yard (never out of it).
        var mast = craneBase.ToWorld(new Vector2(-0.7f, -0.6f));
        var toward = Vector2.Normalize(frame.Center - mast);
        float reach = 9f;
        while (reach > 4f && !frame.Contains(mast + toward * (reach + 1f))) reach -= 1f;
        var boom = Obb2.AlongSegment(mast, mast + toward * reach, 0.3f, 0.4f);
        Add(blocks, boom, mastTop, mastTop + 0.6f, BlockKind.Crane, 0);
        var tip = mast + toward * (reach - 0.3f);
        float magnet = Terrain.RangeUnder(new Obb2(tip, new Vector2(0.8f), boom.Yaw)).High + rng.Range(3f, 5f);
        Add(blocks, new Obb2(tip, new Vector2(0.04f), boom.Yaw), magnet + 0.35f, mastTop, BlockKind.Crane, 1);
        Add(blocks, new Obb2(tip, new Vector2(0.8f), boom.Yaw + 0.3f), magnet, magnet + 0.35f, BlockKind.Monument, DarkRoof); // hangs: drawn from below
    }

    /// <summary>
    /// A fenced yard of container stacks in rows two wide, aisles between them and a lane up the middle,
    /// a gantry crane straddling one row, light masts and a container office by the gate.
    /// </summary>
    private void AddContainerYard(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, front, gate: 8f);
        const float Width = 2.44f, Lane = 4.2f, Aisle = 4.4f, Tier = 2.6f;
        float rowDepth = Width * 2f + 0.15f;

        var rows = new List<float>();
        // Rows stop short of the front: the office, the light masts and a gantry's legs in the last aisle stay clear.
        for (float y = -h.Y + 1f; y + rowDepth <= h.Y - 7.5f; y += rowDepth + Aisle) rows.Add(y);

        // A yard with room for one row only moves it forward, so it has an aisle behind it for a gantry's legs too.
        int firstGantryRow = 1;
        if (rows.Count == 1 && rows[0] + Aisle + rowDepth <= h.Y - 7.5f)
        {
            rows[0] += Aisle;
            firstGantryRow = 0;
        }

        foreach (float y in rows)
        foreach (float side in new[] { -1f, 1f })
        {
            float x = Lane + 0.4f;
            while (true)
            {
                float length = x + 12.2f <= h.X - 1f ? 12.2f : x + 6.1f <= h.X - 1f ? 6.1f : 0f;
                if (length == 0f) break;
                for (int lane = 0; lane < 2; lane++)
                {
                    float ya = y + lane * (Width + 0.15f);
                    var box = Local(frame, side > 0f ? x : -x - length, side > 0f ? x + length : -x, ya, ya + Width);
                    int high = rng.Chance(0.12f) ? 0 : rng.Range(1, 5);
                    float floor = Terrain.RangeUnder(box).Low - 0.05f;
                    for (int k = 0; k < high; k++)
                    {
                        Add(blocks, box, floor + k * Tier, floor + (k + 1) * Tier, BlockKind.Container, (byte)rng.Range(0, 6));
                    }
                }

                x += length + 0.4f;
            }
        }

        // A gantry crane over one row, its legs in the aisles either side.
        float gantrySide = 0f;
        bool gantryAtFront = false;
        if (rows.Count > firstGantryRow && h.X >= 13f)
        {
            int row = rng.Range(firstGantryRow, rows.Count);
            float side = rng.Chance(0.5f) ? 1f : -1f;
            gantrySide = side;
            gantryAtFront = row == rows.Count - 1;
            float xc = side * rng.Range(Lane + 3.9f, MathF.Max(Lane + 3.95f, h.X - 1f - 3.9f));
            float yBack = rows[row] - Aisle * 0.5f, yFront = rows[row] + rowDepth + Aisle * 0.5f, yMid = rows[row] + rowDepth * 0.5f;
            var span = Local(frame, xc - 3.7f, xc + 3.7f, yBack - 0.5f, yFront + 0.5f);
            var (low, high) = Terrain.RangeUnder(span);
            float girder = high + 4f * Tier + 3.2f;
            foreach (float lx in new[] { xc - 3.2f, xc + 3.2f })
            {
                foreach (float ly in new[] { yBack, yFront })
                {
                    Add(blocks, Local(frame, lx - 0.35f, lx + 0.35f, ly - 0.35f, ly + 0.35f), low - 0.2f, girder, BlockKind.Crane, 0);
                }

                Add(blocks, Local(frame, lx - 0.45f, lx + 0.45f, yBack - 0.45f, yFront + 0.45f), girder, girder + 1f, BlockKind.Crane, 0);
            }

            foreach (float ly in new[] { yBack, yFront })
            {
                Add(blocks, Local(frame, xc - 2.75f, xc + 2.75f, ly - 0.3f, ly + 0.3f), girder + 0.2f, girder + 0.9f, BlockKind.Crane, 0);
            }

            Add(blocks, Local(frame, xc - 3.55f, xc + 3.55f, yMid - 1.2f, yMid + 1.2f), girder + 1f, girder + 2.2f, BlockKind.Crane, 1);
            float spreader = girder - 2.4f;
            float reach = MathF.Min(6.1f, MathF.Min(h.X - 1f - MathF.Abs(xc), MathF.Abs(xc) - Lane - 0.4f));
            Add(blocks, Local(frame, xc - reach, xc + reach, yMid - 1.22f, yMid + 1.22f), spreader, spreader + 0.4f, BlockKind.Crane, 1);
            foreach (float cx in new[] { xc - 1f, xc + 1f })
            foreach (float cy in new[] { yMid - 0.8f, yMid + 0.8f })
            {
                Add(blocks, Local(frame, cx - 0.04f, cx + 0.04f, cy - 0.04f, cy + 0.04f), spreader + 0.4f, girder + 1f, BlockKind.Crane, 1);
            }
        }

        // Light masts in the front corners, and a two-high container office by the gate.
        foreach (float side in new[] { -1f, 1f })
        {
            var pole = Local(frame, side * (h.X - 1.2f) - 0.25f, side * (h.X - 1.2f) + 0.25f, h.Y - 1.45f, h.Y - 0.95f);
            var (low, high) = Terrain.RangeUnder(pole);
            Add(blocks, pole, low - 0.2f, high + 16f, BlockKind.Stack);
            Add(blocks, Local(frame, side * (h.X - 1.2f) - 0.9f, side * (h.X - 1.2f) + 0.9f, h.Y - 1.5f, h.Y - 0.9f), high + 16f, high + 16.5f, BlockKind.Sign, ColdLight);
        }

        float officeSide = rng.Chance(0.5f) ? 1f : -1f;
        var office = Local(frame, officeSide > 0f ? Lane + 0.6f : -Lane - 0.6f - 6.1f, officeSide > 0f ? Lane + 0.6f + 6.1f : -Lane - 0.6f, h.Y - 4.6f, h.Y - 4.6f + Width);
        float officeFloor = Terrain.RangeUnder(office).Low - 0.05f;
        Add(blocks, office, officeFloor, officeFloor + Tier, BlockKind.Container, (byte)rng.Range(0, 6));
        Add(blocks, office, officeFloor + Tier, officeFloor + 2f * Tier, BlockKind.Container, (byte)rng.Range(0, 6));
        var window = Local(frame, officeSide > 0f ? Lane + 1.2f : -Lane - 6.1f, officeSide > 0f ? Lane + 6.1f : -Lane - 1.2f, h.Y - 4.6f + Width + 0.02f, h.Y - 4.6f + Width + 0.08f);
        Add(blocks, window, officeFloor + Tier + 1.1f, officeFloor + Tier + 1.8f, BlockKind.Sign, WarmLight);

        // A container truck waiting by the gate, across from the office (clear of a gantry over the front row).
        float truckSide = -officeSide;
        if (h.X >= Lane + 16.5f && !(gantryAtFront && gantrySide == truckSide) && rng.Chance(0.75f))
        {
            AddTruck(blocks, frame.ToWorld(new Vector2(truckSide * (Lane + 8f), h.Y - 6.2f)), frame.Yaw + truckSide * MathF.PI * 0.5f, ref rng);
        }
    }

    /// <summary>Transformers on pads in rows, each row under a steel gantry with insulators hanging to them, a control hut by the gate, warning signs on the fence.</summary>
    private void AddSubstation(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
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

    /// <summary>Trucks parked at the back (containers, box trailers or bare chassis), a fuel canopy over two pump islands, an office.</summary>
    private void AddTruckDepot(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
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
                AddTruck(blocks, frame.ToWorld(new Vector2(x, -h.Y + 8.3f)), frame.Yaw, ref rng);
            }
        }
        else
        {
            // Parked along the back, end to end.
            for (float x = -h.X + 1f; x + 15f <= h.X - 1f; x += 15.6f)
            {
                if (!rng.Chance(0.8f)) continue;
                AddTruck(blocks, frame.ToWorld(new Vector2(x + 7.5f, -h.Y + 2f)), frame.Yaw - MathF.PI * 0.5f, ref rng);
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
    private void AddTruck(List<Block> blocks, Vector2 at, float yaw, ref Rng rng)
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
}
