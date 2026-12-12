using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: market halls and night markets, their stalls, tables and lantern strings.
public sealed partial class CityGenerator
{
    /// <summary>
    /// An open-sided hall on columns, its roof pitched, sawtoothed (glazing in each step) or flat with a
    /// raised lantern down the middle (glazed clerestories); rows of stalls inside, some rows tables and stools
    /// instead; light bars hung over the aisles, a lit sign hung over the way in. In the Slag the roof is
    /// rusted and tarps hang down the back.
    /// </summary>
    private void AddMarketHall(List<Block> blocks, Obb2 frame, ref Rng rng, byte variant, DistrictType district)
    {
        var h = frame.HalfExtents;
        Pave(blocks, frame, TilePaving);
        byte metal = district == DistrictType.Slag ? (byte)1 : (byte)0;

        // The hall, and its roof overhanging it by 0.6 m.
        float x0 = -h.X + 1f, x1 = h.X - 1f, y0 = -h.Y + 1f, y1 = h.Y - 1.5f;
        var hall = Local(frame, x0, x1, y0, y1);
        float eave = Terrain.RangeUnder(hall).High + PavingLift + 5.5f;
        float ry0 = y0 - 0.6f, ry1 = y1 + 0.6f, ridgeY = (ry0 + ry1) * 0.5f;
        float rx0 = x0 - 0.6f, rx1 = x1 + 0.6f;
        const float RoofThickness = 0.3f;
        Func<float, float> underside;
        switch (variant)
        {
            case SawtoothRoof:
            {
                // Teeth rising toward the street, each step glazed.
                int teeth = Math.Max(2, (int)MathF.Round((ry1 - ry0) / 5f));
                float depth = (ry1 - ry0) / teeth, rise = 1.8f;
                for (int j = 0; j < teeth; j++)
                {
                    float ya = ry0 + j * depth, yb = ya + depth;
                    blocks.Add(Block.Draped(Local(frame, rx0, rx1, ya, yb), new Vector4(eave, eave, eave + rise, eave + rise), RoofThickness, BlockKind.Roof)
                        with { Style = metal });
                    Add(blocks, Local(frame, rx0 + 0.1f, rx1 - 0.1f, yb - 0.04f, yb), eave, eave + rise - RoofThickness, BlockKind.Machine, 1);
                }

                underside = y =>
                {
                    int j = Math.Clamp((int)((y - ry0) / depth), 0, teeth - 1);
                    return eave + rise * ((y - ry0 - j * depth) / depth) - RoofThickness;
                };
                break;
            }
            case LanternRoof:
            {
                // A flat roof either side of a raised lantern on posts, its sides glazed.
                const float Gap = 2.5f, Lift = 1.5f;
                Add(blocks, Local(frame, rx0, rx1, ry0, ridgeY - Gap), eave - RoofThickness, eave, BlockKind.Roof, metal);
                Add(blocks, Local(frame, rx0, rx1, ridgeY + Gap, ry1), eave - RoofThickness, eave, BlockKind.Roof, metal);
                Add(blocks, Local(frame, rx0, rx1, ridgeY - Gap - 0.5f, ridgeY + Gap + 0.5f), eave + Lift, eave + Lift + RoofThickness, BlockKind.Roof, metal);
                foreach (float sy in new[] { -1f, 1f })
                {
                    float py = ridgeY + sy * (Gap + 0.25f);
                    for (float x = rx0 + 0.5f; x <= rx1 - 0.5f; x += 4f)
                    {
                        Add(blocks, Local(frame, x - 0.1f, x + 0.1f, py - 0.1f, py + 0.1f), eave, eave + Lift, BlockKind.Column);
                    }

                    float gy = ridgeY + sy * (Gap + 0.12f);
                    Add(blocks, Local(frame, rx0 + 0.6f, rx1 - 0.6f, gy - 0.02f, gy + 0.02f), eave, eave + Lift, BlockKind.Machine, 1);
                }

                underside = y => MathF.Abs(y - ridgeY) < Gap ? eave + Lift : eave - RoofThickness;
                break;
            }
            default:
            {
                float ridge = eave + MathF.Min((ry1 - ry0) * 0.2f, 5f);
                blocks.Add(Block.Draped(Local(frame, rx0, rx1, ry0, ridgeY), new Vector4(eave, eave, ridge, ridge), RoofThickness, BlockKind.Roof) with { Style = metal });
                blocks.Add(Block.Draped(Local(frame, rx0, rx1, ridgeY, ry1), new Vector4(ridge, ridge, eave, eave), RoofThickness, BlockKind.Roof) with { Style = metal });
                underside = y => eave + (ridge - eave) * (1f - MathF.Abs(y - ridgeY) / (ridgeY - ry0)) - RoofThickness;
                break;
            }
        }

        // Columns along the front and back, down the sides of a deep hall, and under the middle of a very deep one.
        var columns = new List<Obb2>();
        void Column(float x, float y)
        {
            var box = Local(frame, x - 0.22f, x + 0.22f, y - 0.22f, y + 0.22f);
            columns.Add(box);
            Add(blocks, box, Terrain.RangeUnder(box).Low - 0.2f, underside(y) + 0.1f, BlockKind.Column);
        }

        int across = Math.Max(2, (int)MathF.Round((x1 - x0) / 6f) + 1);
        for (int i = 0; i < across; i++)
        {
            float x = x0 + 0.3f + (x1 - x0 - 0.6f) * i / (across - 1);
            Column(x, y0 + 0.3f);
            Column(x, y1 - 0.3f);
        }

        if (y1 - y0 > 10f)
        {
            int along = Math.Max(1, (int)MathF.Round((y1 - y0) / 6f) - 1);
            for (int j = 1; j <= along; j++)
            {
                float cy = y0 + 0.3f + (y1 - y0 - 0.6f) * j / (along + 1);
                Column(x0 + 0.3f, cy);
                Column(x1 - 0.3f, cy);
            }
        }

        if (y1 - y0 > 16f && variant != LanternRoof)
        {
            for (float x = x0 + 8f; x < x1 - 4f; x += 8f)
            {
                if (MathF.Abs(x) > 2.5f) Column(x, ridgeY);
            }
        }

        // Rows of stalls with aisles between: one row backing onto the back, then pairs back to back
        // (sometimes tables and stools instead), a clear aisle across the middle and room to come in at the front.
        float sx0 = x0 + 0.6f, sx1 = x1 - 0.6f;
        float limit = y1 - 3f;
        float y = y0 + 0.6f;
        var aisles = new List<float>();
        void Row(float cy, float facing, bool tables, ref Rng r)
        {
            for (float x = sx0 + 1.3f; x + 1.3f <= sx1; x += 2.8f)
            {
                if (MathF.Abs(x) < 3.1f) continue; // the aisle across the middle
                var spot = Between(frame, x - 1.3f, x + 1.3f, cy - facing * 0.9f, cy + facing * 0.95f);
                if (columns.Any(c => c.Overlaps(spot, 0f))) continue;
                if (tables) AddTable(blocks, frame, x, cy, ref r);
                else AddStall(blocks, frame, x, cy, facing, ref r);
            }
        }

        Row(y + 0.9f, 1f, false, ref rng);
        y += 1.8f;
        while (y + 2.6f + 3.7f <= limit)
        {
            aisles.Add(y + 1.3f);
            y += 2.6f;
            bool tables = rng.Chance(0.25f);
            Row(y + 0.9f, -1f, tables, ref rng);
            Row(y + 2.8f, 1f, tables, ref rng);
            y += 3.7f;
        }

        aisles.Add((y + limit) * 0.5f);

        // Light bars over the aisles, hung from the roof on rods.
        byte light = rng.Chance(0.5f) ? WarmLight : ColdLight;
        foreach (float ay in aisles)
        {
            Add(blocks, Local(frame, x0 + 1f, x1 - 1f, ay - 0.08f, ay + 0.08f), eave - 0.92f, eave - 0.8f, BlockKind.Sign, light);
            for (float x = x0 + 2f; x < x1 - 1.5f; x += 4f)
            {
                Add(blocks, Local(frame, x - 0.03f, x + 0.03f, ay - 0.03f, ay + 0.03f), eave - 0.8f, underside(ay) + 0.05f, BlockKind.Railing);
            }
        }

        // The sign over the way in, hung under the front eave.
        float w = MathF.Min((x1 - x0) * 0.3f, 6f);
        Add(blocks, Local(frame, -w, w, y1 + 0.2f, y1 + 0.35f), eave - 1.7f, eave - 0.45f, BlockKind.Sign, (byte)rng.Range(0, 6));
        foreach (float x in new[] { -w * 0.7f, w * 0.7f })
        {
            Add(blocks, Local(frame, x - 0.03f, x + 0.03f, y1 + 0.245f, y1 + 0.305f), eave - 0.45f, underside(y1 + 0.275f) + 0.05f, BlockKind.Railing);
        }

        // In the Slag, tarps hang down the back from the roof's edge, with gaps between.
        if (district == DistrictType.Slag)
        {
            for (float x = rx0 + 0.3f; x < rx1 - 1.2f; x += rng.Range(2.4f, 3.6f))
            {
                if (!rng.Chance(0.7f)) continue;
                float tw = rng.Range(1.2f, 2.4f);
                Add(blocks, Local(frame, x, MathF.Min(x + tw, rx1 - 0.3f), ry0 + 0.05f, ry0 + 0.09f), eave - rng.Range(2.6f, 3.4f), underside(ry0 + 0.07f) - 0.02f,
                    BlockKind.Awning, (byte)rng.Range(0, 6));
            }
        }
    }

