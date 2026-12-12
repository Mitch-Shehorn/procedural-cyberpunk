using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: construction sites, a concrete frame going up or a pit being dug, with a tower crane.
public sealed partial class CityGenerator
{
    /// <summary>
    /// A concrete frame going up behind hoardings: a ground floor slab with steps up from the gate, floor
    /// slabs on a grid of columns, switchback stairs to the top (each slab holed and railed over the flight
    /// arriving from below), column stubs on the top floor, a tower crane behind, a site office, and lit
    /// advertising on the hoardings.
    /// </summary>
    private void AddConstructionSite(List<Block> blocks, PlaceSite p, Obb2 frame, ref Rng rng)
    {
        var h = frame.HalfExtents;
        AddSiteFittings(blocks, frame, p.Front, ref rng);
        var sk = p.Base!.Value;
        var s = sk.HalfExtents;

        Add(blocks, sk, p.Low - FoundationDepth, p.Floor, BlockKind.Skeleton);

        // Steps up from the gate to the ground floor slab.
        var foot = Local(sk, -1.6f, 1.6f, s.Y, s.Y + 3.1f);
        float stepsLow = Terrain.RangeUnder(foot).Low;
        if (p.Floor - stepsLow > 0.12f)
        {
            int steps = Math.Max(1, (int)MathF.Round((p.Floor - stepsLow) / StairRiser));
            AddStairsIn(blocks, sk, -1.6f, 1.6f, s.Y, s.Y + MathF.Min(steps * 0.3f, 3.1f), stepsLow, p.Floor, towardPositiveZ: false);
        }

        var levels = new float[p.Levels + 1];
        for (int k = 0; k <= p.Levels; k++) levels[k] = p.FloorTop(k);
        AddStairCore(blocks, sk, levels, BlockKind.Skeleton);
        float ya = -s.Y + StairBayStart, yb = ya + StairRun, bx1 = -s.X + StairLaneInset + 2f * StairLane + StairLaneGap;

        // Columns on a grid about 6 m apart, clear of the stair bay; stubs of the next floor's on the top slab.
        int nx = Math.Max(2, (int)MathF.Round(s.X * 2f / 6f) + 1), ny = Math.Max(2, (int)MathF.Round(s.Y * 2f / 6f) + 1);
        var bay = Local(sk, -s.X + 0.5f, bx1 + 0.3f, ya - 1.7f, yb + 1.7f);
        for (int j = 0; j < ny; j++)
        for (int i = 0; i < nx; i++)
        {
            float x = -s.X + 0.6f + (s.X * 2f - 1.2f) * i / (nx - 1);
            float y = -s.Y + 0.6f + (s.Y * 2f - 1.2f) * j / (ny - 1);
            var column = Local(sk, x - 0.25f, x + 0.25f, y - 0.25f, y + 0.25f);
            if (column.Overlaps(bay, 0f)) continue;
            for (int k = 0; k < p.Levels; k++) Add(blocks, column, p.FloorTop(k), p.FloorTop(k + 1) - 0.3f, BlockKind.Skeleton);
            Add(blocks, column, p.FloorTop(p.Levels), p.FloorTop(p.Levels) + rng.Range(0.8f, 2.6f), BlockKind.Skeleton);
        }

        AddTowerCrane(blocks, frame, p, ref rng);
    }

    /// <summary>A building site's hoardings (with the gate), the site office (two containers in a front corner) and lit advertising on the hoardings either side of the gate.</summary>
    private void AddSiteFittings(List<Block> blocks, Obb2 frame, Vector2 front, ref Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, front, gate: 5f);
        float side = rng.Chance(0.5f) ? 1f : -1f;
        var office = Local(frame, side > 0f ? h.X - 7.3f : -h.X + 1.2f, side > 0f ? h.X - 1.2f : -h.X + 7.3f, h.Y - 3.1f, h.Y - 0.66f);
        float officeFloor = Terrain.RangeUnder(office).Low - 0.05f;
        Add(blocks, office, officeFloor, officeFloor + 2.6f, BlockKind.Container, (byte)rng.Range(0, 6));
        Add(blocks, office, officeFloor + 2.6f, officeFloor + 5.2f, BlockKind.Container, (byte)rng.Range(0, 6));

