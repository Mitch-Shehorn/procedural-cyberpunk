using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: shrines (a gate and house, a pagoda, a statue, or scrap in the Slag).
public sealed partial class CityGenerator
{
    /// <summary>
    /// A small shrine on a paved path past stone lanterns and an incense burner: a red gate on the street
    /// and, on a platform at the back, a shrine house, a three-tiered pagoda or a seated statue; trees beside
    /// it. The Slag's are scrap: a shack under a rusted roof, candles on crates, lanterns strung across.
    /// </summary>
    private void AddShrine(List<Block> blocks, Obb2 frame, ref Rng rng, byte variant)
    {
        var h = frame.HalfExtents;
        Pave(blocks, Local(frame, -1.2f, 1.2f, -h.Y + 1f, h.Y), StonePaving);
        float yc = -h.Y + 2.05f; // the platform's middle

        if (variant == ScrapShrine)
        {
            var shack = Local(frame, -1.5f, 1.5f, -h.Y + 0.6f, -h.Y + 2.8f);
            var (sl, sh) = Terrain.RangeUnder(shack);
            Add(blocks, shack, sl - 0.1f, sh + 2.3f, BlockKind.Shack, (byte)rng.Range(0, 6));
            Add(blocks, Local(frame, -1.9f, 1.9f, -h.Y + 0.4f, -h.Y + 3.3f), sh + 2.3f, sh + 2.45f, BlockKind.Roof, 1);
            foreach (float cx in new[] { -0.8f, 0.6f })
            {
                var crate = Local(frame, cx - 0.35f, cx + 0.35f, -h.Y + 3.1f, -h.Y + 3.7f);
                var (cl, ch) = Terrain.RangeUnder(crate);
                Add(blocks, crate, cl - 0.1f, ch + 0.5f, BlockKind.Stall, (byte)rng.Range(0, 6));
                for (int k = 0; k < 3; k++)
                {
                    float x = cx + rng.Range(-0.25f, 0.25f), y = -h.Y + 3.4f + rng.Range(-0.2f, 0.2f);
                    Add(blocks, Local(frame, x - 0.04f, x + 0.04f, y - 0.04f, y + 0.04f), ch + 0.5f, ch + 0.5f + rng.Range(0.1f, 0.22f), BlockKind.Sign, WarmLight);
                }
            }

            AddLanternString(blocks, frame, h.Y - 1.2f, h.X - 0.3f, ref rng);
            return;
        }

        if (variant != StatueShrine || rng.Chance(0.5f))
        {
            // The gate.
            float yg = h.Y - 1.4f;
            float g = PavedTop(Local(frame, -2.5f, 2.5f, yg - 0.3f, yg + 0.3f));
            foreach (float sx in new[] { -1f, 1f })
            {
                var post = Local(frame, sx > 0f ? 1.4f : -1.8f, sx > 0f ? 1.8f : -1.4f, yg - 0.2f, yg + 0.2f);
                Add(blocks, post, Terrain.RangeUnder(post).Low - 0.2f, g + 3.4f, BlockKind.Monument, Lacquer);
            }

            Add(blocks, Local(frame, -2.5f, 2.5f, yg - 0.28f, yg + 0.28f), g + 3.4f, g + 3.78f, BlockKind.Monument, Lacquer);
            Add(blocks, Local(frame, -2f, 2f, yg - 0.12f, yg + 0.12f), g + 2.75f, g + 3f, BlockKind.Monument, Lacquer);
        }

        // The platform, and on it a house, a pagoda or a statue, offerings lit in front.
        var platform = Local(frame, -2f, 2f, -h.Y + 0.5f, -h.Y + 3.6f);
        var (low, high) = Terrain.RangeUnder(platform);
        float hp = high + 0.45f;
        Add(blocks, platform, low - 0.2f, hp, BlockKind.Monument, Concrete);
        switch (variant)
        {
            case PagodaShrine:
            {
                float t = hp;
                for (int k = 0; k < 3; k++)
                {
                    float b = 1.1f - k * 0.2f, r = 1.6f - k * 0.25f;
                    Add(blocks, Local(frame, -b, b, yc - b, yc + b), t, t + 1.5f, BlockKind.Monument, Lacquer);
                    Add(blocks, Local(frame, -r, r, yc - r, yc + r), t + 1.5f, t + 1.75f, BlockKind.Monument, DarkRoof);
                    t += 1.75f;
                }

                Add(blocks, Local(frame, -0.08f, 0.08f, yc - 0.08f, yc + 0.08f), t, t + 1.2f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -0.7f, 0.7f, -h.Y + 3.25f, -h.Y + 3.5f), hp, hp + 0.3f, BlockKind.Sign, WarmLight);
                break;
            }
            case StatueShrine:
                Add(blocks, Local(frame, -0.9f, 0.9f, yc - 0.7f, yc + 0.7f), hp, hp + 0.5f, BlockKind.Monument, Concrete);
                Add(blocks, Local(frame, -0.85f, 0.85f, yc - 0.55f, yc + 0.45f), hp + 0.5f, hp + 1f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -0.5f, 0.5f, yc - 0.45f, yc + 0.15f), hp + 1f, hp + 2f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -0.25f, 0.25f, yc - 0.3f, yc), hp + 2f, hp + 2.45f, BlockKind.Monument, Bronze);
                Add(blocks, Local(frame, -0.7f, 0.7f, yc + 0.8f, yc + 1f), hp, hp + 0.2f, BlockKind.Sign, WarmLight);
                break;
            default:
                Add(blocks, Local(frame, -1.3f, 1.3f, -h.Y + 0.8f, -h.Y + 2.9f), hp, hp + 2.2f, BlockKind.Monument, Lacquer);
                Add(blocks, Local(frame, -1.8f, 1.8f, -h.Y + 0.4f, -h.Y + 3.3f), hp + 2.2f, hp + 2.5f, BlockKind.Monument, DarkRoof);
                Add(blocks, Local(frame, -1.5f, 1.5f, -h.Y + 1.2f, -h.Y + 2.5f), hp + 2.5f, hp + 2.9f, BlockKind.Monument, DarkRoof);
                Add(blocks, Local(frame, -0.7f, 0.7f, -h.Y + 2.95f, -h.Y + 3.2f), hp, hp + 0.3f, BlockKind.Sign, WarmLight);
                break;
        }

        // Stone lanterns either side of the path, an incense burner on it.
        float yl = (-h.Y + 3.6f + h.Y - 1.4f) * 0.5f;
        foreach (float sx in new[] { -1.9f, 1.9f })
        {
            var post = Local(frame, sx - 0.18f, sx + 0.18f, yl - 0.18f, yl + 0.18f);
            float gl = PavedTop(post);
            Add(blocks, post, Terrain.RangeUnder(post).Low - 0.1f, gl + 1.1f, BlockKind.Monument, Concrete);
            Add(blocks, Local(frame, sx - 0.26f, sx + 0.26f, yl - 0.26f, yl + 0.26f), gl + 1.1f, gl + 1.5f, BlockKind.Sign, WarmLight);
            Add(blocks, Local(frame, sx - 0.33f, sx + 0.33f, yl - 0.33f, yl + 0.33f), gl + 1.5f, gl + 1.62f, BlockKind.Monument, DarkRoof);
        }

        Stand(blocks, Local(frame, -0.35f, 0.35f, -h.Y + 4.05f, -h.Y + 4.75f), 0.8f, BlockKind.Monument, Bronze);

        if (h.X >= 5.6f)
        {
            foreach (float sx in new[] { -1f, 1f })
            {
                AddTree(blocks, frame.ToWorld(new Vector2(sx * (h.X - 2f), -h.Y + 2.1f)), frame.Yaw, ref rng, scale: 0.7f);
            }
        }
    }
}
