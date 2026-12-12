using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: plazas (a monument, a fountain, a grove or a giant screen).
public sealed partial class CityGenerator
{
    /// <summary>
    /// A paved square in one of four layouts: a monument with benches facing it, a fountain, a grove of trees in
    /// planters along a path, or (corporate plazas) a giant screen with rows of benches facing it. Trees in planters
    /// at the corners, lamps along the edges, lit pylons at the way into a corporate plaza.
    /// </summary>
    private void AddPlaza(List<Block> blocks, Obb2 frame, ref Rng rng, DistrictType district, byte variant)
    {
        var h = frame.HalfExtents;
        bool large = h.X >= 11f && h.Y >= 11f;
        if (variant == ScreenPlaza && !large) variant = MonumentPlaza;
        Pave(blocks, frame, ConcretePaving);

        var seats = new List<Vector2>();
        var middle = new Vector2(0f, -h.Y * 0.15f);
        float ring = 0f;
        bool cornerTrees = true, backCorners = true;
        switch (variant)
        {
            case GrovePlaza:
                AddGrove(blocks, frame, ref rng, seats);
                cornerTrees = false;
                break;
            case ScreenPlaza:
                AddScreen(blocks, frame, ref rng, seats);
                backCorners = false;
                break;
            default:
            {
                float reach = variant == FountainPlaza
                    ? AddFountain(blocks, frame.ToWorld(middle), frame.Yaw, ref rng, large)
                    : AddMonument(blocks, frame.ToWorld(middle), frame.Yaw, ref rng, large);

                // Benches on a ring around it, facing it.
                int benches = large ? 6 : 3;
                ring = reach + 2.4f;
                float turn = rng.Range(0f, MathF.PI * 2f);
                for (int k = 0; k < benches; k++)
                {
                    float a = turn + k * MathF.PI * 2f / benches;
                    var local = middle + new Vector2(MathF.Cos(a), MathF.Sin(a)) * ring;
                    if (MathF.Abs(local.X) > h.X - 1.4f || MathF.Abs(local.Y) > h.Y - 1.4f) continue;
                    AddBench(blocks, frame.ToWorld(local), frame.Yaw + a + MathF.PI * 0.5f);
                    seats.Add(local);
                }

                break;
            }
        }

        // Trees in planters at the corners, clear of the ring, their crowns (up to 2.75 m across the corners) inside the lot.
        if (cornerTrees && h.X >= 7f && h.Y >= 7f)
        {
            foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in backCorners ? new[] { -1f, 1f } : new[] { 1f })
            {
                var local = new Vector2(sx * (h.X - 2.8f), sy * (h.Y - 2.8f));
                if (Vector2.Distance(local, middle) < ring + 3.2f || seats.Any(q => Vector2.Distance(q, local) < 2.4f)) continue;
                AddPlanter(blocks, frame.ToWorld(local), 1.2f, frame.Yaw, ref rng);
            }
        }

        // Lamps along the front and back edges.
        float run = MathF.Max(0f, h.X - 5.5f);
        int lamps = Math.Max(1, (int)(run * 2f / 9f) + 1);
        for (int i = 0; i < lamps; i++)
        {
            float x = lamps == 1 ? 0f : -run + run * 2f * i / (lamps - 1);
            foreach (float y in variant == ScreenPlaza ? new[] { h.Y - 0.6f } : new[] { -h.Y + 0.6f, h.Y - 0.6f })
            {
                if (seats.Any(q => Vector2.Distance(q, new Vector2(x, y)) < 1.4f)) continue;
                if (variant == GrovePlaza && MathF.Abs(x) > 1.6f) continue; // the grove lights itself: lamps only on its path
                AddLamp(blocks, frame.ToWorld(new Vector2(x, y)), frame.Yaw, district == DistrictType.CorpCore ? ColdLight : WarmLight);
            }
        }