    /// <summary>A stall at (<paramref name="cx"/>, <paramref name="cy"/>), its counter facing <paramref name="facing"/> (±1 along the frame's Y): shelves behind, a canopy on two posts, a lantern.</summary>
    private void AddStall(List<Block> blocks, Obb2 frame, float cx, float cy, float facing, ref Rng rng)
    {
        float Y(float a) => cy + facing * a;
        Obb2 Box(float xa, float xb, float ya, float yb) => Local(frame, cx + xa, cx + xb, MathF.Min(Y(ya), Y(yb)), MathF.Max(Y(ya), Y(yb)));

        var area = Box(-1.3f, 1.3f, -0.9f, 0.95f);
        var (low, high) = Terrain.RangeUnder(area);
        float floor = high + PavingLift, bottom = low - 0.1f;
        byte color = (byte)rng.Range(0, 6);

        Add(blocks, Box(-1.2f, 1.2f, 0.15f, 0.85f), bottom, floor + 1f, BlockKind.Stall, color);
        Add(blocks, Box(-1.1f, 1.1f, -0.8f, -0.5f), bottom, floor + 2f, BlockKind.Stall, color);
        Add(blocks, Box(-1.3f, 1.3f, -0.9f, 0.95f), floor + 2.3f, floor + 2.42f, BlockKind.Awning, (byte)rng.Range(0, 6));
        Add(blocks, Box(-1.25f, -1.15f, 0.86f, 0.94f), bottom, floor + 2.3f, BlockKind.Column);
        Add(blocks, Box(1.15f, 1.25f, 0.86f, 0.94f), bottom, floor + 2.3f, BlockKind.Column);
        Add(blocks, Box(-0.12f, 0.12f, 0.7f, 0.9f), floor + 2.05f, floor + 2.25f, BlockKind.Sign, WarmLight);
    }

