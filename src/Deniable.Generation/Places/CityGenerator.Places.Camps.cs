using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find (the Slag): camps.
public sealed partial class CityGenerator
{
    /// <summary>Tents pitched where they fit, lean-to tarps on poles, burning barrels, a shack or two, heaps.</summary>
    private void AddCamp(List<Block> blocks, Obb2 frame, ref Rng rng)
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

        Obb2 Somewhere(Vector2 half, ref Rng r) => new(frame.ToWorld(new Vector2(r.Range(-h.X, h.X), r.Range(-h.Y, h.Y))), half, r.Range(0f, MathF.PI * 2f));

        int tries = (int)(h.X * h.Y / 6f) + 6;
        for (int i = 0; i < tries; i++)
        {
            float roll = rng.NextFloat();
            if (roll < 0.45f)
            {
                // A tent: two sloping sheets meeting at a ridge.
                var tent = Somewhere(new Vector2(1.1f, 1.6f), ref rng);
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
                var tarp = Somewhere(new Vector2(rng.Range(1f, 1.6f), rng.Range(1f, 1.4f)), ref rng);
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
                var barrel = Somewhere(new Vector2(0.3f), ref rng);
                if (!Fits(barrel)) continue;
                taken.Add(barrel);
                var (low, high) = Terrain.RangeUnder(barrel);
                Add(blocks, barrel, low - 0.1f, high + 0.9f, BlockKind.Stack);
                Add(blocks, new Obb2(barrel.Center, new Vector2(0.22f), barrel.Yaw), high + 0.9f, high + 1.15f, BlockKind.Sign, rng.Chance(0.5f) ? (byte)5 : WarmLight);
            }
            else if (roll < 0.93f)
            {
                var shack = Somewhere(new Vector2(rng.Range(1.2f, 2f), rng.Range(1f, 1.6f)), ref rng);
                if (!Fits(shack)) continue;
                taken.Add(shack);
                var (low, high) = Terrain.RangeUnder(shack);
                Add(blocks, shack, low - 0.1f, high + rng.Range(2.1f, 2.6f), BlockKind.Shack, (byte)rng.Range(0, 6));
            }
            else
            {
                var heap = Somewhere(new Vector2(rng.Range(0.6f, 1.4f), rng.Range(0.5f, 1.1f)), ref rng);
                if (!Fits(heap)) continue;
                taken.Add(heap);
                float floor = Terrain.RangeUnder(heap).Low - 0.3f;
                Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.5f, 1.3f), BlockKind.Rubble);
            }
        }
    }
}
