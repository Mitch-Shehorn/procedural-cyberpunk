using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>Ruined megastructures in the Slag: towers broken off and left, a wood grown up around them.</summary>
public sealed partial class CityGenerator
{
    /// <summary>Chance a Slag region has ruined towers where a site fits.</summary>
    private const float RuinsChance = 0.6f;

    private void PlanRuins(int r, int s, List<Megastructure> found)
    {
        var region = new Rect2(r * MegaRegionSize, s * MegaRegionSize, (r + 1) * MegaRegionSize, (s + 1) * MegaRegionSize);
        var rng = new Rng(Hash(WorldSeed, Salt.Ruins, r, s));
        if (!rng.Chance(RuinsChance)) return;

        ulong id = Hash(WorldSeed, Salt.Ruins, r, s, 1);
        var siteRng = new Rng(id);
        var m = PlanSite(region, ref siteRng, MegastructureKind.RuinedTowers, id, DistrictType.Slag, 10f, 13f, 26f, 13f, 22f, 15, 34);
        if (m is null || Clashes(m, found)) return;
        found.Add(new Megastructure
        {
            Id = m.Id,
            Kind = m.Kind,
            Variant = m.Variant,
            Floors = m.Floors,
            Site = m.Site,
            Level = Terrain.RangeUnder(m.Site).Low,
            Zones = m.Zones,
        });
    }

    /// <summary>
    /// One tower, or two side by side where the site is wide: each a 3 × 3 grid of shafts broken off at different
    /// heights, one side fallen further; bare columns sticking up from the highest, a floor still hanging on some;
    /// rubble on the ledges and trees rooted in them; heaps of rubble and a wood of trees on the ground around.
    /// </summary>
    private void AddRuinedTowers(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Ruins, 2));
        var f = m.Site;
        var h = f.HalfExtents;
        byte shade = (byte)rng.Range(0, 4);
        var towers = new List<Obb2>();
        if (h.X >= 21f && rng.Chance(0.6f))
        {
            float t = MathF.Min(MathF.Min(h.X * 0.5f - 3f, h.Y * 0.55f), rng.Range(7f, 10f));
            foreach (float side in new[] { -1f, 1f }) towers.Add(Local(f, side * h.X * 0.5f - t, side * h.X * 0.5f + t, -t, t));
        }
        else
        {
            float t = MathF.Min(h.X, h.Y) * rng.Range(0.45f, 0.6f);
            towers.Add(Local(f, -t, t, -t, t));
        }

        float full = m.Floors * PlaceSite.LevelHeight;
        foreach (var tower in towers)
        {
            float low = Terrain.RangeUnder(tower).Low;
            float height = full * rng.Range(0.6f, 1f);
            float broken = height * rng.Range(0.55f, 0.9f);
            int fallen = rng.Range(0, 4);    // the side that came down furthest: -X, +X, -Y, +Y
            float c = tower.HalfExtents.X * 2f / 3f;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                bool onFallen = (fallen == 0 && i == 0) || (fallen == 1 && i == 2) || (fallen == 2 && j == 0) || (fallen == 3 && j == 2);
                float top = low + MathF.Max(10f, broken - rng.Range(0f, 18f) - (onFallen ? broken * rng.Range(0.3f, 0.6f) : 0f));
                float x0 = -tower.HalfExtents.X + c * i, y0 = -tower.HalfExtents.Y + c * j;
                var shaft = Local(tower, x0, x0 + c, y0, y0 + c);
                Add(blocks, shaft, low - FoundationDepth, top, BlockKind.Building, shade);

                float pick = rng.NextFloat();
                if (pick < 0.35f)
                {
                    // Bare columns at the shaft's corners, and on some a floor slab still on them.
                    float rise = rng.Range(2.5f, 8f);
                    foreach (float cx in new[] { 0.5f, c - 0.5f })
                    foreach (float cy in new[] { 0.5f, c - 0.5f })
                    {
                        Add(blocks, Local(shaft, -c * 0.5f + cx - 0.25f, -c * 0.5f + cx + 0.25f, -c * 0.5f + cy - 0.25f, -c * 0.5f + cy + 0.25f),
                            top - 0.1f, top + rise * rng.Range(0.7f, 1f), BlockKind.Column);
                    }

                    if (rise > 4.5f && rng.Chance(0.5f)) Add(blocks, shaft.Shrink(0.15f), top + 4f, top + 4.3f, BlockKind.Skeleton);
                }
                else if (pick < 0.7f)
                {
                    // Rubble on the ledge, a tree rooted in it.
                    var heap = new Obb2(shaft.ToWorld(new Vector2(rng.Range(-1f, 1f), rng.Range(-1f, 1f))), new Vector2(rng.Range(1f, 2f), rng.Range(0.8f, 1.8f)),
                        shaft.Yaw + rng.Range(-0.6f, 0.6f));
                    Add(blocks, heap, top - 0.3f, top + rng.Range(0.4f, 1.2f), BlockKind.Rubble);
                    if (rng.Chance(0.6f)) AddTree(blocks, shaft.ToWorld(new Vector2(rng.Range(-1.5f, 1.5f), rng.Range(-1.5f, 1.5f))), shaft.Yaw, ref rng, top, rng.Range(0.6f, 0.9f));
                }
            }
        }

        // Rubble heaps and a wood on the ground round the towers.
        int heaps = rng.Range(5, 11);
        for (int i = 0; i < heaps; i++)
        {
            var at = new Vector2(rng.Range(-h.X + 2f, h.X - 2f), rng.Range(-h.Y + 2f, h.Y - 2f));
            var heap = new Obb2(f.ToWorld(at), new Vector2(rng.Range(1f, 2.5f), rng.Range(0.8f, 2f)), f.Yaw + rng.Range(-0.6f, 0.6f));
            if (towers.Any(t => t.Shrink(-0.5f).Overlaps(heap, 0f)) || !f.Shrink(0.3f).Contains(heap.Center)) continue;
            float floor = Terrain.RangeUnder(heap).Low - 0.3f;
            Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.5f, 2f), BlockKind.Rubble);
        }

        int trees = (int)(h.X * h.Y / 22f);
        var planted = new List<Vector2>();
        for (int i = 0; i < trees; i++)
        {
            var local = new Vector2(rng.Range(-h.X + 2.5f, h.X - 2.5f), rng.Range(-h.Y + 2.5f, h.Y - 2.5f));
            float scale = rng.Range(0.9f, 1.5f);
            var at = f.ToWorld(local);
            if (towers.Any(t => t.Shrink(-2.5f * scale).Contains(at)) || planted.Any(p => Vector2.Distance(p, at) < 3.2f * scale)) continue;
            planted.Add(at);
            AddTree(blocks, at, f.Yaw + rng.Range(0f, 1.5f), ref rng, null, scale);
        }
    }
}