        // Corporate plazas: lit pylons either side of the way in.
        if (large && district == DistrictType.CorpCore)
        {
            byte color = (byte)rng.Range(0, 6);
            foreach (float sx in new[] { -1f, 1f })
            {
                var at = frame.ToWorld(new Vector2(sx * 4f, h.Y - 3f));
                var plinth = new Obb2(at, new Vector2(0.6f), frame.Yaw);
                if (seats.Any(q => Vector2.Distance(q, new Vector2(sx * 4f, h.Y - 3f)) < 1.8f)) continue;
                float top = PavedTop(plinth) + 0.4f;
                Stand(blocks, plinth, 0.4f, BlockKind.Monument, Concrete);
                Add(blocks, new Obb2(at, new Vector2(0.3f), frame.Yaw), top, top + 6f, BlockKind.Sign, color);
            }
        }
    }

    /// <summary>
    /// A fountain basin: a low square rim round a concrete floor holding water, a pedestal in the middle with a
    /// bowl and a spout on it.
    /// Returns how far it reaches from its center.
    /// </summary>
    private float AddFountain(List<Block> blocks, Vector2 at, float yaw, ref Rng rng, bool large)
    {
        float r = large ? rng.Range(4f, 5.5f) : rng.Range(2.2f, 3f);
        var basin = new Obb2(at, new Vector2(r), yaw);
        var (low, high) = Terrain.RangeUnder(basin);
        float bottom = low - 0.2f, rim = high + PavingLift + 0.6f;
        const float Wall = 0.4f;
        Add(blocks, Local(basin, -r, r, -r, -r + Wall), bottom, rim, BlockKind.Monument, Concrete);
        Add(blocks, Local(basin, -r, r, r - Wall, r), bottom, rim, BlockKind.Monument, Concrete);
        Add(blocks, Local(basin, -r, -r + Wall, -r + Wall, r - Wall), bottom, rim, BlockKind.Monument, Concrete);
        Add(blocks, Local(basin, r - Wall, r, -r + Wall, r - Wall), bottom, rim, BlockKind.Monument, Concrete);

        float floor = high + PavingLift;
        float inner = r - Wall;
        Add(blocks, Local(basin, -inner, inner, -inner, inner), bottom, floor + 0.1f, BlockKind.Monument, Concrete);
        Add(blocks, Local(basin, -inner, inner, -inner, inner), floor + 0.1f, rim - 0.15f, BlockKind.Water);
        float bowl = large ? 1.4f : 0.9f;
        Add(blocks, Local(basin, -0.5f, 0.5f, -0.5f, 0.5f), bottom, floor + 1.3f, BlockKind.Monument, Bronze);
        Add(blocks, Local(basin, -bowl, bowl, -bowl, bowl), floor + 1.3f, floor + 1.6f, BlockKind.Monument, Concrete);
        Add(blocks, Local(basin, -0.2f, 0.2f, -0.2f, 0.2f), floor + 1.6f, floor + 2.4f, BlockKind.Monument, Bronze);
        return r;
    }

    /// <summary>A grove: trees in planters on a grid, a path down the middle with benches along it facing in.</summary>
    private void AddGrove(List<Block> blocks, Obb2 frame, ref Rng rng, List<Vector2> seats)
    {
        var h = frame.HalfExtents;
        var rows = new List<float>();
        for (float y = -h.Y + 2.8f; y <= h.Y - 2.8f; y += 5.5f) rows.Add(y);
        for (float x = 2.75f; x <= h.X - 2.8f; x += 5.5f)
        foreach (float sx in new[] { -1f, 1f })
        foreach (float y in rows)
        {
            AddPlanter(blocks, frame.ToWorld(new Vector2(sx * x, y)), 1f, frame.Yaw, ref rng, 0.9f);
        }

        // Benches along the path, between the rows of trees.
        for (int i = 0; i + 1 < rows.Count; i++)
        {
            float y = (rows[i] + rows[i + 1]) * 0.5f;
            foreach (float sx in new[] { -1f, 1f })
            {
                if (!rng.Chance(0.75f)) continue;
                AddBench(blocks, frame.ToWorld(new Vector2(sx * 1.7f, y)), frame.Yaw + (sx > 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f));
                seats.Add(new Vector2(sx * 1.7f, y));
            }
        }
    }

    /// <summary>A giant screen at the back on two posts under a beam, rows of benches facing it.</summary>
    private void AddScreen(List<Block> blocks, Obb2 frame, ref Rng rng, List<Vector2> seats)
    {
        var h = frame.HalfExtents;
        float w = MathF.Min(h.X - 4f, 9f), ys = -h.Y + 1.6f;
        float g = PavedTop(Local(frame, -w - 1.2f, w + 1.2f, ys - 0.5f, ys + 0.5f));
        foreach (float sx in new[] { -1f, 1f })
        {
            var post = Between(frame, sx * (w + 0.1f), sx * (w + 0.9f), ys - 0.4f, ys + 0.4f);
            Add(blocks, post, Terrain.RangeUnder(post).Low - 0.2f, g + 10.5f, BlockKind.Monument, DarkRoof);
        }

        Add(blocks, Local(frame, -w - 1.2f, w + 1.2f, ys - 0.5f, ys + 0.5f), g + 10.5f, g + 11.3f, BlockKind.Monument, DarkRoof);
        Add(blocks, Local(frame, -w, w, ys - 0.1f, ys + 0.1f), g + 3.5f, g + 10.5f, BlockKind.Sign, (byte)rng.Range(0, 6));

        for (float y = ys + 6f; y <= h.Y - 5f; y += 2.6f)
        for (float x = -w + 1f; x <= w - 1f; x += 2.4f)
        {
            if (MathF.Abs(x) < 1.3f) continue; // an aisle up the middle
            AddBench(blocks, frame.ToWorld(new Vector2(x, y)), frame.Yaw + MathF.PI);
            seats.Add(new Vector2(x, y));
        }
    }

    /// <summary>
    /// A monument on a stepped plinth: an obelisk, a twisted stack of slabs, a giant statue raising a
    /// torch, or a corporate monolith with its logo lit on both faces. Returns how far it reaches from its center.
    /// </summary>
    private float AddMonument(List<Block> blocks, Vector2 at, float yaw, ref Rng rng, bool large)
    {
        float half = large ? rng.Range(3.2f, 4.2f) : rng.Range(1.6f, 2.2f);
        int tiers = large ? 3 : 2;
        var plinth = new Obb2(at, new Vector2(half), yaw);
        var (low, high) = Terrain.RangeUnder(plinth);
        float top = high + PavingLift;
        for (int t = 0; t < tiers; t++)
        {
            float next = top + 0.45f;
            Add(blocks, new Obb2(at, new Vector2(half - t * 0.7f), yaw), t == 0 ? low - 0.3f : top, next, BlockKind.Monument, Concrete);
            top = next;
        }

        float room = Config.BandTop(Config.MaxBand) - top - 1f;
        int type = rng.Range(0, large ? 4 : 2);
        if (type == 2 && room < 15f) type = 0;
        var frame = new Obb2(at, new Vector2(1f), yaw);
        switch (type)
        {
            case 0:
            {
                // An obelisk.
                float tall = MathF.Min(large ? rng.Range(14f, 24f) : rng.Range(5f, 8f), room);
                float w = large ? 1.1f : 0.55f;
                Add(blocks, new Obb2(at, new Vector2(w), yaw), top, top + tall * 0.75f, BlockKind.Monument, Bronze);
                Add(blocks, new Obb2(at, new Vector2(w * 0.8f), yaw), top + tall * 0.75f, top + tall * 0.95f, BlockKind.Monument, Bronze);
                Add(blocks, new Obb2(at, new Vector2(w * 0.45f), yaw), top + tall * 0.95f, top + tall, BlockKind.Monument, Bronze);
                break;
            }
            case 1:
            {
                // Slabs stacked, each turned a little further: a twisting tower.
                int count = large ? rng.Range(10, 16) : rng.Range(4, 7);
                float sx = large ? 2.8f : 1.3f, sy = large ? 0.9f : 0.45f, slab = large ? 0.9f : 0.6f;
                count = Math.Min(count, (int)(room / slab));
                float twist = rng.Range(0.14f, 0.24f) * (rng.Chance(0.5f) ? 1f : -1f);
                for (int k = 0; k < count; k++)
                {
                    Add(blocks, new Obb2(at, new Vector2(sx, sy), yaw + k * twist), top + k * slab, top + (k + 1) * slab, BlockKind.Monument, Bronze);
                }

                return MathF.Max(half, sx + sy);
            }
            case 2:
            {
                // A giant on a pedestal, one arm raising a torch.
                Add(blocks, new Obb2(at, new Vector2(1.6f, 1.2f), yaw), top, top + 3f, BlockKind.Monument, Concrete);
                top += 3f;
                Add(blocks, Local(frame, -0.95f, -0.15f, -0.35f, 0.35f), top, top + 4.2f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, 0.15f, 0.95f, -0.35f, 0.35f), top, top + 4.2f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -1.4f, 1.4f, -0.55f, 0.55f), top + 4.2f, top + 7.8f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -2f, -1.45f, -0.3f, 0.3f), top + 4.6f, top + 7.7f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, 1.45f, 2f, -0.3f, 0.3f), top + 7f, top + 10.6f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, 1.35f, 2.1f, -0.4f, 0.4f), top + 10.6f, top + 11.4f, BlockKind.Sign, WarmLight);
                Add(blocks, Local(frame, -0.5f, 0.5f, -0.45f, 0.45f), top + 7.8f, top + 9f, BlockKind.Monument, Bronze);
                break;
            }
            default:
            {
                // A corporate monolith, its logo lit on both faces.
                float tall = MathF.Min(rng.Range(12f, 18f), room);
                Add(blocks, new Obb2(at, new Vector2(3f, 0.6f), yaw), top, top + tall, BlockKind.Monument, DarkRoof);
                byte color = (byte)rng.Range(0, 6);
                Add(blocks, Local(frame, -2.4f, 2.4f, 0.62f, 0.7f), top + tall * 0.45f, top + tall * 0.85f, BlockKind.Sign, color);
                Add(blocks, Local(frame, -2.4f, 2.4f, -0.7f, -0.62f), top + tall * 0.45f, top + tall * 0.85f, BlockKind.Sign, color);
                return MathF.Max(half, 3.1f);
            }
        }

        return half;
    }
}