        float panel = MathF.Min(5f, h.X - 3.6f);
        foreach (float sx in new[] { -1f, 1f })
        {
            var ad = Local(frame, sx > 0f ? 3f : -3f - panel, sx > 0f ? 3f + panel : -3f, h.Y - 0.04f, h.Y + 0.04f);
            float bottom = Terrain.RangeUnder(ad).High + 0.5f;
            Add(blocks, ad, bottom, bottom + 1.4f, BlockKind.Sign, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>
    /// The pit dug for a building's foundations: walled round (no parapet on the street side), a dirt floor,
    /// steep stairs down along the front wall, an excavator at work and heaps of spoil in the corners.
    /// </summary>
    private void AddConstructionPit(List<Block> blocks, PlaceSite p, Obb2 frame, ref Rng rng)
    {
        AddSiteFittings(blocks, frame, p.Front, ref rng);
        var pit = p.Hole!.Value;
        var s = pit.HalfExtents;
        const float Wall = 0.3f;
        AddRetainingWall(blocks, pit, Wall, p.Floor, p.Floor, open: p.Front);
        Add(blocks, Local(pit, -s.X + Wall, s.X - Wall, -s.Y + Wall, s.Y - Wall), p.Floor - 0.5f, p.Floor, BlockKind.Paving, DirtPaving);

        // Stairs along the front wall (the pit's +Y side faces the street), climbing toward +X to the ground at the top.
        float sx0 = -s.X + Wall + 0.2f, front = s.Y - Wall;
        float top = Terrain.RangeUnder(Local(pit, sx0, s.X - Wall, front - 0.1f, s.Y)).High + WallLip;
        int steps = Math.Max(1, (int)MathF.Round((top - p.Floor) / StairRiser));
        float run = MathF.Min(steps * StairTread, s.X * 2f - 2f * Wall - 1f);
        var along = new Obb2(pit.Center, new Vector2(s.Y, s.X), pit.Yaw + MathF.PI * 0.5f); // local x = pit y, local z = -(pit x)
        AddStairsIn(blocks, along, front - 1.2f, front, -(sx0 + run), -sx0, p.Floor, top, towardPositiveZ: false);

        // The excavator, its arm reaching toward +X, clear of the stairs.
        float ex = rng.Range(-s.X + 5f, MathF.Max(-s.X + 5.1f, s.X - 7.2f)), ey = MathF.Min(-s.Y * 0.2f, front - 3f);
        float f = p.Floor;
        Add(blocks, Local(pit, ex - 1.6f, ex + 1.6f, ey - 1.3f, ey - 0.7f), f - 0.05f, f + 0.8f, BlockKind.Machine, 1);
        Add(blocks, Local(pit, ex - 1.6f, ex + 1.6f, ey + 0.7f, ey + 1.3f), f - 0.05f, f + 0.8f, BlockKind.Machine, 1);
        Add(blocks, Local(pit, ex - 1.3f, ex + 1.3f, ey - 1.2f, ey + 1.2f), f + 0.8f, f + 2f, BlockKind.Crane, 0);
        Add(blocks, Local(pit, ex - 1.2f, ex - 0.2f, ey + 0.2f, ey + 1.1f), f + 2f, f + 3.6f, BlockKind.Crane, 0);
        Add(blocks, Local(pit, ex + 0.2f, ex + 3.2f, ey - 0.25f, ey + 0.25f), f + 2f, f + 2.6f, BlockKind.Crane, 0);
        Add(blocks, Local(pit, ex + 3.2f, ex + 3.7f, ey - 0.25f, ey + 0.25f), f + 0.9f, f + 2.6f, BlockKind.Crane, 0);
        Add(blocks, Local(pit, ex + 3f, ex + 3.9f, ey - 0.5f, ey + 0.5f), f + 0.1f, f + 0.9f, BlockKind.Machine, 1);

        // Spoil heaps in the back corners.
        foreach (float sx in new[] { -1f, 1f })
        {
            if (!rng.Chance(0.75f)) continue;
            var heap = Local(pit, sx > 0f ? s.X - 3.2f : -s.X + 0.6f, sx > 0f ? s.X - 0.6f : -s.X + 3.2f, -s.Y + 0.6f, -s.Y + 2.6f);
            Add(blocks, heap, f - 0.1f, f + rng.Range(1f, 2.2f), BlockKind.Rubble);
        }
    }

    /// <summary>A tower crane behind the frame: a footing, a mast, a jib reaching across the site (never out of it), a counterweight, a hook.</summary>
    private void AddTowerCrane(List<Block> blocks, Obb2 frame, PlaceSite p, ref Rng rng)
    {
        var h = frame.HalfExtents;
        float mx = rng.Range(-h.X * 0.4f, h.X * 0.4f), my = -h.Y + 2.3f;
        var footing = Local(frame, mx - 1.3f, mx + 1.3f, my - 1.3f, my + 1.3f);
        var (low, high) = Terrain.RangeUnder(footing);
        Add(blocks, footing, low - 0.5f, high + 0.5f, BlockKind.Skeleton);

        float top = p.FloorTop(p.Levels);
        float mastTop = top + rng.Range(8f, 14f);
        Add(blocks, Local(frame, mx - 0.8f, mx + 0.8f, my - 0.8f, my + 0.8f), high + 0.5f, mastTop, BlockKind.Crane, 0);
        Add(blocks, Local(frame, mx - 1.1f, mx + 1.1f, my - 1.1f, my + 1.1f), mastTop, mastTop + 0.9f, BlockKind.Crane, 1);

        float dir = mx < 0f ? 1f : -1f;
        float end = dir * (h.X - 0.6f);
        float counter = MathF.Min(9f, dir > 0f ? mx + h.X - 0.6f : h.X - 0.6f - mx);
        float back = mx - dir * counter;
        float jib = mastTop + 0.9f;
        Add(blocks, Local(frame, MathF.Min(back, end), MathF.Max(back, end), my - 0.6f, my + 0.6f), jib, jib + 1.2f, BlockKind.Crane, 0);
        Add(blocks, Local(frame, mx - 0.45f, mx + 0.45f, my - 0.45f, my + 0.45f), jib + 1.2f, jib + 5.2f, BlockKind.Crane, 0);

        float w0 = mx - dir * (counter - 0.1f), w1 = mx - dir * (counter - 2.6f);
        Add(blocks, Local(frame, MathF.Min(w0, w1), MathF.Max(w0, w1), my - 1f, my + 1f), jib - 1.7f, jib, BlockKind.Skeleton);

        float trolley = mx + (end - mx) * rng.Range(0.35f, 0.8f);
        Add(blocks, Local(frame, trolley - 0.7f, trolley + 0.7f, my - 0.7f, my + 0.7f), jib - 0.6f, jib, BlockKind.Crane, 1);
        float hook = top + rng.Range(3.5f, 6f);
        Add(blocks, Local(frame, trolley - 0.04f, trolley + 0.04f, my - 0.04f, my + 0.04f), hook + 0.7f, jib - 0.6f, BlockKind.Crane, 1);
        Add(blocks, Local(frame, trolley - 0.35f, trolley + 0.35f, my - 0.35f, my + 0.35f), hook, hook + 0.7f, BlockKind.Crane, 1);
    }
}