    /// <summary>Food stalls down both sides facing in, a line of tables with stools down the middle, strings of lights across, a lit gate.</summary>
    private void AddNightMarket(List<Block> blocks, Obb2 frame, ref Rng rng)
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
                AddStall(blocks, across, y, s * (h.X - 1.2f), -s, ref rng);
            }
        }

        // Tables down the middle, if the aisles either side stay 1 m wide.
        if (h.X >= 4.6f)
        {
            for (float y = -h.Y + 1.6f; y <= h.Y - 3.4f; y += 2.6f)
            {
                AddTable(blocks, frame, 0f, y, ref rng);
            }
        }

        // Strings of lights across, from posts behind the stalls, above the canopies.
        for (float y = -h.Y + 1.2f; y <= h.Y - 1.8f; y += rng.Range(4f, 6f))
        {
            AddLanternString(blocks, frame, y, h.X - 0.12f, ref rng, 3.4f);
        }
    }

    /// <summary>A table with four stools round it, at (<paramref name="cx"/>, <paramref name="cy"/>) in the frame.</summary>
    private void AddTable(List<Block> blocks, Obb2 frame, float cx, float cy, ref Rng rng)
    {
        var table = Local(frame, cx - 0.6f, cx + 0.6f, cy - 0.45f, cy + 0.45f);
        var (low, high) = Terrain.RangeUnder(Local(frame, cx - 1.15f, cx + 1.15f, cy - 1f, cy + 1f));
        float floor = high + PavingLift;
        Add(blocks, table, low - 0.1f, floor + 0.75f, BlockKind.Stall, (byte)rng.Range(0, 6));
        byte stools = (byte)rng.Range(0, 6);
        // (Stools along its sides reach 0.89 m out: tables back to back in a hall's rows, 1.9 m apart, keep clear.)
        foreach (var at in new[] { new Vector2(cx - 0.95f, cy), new Vector2(cx + 0.95f, cy), new Vector2(cx, cy - 0.72f), new Vector2(cx, cy + 0.72f) })
        {
            Add(blocks, Local(frame, at.X - 0.17f, at.X + 0.17f, at.Y - 0.17f, at.Y + 0.17f), low - 0.1f, floor + 0.45f, BlockKind.Stall, stools);
        }
    }

    /// <summary>
    /// A string of lights across the frame at <paramref name="y"/>: posts at ±<paramref name="reach"/>, a wire
    /// <paramref name="height"/> over the highest ground under it, lanterns hanging from it (bottoms 2 m up or more).
    /// </summary>
    private void AddLanternString(List<Block> blocks, Obb2 frame, float y, float reach, ref Rng rng, float height = 2.9f)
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
}
