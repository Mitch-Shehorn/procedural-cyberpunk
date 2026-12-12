using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>Corporate megastructures: Corp Core is littered with them (that is where most missions take place).</summary>
public sealed partial class CityGenerator
{
    /// <summary>Tries at a corporate megastructure per region, and the chance each goes ahead where its site fits.</summary>
    private const int CorpSiteTries = 4;
    private const float CorpChance = 0.85f;

    /// <summary>Building styles past the four shades: the finishes corporate megastructures are clad in (dark glass,
    /// bronze, pale stone). The renderer colors them its own way and keeps the district's window lights.</summary>
    public const byte GlassFinish = 4, BronzeFinish = 5, StoneFinish = 6;

    /// <summary>A corporate megastructure's finish: mostly dark glass.</summary>
    private static byte CorporateFinish(ref Rng rng)
    {
        float roll = rng.NextFloat();
        return roll < 0.5f ? GlassFinish : roll < 0.75f ? BronzeFinish : StoneFinish;
    }

    /// <summary>Most a corporate plaza may stand above the ground at its lowest point (its steps and walls take that up).</summary>
    private const float CorpMaxRelief = 3f;

    /// <summary>Ground kept clear round a megastructure's site (no lots, no entrances), past its own edge.</summary>
    private const float CorpMargin = 3f;

    /// <summary>
    /// Corporate megastructures for region (r, s): a few tries, each a kind and a size, at a site over Corp Core ground
    /// that fits between the streets (and clear of highways and of everything planned before it in the region).
    /// </summary>
    private void PlanCorporate(int r, int s, List<Megastructure> found)
    {
        var region = new Rect2(r * MegaRegionSize, s * MegaRegionSize, (r + 1) * MegaRegionSize, (s + 1) * MegaRegionSize);
        var rng = new Rng(Hash(WorldSeed, Salt.Corporate, r, s));
        for (int k = 0; k < CorpSiteTries; k++)
        {
            bool go = rng.Chance(CorpChance);
            float roll = rng.NextFloat();
            var kind = roll < 0.32f ? MegastructureKind.CorpTower
                : roll < 0.52f ? MegastructureKind.CorpPyramid
                : roll < 0.78f ? MegastructureKind.TowerBundle
                : MegastructureKind.Gateway;
            ulong id = Hash(WorldSeed, Salt.Corporate, r, s, k);
            var siteRng = new Rng(id);
            if (!go) continue;

            var m = kind switch
            {
                MegastructureKind.CorpTower => PlanSite(region, ref siteRng, kind, id, DistrictType.CorpCore, CorpMaxRelief, 14f, 30f, 18f, 34f, 36, 64),
                MegastructureKind.CorpPyramid => PlanSite(region, ref siteRng, kind, id, DistrictType.CorpCore, CorpMaxRelief, 15f, 32f, 18f, 34f, 14, 22),
                MegastructureKind.TowerBundle => PlanSite(region, ref siteRng, kind, id, DistrictType.CorpCore, CorpMaxRelief, 13f, 28f, 17f, 32f, 44, 72),
                _ => PlanGateway(region, ref siteRng, id),
            };
            if (m is not null && !Clashes(m, found)) found.Add(m);
        }
    }

    /// <summary>Whether a planned megastructure's zones meet those of one planned before it.</summary>
    private static bool Clashes(Megastructure m, List<Megastructure> found) =>
        found.Any(o => o.Zones.Any(a => m.Zones.Any(b => a.Overlaps(b, 0f))));

    /// <summary>Street pieces near an area, local and arterial, each with how far a structure keeps from its centerline.</summary>
    private List<(Vector2 A, Vector2 B, float Keep)> KeepFrom(Rect2 area)
    {
        var near = new List<(Vector2, Vector2, float)>();
        foreach (var e in Roads.EdgesNear(area, RoadClass.Local).Concat(Roads.EdgesNear(area, RoadClass.Arterial)).Concat(Roads.CanalsNear(area)))
        foreach (var sg in e.Segments)
        {
            near.Add((sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback));
        }

        foreach (var e in Roads.EdgesNear(area.Expand(40f), RoadClass.Highway))
        foreach (var sg in e.Segments)
        {
            near.Add((sg.A, sg.B, e.Width * 0.5f + 10f));
        }

        return near;
    }

    private static bool ClearOf(Obb2 box, List<(Vector2 A, Vector2 B, float Keep)> streets)
    {
        foreach (var (a, b, keep) in streets)
        {
            if (box.IntersectsSegment(a, b, keep)) return false;
        }

        return true;
    }

    /// <summary>
    /// A site for a megastructure: a few tries at a spot over the district's ground, turned square to the nearest street,
    /// as big as fits between the streets (down to the smallest size), not too steep, inside the region; faced toward
    /// its nearest street. <see cref="Megastructure.Level"/> is the highest ground under it plus the paving's lift.
    /// </summary>
    private Megastructure? PlanSite(Rect2 region, ref Rng rng, MegastructureKind kind, ulong id, DistrictType district, float maxRelief,
        float minX, float maxX, float minY, float maxY, int minFloors, int maxFloors)
    {
        int floors = rng.Range(minFloors, maxFloors + 1);
        byte variant = (byte)rng.Range(0, 4);
        int fits = 0;
        for (int attempt = 0; attempt < 30 && fits < 6; attempt++)
        {
            var c = new Vector2(rng.Range(region.MinX + 30f, region.MaxX - 30f), rng.Range(region.MinZ + 30f, region.MaxZ - 30f));
            float heading = StreetHeadingNear(c) + (rng.Chance(0.5f) ? 0f : MathF.PI * 0.5f);
            float wantX = rng.Range(minX, maxX), wantY = rng.Range(minY, maxY);
            if (Districts.GetDistrict(c.X, c.Y) != district) continue;

            // Centered between the streets either way, as big as the room there allows.
            var streets = KeepFrom(new Rect2(c.X - 75f, c.Y - 75f, c.X + 75f, c.Y + 75f));
            var ax = new Vector2(MathF.Cos(heading), MathF.Sin(heading));
            var ay = new Vector2(-ax.Y, ax.X);
            float room(Vector2 from, Vector2 dir)
            {
                for (float d = 0f; d < 70f; d += 2f)
                {
                    var p = from + dir * d;
                    foreach (var (a, b, keep) in streets)
                    {
                        if (GeometryMath.DistanceToSegment(p, a, b) < keep) return MathF.Max(0f, d - 1f);
                    }
                }

                return 70f;
            }

            float px = room(c, ax), nx = room(c, -ax);
            if (px + nx < 2f) continue;    // on a street
            fits++;
            c += ax * ((px - nx) * 0.5f);
            float py = room(c, ay), ny = room(c, -ay);
            c += ay * ((py - ny) * 0.5f);

            // The site's deeper side (its Y, the building behind the plaza) goes where there is more room.
            float roomX = (px + nx) * 0.5f - 1f, roomY = (py + ny) * 0.5f - 1f;
            float hx, hy;
            if (roomX > roomY)
            {
                heading += MathF.PI * 0.5f;
                float swap = roomX;
                roomX = roomY;
                roomY = swap;
            }

            hx = MathF.Min(wantX, roomX);
            hy = MathF.Min(wantY, roomY);
            if (hx < minX || hy < minY) continue;

            var site = new Obb2(c, new Vector2(hx, hy), heading);
            if (!ClearOf(site, streets) || Districts.GetDistrict(c.X, c.Y) != district) continue;
            if (site.Corners().Count(p => Districts.GetDistrict(p.X, p.Y) == district) < 3) continue;
            var zone = site.Shrink(-CorpMargin);
            if (!Inside(zone, region)) continue;
            var (low, high) = Terrain.RangeUnder(site);
            if (high - low > maxRelief) continue;

            var frame = FacingNearestStreet(site, streets);
            float level = high + PavingLift;
            int top = (int)((Config.BandTop(Config.MaxBand) - 12f - level) / PlaceSite.LevelHeight);
            return new Megastructure
            {
                Id = id,
                Kind = kind,
                Variant = variant,
                Floors = Math.Min(floors, top),
                Site = frame,
                Level = level,
                Zones = new[] { zone },
            };
        }

        return null;
    }

    private static bool Inside(Obb2 box, Rect2 region)
    {
        var b = box.Bounds();
        return b.MinX >= region.MinX + 2f && b.MinZ >= region.MinZ + 2f && b.MaxX <= region.MaxX - 2f && b.MaxZ <= region.MaxZ - 2f;
    }

    /// <summary>The site turned so its local +Y points out of the side nearest a street (half extents swapped to match).</summary>
    private static Obb2 FacingNearestStreet(Obb2 site, List<(Vector2 A, Vector2 B, float Keep)> streets)
    {
        var h = site.HalfExtents;
        var sides = new[] { site.AxisZ, -site.AxisZ, site.AxisX, -site.AxisX };
        var reach = new[] { h.Y, h.Y, h.X, h.X };
        int best = 0;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            var edge = site.Center + sides[i] * reach[i];
            foreach (var (a, b, keep) in streets)
            {
                float d = GeometryMath.DistanceToSegment(edge, a, b) - keep;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }
        }

        var facing = sides[best];
        var half = best < 2 ? h : new Vector2(h.Y, h.X);
        return new Obb2(site.Center, half, MathF.Atan2(-facing.X, facing.Y));
    }

    // ---- the plaza

    /// <summary>
    /// A corporate plaza: a level concrete base over the site, walled where the ground falls away and railed where
    /// it drops 0.3 m or more, broad steps across its front from the ground below, stone paving, planted trees and
    /// lamps down its sides, and a lit pylon with the company's name at a front corner. Returns the plaza's top.
    /// </summary>
    private float AddCorpPlaza(List<Block> blocks, Megastructure m, ref Rng rng, float buildingFront)
    {
        var f = m.Site;
        var h = f.HalfExtents;
        float level = m.Level;

        // Steps across the front where the plaza stands above the ground there.
        var frontStrip = Local(f, -h.X, h.X, h.Y - 0.5f, h.Y);
        float foot = Terrain.RangeUnder(frontStrip).Low;
        int steps = level - foot > 0.12f ? Math.Max(1, (int)MathF.Round((level - foot) / StairRiser)) : 0;
        float front = steps > 0 ? h.Y - steps * StairTread : h.Y;
        Add(blocks, Local(f, -h.X, h.X, -h.Y, front), Terrain.RangeUnder(f).Low - FoundationDepth, level, BlockKind.RetainingWall);
        if (steps > 0)
        {
            AddStairsIn(blocks, f, -h.X + 1.5f, h.X - 1.5f, front, h.Y, foot, level, towardPositiveZ: false);
            foreach (float side in new[] { -1f, 1f })
            {
                // Cheek walls beside the steps, the plaza's base carried out to the front edge.
                float x0 = side < 0f ? -h.X : h.X - 1.5f, x1 = side < 0f ? -h.X + 1.5f : h.X;
                var cheek = Local(f, x0, x1, front, h.Y);
                Add(blocks, cheek, Terrain.RangeUnder(cheek).Low - FoundationDepth, level, BlockKind.RetainingWall);
            }
        }

        // Paving, a centimeter over the base.
        for (float x0 = -h.X + 0.3f; x0 < h.X - 0.31f; x0 += 8f)
        for (float y0 = -h.Y + 0.3f; y0 < front - 0.31f; y0 += 8f)
        {
            Add(blocks, Local(f, x0, MathF.Min(x0 + 8f, h.X - 0.3f), y0, MathF.Min(y0 + 8f, front - 0.3f)), level - 0.01f, level + 0.01f,
                BlockKind.Paving, StonePaving);
        }

        // Railings round the edges that drop away (sides and back).
        foreach (var (x0, x1, y0, y1) in new[]
        {
            (-h.X + 0.05f, -h.X + 0.13f, -h.Y + 0.05f, front - 0.3f), (h.X - 0.13f, h.X - 0.05f, -h.Y + 0.05f, front - 0.3f),
            (-h.X + 0.13f, h.X - 0.13f, -h.Y + 0.05f, -h.Y + 0.13f),
        })
        {
            var edge = Local(f, x0 - 0.5f, x1 + 0.5f, y0 - 0.5f, y1 + 0.5f);
            if (level - Terrain.RangeUnder(edge).Low >= 0.3f) Add(blocks, Local(f, x0, x1, y0, y1), level + 0.01f, level + 1.06f, BlockKind.Railing);
        }

        // Trees and lamps down both sides of the open plaza in front of the building.
        float from = buildingFront + 3f, to = front - 3f;
        for (float y = from; y <= to; y += 7f)
        foreach (float side in new[] { -1f, 1f })
        {
            AddPlanter(blocks, f.ToWorld(new Vector2(side * (h.X - 3f), y)), 1.1f, f.Yaw, ref rng, 1.2f, level + 0.01f);
            if (y + 3.5f <= to) AddLamp(blocks, f.ToWorld(new Vector2(side * (h.X - 3f), y + 3.5f)), f.Yaw, ColdLight, 5f, level + 0.01f);
        }

        // The company's pylon at a front corner: a concrete slab, lit faces front and back.
        float px = (rng.Chance(0.5f) ? 1f : -1f) * (h.X - 6f), py = front - 3f;
        var pylon = Local(f, px - 1.4f, px + 1.4f, py - 0.4f, py + 0.4f);
        float pylonTop = level + rng.Range(7f, 11f);
        Add(blocks, pylon, level - 0.3f, pylonTop, BlockKind.Monument, Concrete);
        byte color = (byte)rng.Range(0, 6);
        foreach (float side in new[] { -1f, 1f })
        {
            float y0 = side > 0f ? py + 0.4f : py - 0.43f;
            Add(blocks, Local(f, px - 1.1f, px + 1.1f, y0, y0 + 0.03f), pylonTop - 4f, pylonTop - 0.5f, BlockKind.Sign, color);
        }

        return level + 0.01f;
    }

    /// <summary>A lobby under a tower's first floor: dark glass set back 1 m, columns at its corners and along its
    /// front, a canopy out over the plaza with a light under it.</summary>
    private static void AddLobby(List<Block> blocks, Obb2 frame, float x0, float x1, float y0, float y1, float floor, float ceiling, byte color)
    {
        Add(blocks, Local(frame, x0 + 1f, x1 - 1f, y0 + 1f, y1 - 1f), floor - 0.01f, ceiling, BlockKind.Machine, 1);
        int bays = Math.Max(1, (int)MathF.Round((x1 - x0 - 1f) / 6f));
        for (int i = 0; i <= bays; i++)
        {
            float x = x0 + 0.35f + (x1 - x0 - 0.7f) * i / bays;
            foreach (float y in new[] { y0 + 0.35f, y1 - 0.35f })
            {
                Add(blocks, Local(frame, x - 0.3f, x + 0.3f, y - 0.3f, y + 0.3f), floor - 0.01f, ceiling, BlockKind.Column);
            }
        }

        float w = MathF.Min(7f, (x1 - x0) * 0.3f), mid = (x0 + x1) * 0.5f;
        Add(blocks, Local(frame, mid - w, mid + w, y1, y1 + 4f), floor + 4.6f, floor + 4.9f, BlockKind.Ledge);
        Add(blocks, Local(frame, mid - w + 0.5f, mid + w - 0.5f, y1 + 3.2f, y1 + 3.5f), floor + 4.5f, floor + 4.6f, BlockKind.Sign, color);
    }

    /// <summary>A lit band with the company's name high on a face of <paramref name="body"/> (+Y side), 3 cm out from it.</summary>
    private static void AddLogo(List<Block> blocks, Obb2 body, float bottom, float top, byte color, float width = 0.6f)
    {
        var h = body.HalfExtents;
        Add(blocks, Local(body, -h.X * width, h.X * width, h.Y + 0.03f, h.Y + 0.15f), bottom, top, BlockKind.Sign, color);
    }

    /// <summary>Masts on a roof: a few thin stacks of different heights.</summary>
    private static void AddMasts(List<Block> blocks, Obb2 roof, float top, ref Rng rng, int count)
    {
        var h = roof.HalfExtents;
        for (int i = 0; i < count; i++)
        {
            float x = rng.Range(-h.X + 1.5f, h.X - 1.5f), y = rng.Range(-h.Y + 1.5f, h.Y - 1.5f);
            Add(blocks, Local(roof, x - 0.25f, x + 0.25f, y - 0.25f, y + 0.25f), top - 0.1f, top + rng.Range(8f, 22f), BlockKind.Stack);
        }
    }

    // ---- the OCP tower

    /// <summary>
    /// A headquarters after the OCP tower: a lobby, then a stem widening upward in three to five tiers (each overhanging
    /// the one below), a plant room on top with masts, the company's name lit across the top tier.
    /// </summary>
    private void AddCorpTower(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Corporate, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        byte shade = CorporateFinish(ref rng), color = (byte)rng.Range(0, 6);

        // The building takes the back of the site; the plaza is in front.
        float back = -h.Y + 2f, frontOf = h.Y - rng.Range(12f, 16f);
        float cy = (back + frontOf) * 0.5f, ad = (frontOf - back) * 0.5f, aw = h.X - 2f;
        float floor = AddCorpPlaza(blocks, m, ref rng, frontOf);

        int tiers = rng.Range(3, 6);
        float w0 = aw * rng.Range(0.5f, 0.62f), d0 = ad * rng.Range(0.6f, 0.72f);
        float lobbyTop = floor + 8f;
        float roof = floor + m.Floors * PlaceSite.LevelHeight;
        AddLobby(blocks, Local(f, -w0, w0, cy - d0, cy + d0), -w0, w0, -d0, d0, floor, lobbyTop, color);

        float bottom = lobbyTop;
        int floorsLeft = (int)((roof - lobbyTop) / PlaceSite.LevelHeight);
        Obb2 tier = default;
        for (int k = 0; k < tiers; k++)
        {
            float t = tiers == 1 ? 1f : (float)k / (tiers - 1);
            float w = w0 + (aw - w0) * t, d = d0 + (ad - d0) * t;
            int floorsHere = k == tiers - 1 ? Math.Max(2, floorsLeft) : Math.Max(2, floorsLeft / (tiers - k) + rng.Range(-1, 2));
            floorsLeft -= floorsHere;
            float top = bottom + floorsHere * PlaceSite.LevelHeight;
            tier = Local(f, -w, w, cy - d, cy + d);
            Add(blocks, tier, bottom, top, BlockKind.Building, shade);
            bottom = top;
        }

        AddLogo(blocks, tier, bottom - 7f, bottom - 3f, color);
        var crown = tier.Shrink(3f);
        Add(blocks, crown, bottom - 0.1f, bottom + 6f, BlockKind.Building, shade);
        AddMasts(blocks, crown, bottom + 6f, ref rng, rng.Range(1, 4));
    }

    // ---- the pyramid

    /// <summary>
    /// A truncated pyramid after FIESP: a lobby under the first floor, then floors whose front and back step in
    /// 0.5 to 1.5 m each, so the faces read as slopes; a lit cornice with the company's name on top, a mast.
    /// </summary>
    private void AddCorpPyramid(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Corporate, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        byte shade = CorporateFinish(ref rng), color = (byte)rng.Range(0, 6);
        float back = -h.Y + 2f, frontOf = h.Y - rng.Range(10f, 14f);
        float cy = (back + frontOf) * 0.5f, bd = (frontOf - back) * 0.5f, bw = h.X - 2f;
        float floor = AddCorpPlaza(blocks, m, ref rng, frontOf);

        int floors = Math.Max(8, m.Floors - 2);
        float step = Math.Clamp((bd - 4f) / floors, 0.5f, 1.5f);
        floors = Math.Min(floors, (int)((bd - 4f) / step));
        float lobbyTop = floor + 8f;
        AddLobby(blocks, Local(f, -bw, bw, cy - bd, cy + bd), -bw, bw, -bd, bd, floor, lobbyTop, color);

        Obb2 tier = default;
        float top = lobbyTop;
        for (int j = 0; j < floors; j++)
        {
            float d = bd - j * step;
            tier = Local(f, -bw, bw, cy - d, cy + d);
            Add(blocks, tier, top, top + PlaceSite.LevelHeight, BlockKind.Building, shade);
            top += PlaceSite.LevelHeight;
        }

        var cornice = tier.Shrink(0.4f);
        Add(blocks, cornice, top - 0.1f, top + 1.2f, BlockKind.Building, shade);
        AddLogo(blocks, cornice, top, top + 1.1f, color, 0.8f);
        AddMasts(blocks, cornice, top + 1.2f, ref rng, 1);
    }

    // ---- the bundle

    /// <summary>
    /// A bundle of square tubes after the Sears Tower: a podium of three floors with a lobby front, then a grid of
    /// tubes (two or three across, two or three deep) ending at different heights, the middle ones tallest; masts on
    /// the two tallest, the company's name lit near the top of the tallest.
    /// </summary>
    private void AddTowerBundle(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Corporate, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        byte shade = CorporateFinish(ref rng), color = (byte)rng.Range(0, 6);
        float back = -h.Y + 2f, frontOf = h.Y - rng.Range(10f, 14f);
        float floor = AddCorpPlaza(blocks, m, ref rng, frontOf);

        int nx = rng.Chance(0.5f) ? 3 : 2, ny = rng.Chance(0.5f) ? 3 : 2;
        float cell = MathF.Min(MathF.Min((h.X * 2f - 4f) / nx, (frontOf - back) / ny), 14f);
        float gx = cell * nx * 0.5f, gy = cell * ny * 0.5f, cy = (back + frontOf) * 0.5f;
        var podium = Local(f, -gx, gx, cy - gy, cy + gy);
        float podiumTop = floor + 12f;
        Add(blocks, Local(f, -gx, gx, cy - gy, cy + gy - 2.5f), floor - 0.01f, podiumTop, BlockKind.Building, shade);
        Add(blocks, Local(f, -gx, gx, cy + gy - 2.5f, cy + gy), floor + 8f, podiumTop, BlockKind.Building, shade);
        AddLobby(blocks, Local(f, -gx, gx, cy + gy - 2.5f, cy + gy + 2.5f), -gx + 0.5f, gx - 0.5f, -3.4f, -0.1f, floor, floor + 8f, color);

        // Heights: the tallest in the middle, the rest stepping down by a random share.
        int tallest = m.Floors - 3;
        var tops = new List<(Obb2 Tube, float Top)>();
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < ny; j++)
        {
            float x = -gx + cell * (i + 0.5f), y = cy - gy + cell * (j + 0.5f);
            bool middle = (nx == 3 ? i == 1 : true) && (ny == 3 ? j == 1 : true);
            int floors = middle && tops.Count(t => t.Top >= podiumTop + tallest * PlaceSite.LevelHeight - 0.1f) == 0
                ? tallest
                : Math.Max(6, (int)(tallest * rng.Range(0.35f, 0.85f)));
            var tube = Local(f, x - cell * 0.5f, x + cell * 0.5f, y - cell * 0.5f, y + cell * 0.5f);
            float top = podiumTop + floors * PlaceSite.LevelHeight;
            Add(blocks, tube, podiumTop - 0.1f, top, BlockKind.Building, shade);
            tops.Add((tube, top));
        }

        var ordered = tops.OrderByDescending(t => t.Top).ToList();
        AddLogo(blocks, ordered[0].Tube, ordered[0].Top - 6f, ordered[0].Top - 2f, color, 0.8f);
        for (int i = 0; i < 2 && i < ordered.Count; i++) AddMasts(blocks, ordered[i].Tube.Shrink(2f), ordered[i].Top, ref rng, 1);
    }

    // ---- the gateway

    /// <summary>
    /// A gateway over a Corp Core street: two towers facing each other across it, clear of its sidewalks, and a block
    /// of offices bridging between them at least 12 m over the street. A few tries along the region's Corp Core streets.
    /// </summary>
    private Megastructure? PlanGateway(Rect2 region, ref Rng rng, ulong id)
    {
        var inner = new Rect2(region.MinX + 40f, region.MinZ + 40f, region.MaxX - 40f, region.MaxZ - 40f);
        var candidates = new List<(Vector2 A, Vector2 B, float Width)>();
        foreach (var e in Roads.EdgesNear(inner, RoadClass.Local))
        foreach (var sg in e.Segments)
        {
            var mid = (sg.A + sg.B) * 0.5f;
            if (Vector2.Distance(sg.A, sg.B) >= 6f && inner.Contains(mid) && Districts.GetDistrict(mid.X, mid.Y) == DistrictType.CorpCore)
            {
                candidates.Add((sg.A, sg.B, e.Width));
            }
        }

        for (int attempt = 0; attempt < 6 && candidates.Count > 0; attempt++)
        {
            var (a, b, width) = candidates[rng.Range(0, candidates.Count)];
            float along = rng.Range(0.35f, 0.65f), ha = rng.Range(9f, 13f), hb = rng.Range(7f, 9.5f);
            int floorsA = rng.Range(16, 36), floorsB = rng.Range(16, 36), spanFloors = rng.Range(3, 7);
            var p = a + (b - a) * along;
            if (Districts.GetDistrict(p.X, p.Y) != DistrictType.CorpCore) continue;

            var dir = Vector2.Normalize(b - a);
            var normal = new Vector2(-dir.Y, dir.X);
            float keep = width * 0.5f + Config.StreetSetback + 1f;
            float yaw = MathF.Atan2(-dir.X, dir.Y);        // local +Y along the street
            var towerA = new Obb2(p + normal * (keep + hb), new Vector2(hb, ha), yaw);
            var towerB = new Obb2(p - normal * (keep + hb), new Vector2(hb, ha), yaw);
            var span = new Obb2(p, new Vector2(keep + 0.1f, ha * 0.8f), yaw);
            var site = new Obb2(p, new Vector2(keep + hb * 2f, ha), yaw);

            var streets = KeepFrom(site.Bounds().Expand(40f));
            if (!ClearOf(towerA, streets) || !ClearOf(towerB, streets)) continue;
            if (!Inside(site.Shrink(-CorpMargin), region)) continue;
            if (Districts.GetDistrict(towerA.Center.X, towerA.Center.Y) != DistrictType.CorpCore
                || Districts.GetDistrict(towerB.Center.X, towerB.Center.Y) != DistrictType.CorpCore) continue;
            var (lowA, highA) = Terrain.RangeUnder(towerA);
            var (lowB, highB) = Terrain.RangeUnder(towerB);
            if (highA - lowA > 3f || highB - lowB > 3f) continue;

            float over = MathF.Max(Terrain.RangeUnder(span).High, MathF.Max(highA, highB));
            float spanBottom = PlaceSite.LevelHeight * MathF.Ceiling((over + 12f) / PlaceSite.LevelHeight);
            float spanTop = spanBottom + spanFloors * PlaceSite.LevelHeight;
            float ceiling = Config.BandTop(Config.MaxBand) - 12f;
            float topA = MathF.Min(highA + floorsA * PlaceSite.LevelHeight, ceiling), topB = MathF.Min(highB + floorsB * PlaceSite.LevelHeight, ceiling);
            if (topA < spanTop + 8f || topB < spanTop + 8f) continue;

            return new Megastructure
            {
                Id = id,
                Kind = MegastructureKind.Gateway,
                Variant = 0,
                Floors = spanFloors,
                Site = site,
                Level = MathF.Min(highA, highB),
                Parts = new[] { towerA, towerB, span },
                SpanBottom = spanBottom,
                SpanTop = spanTop,
                Zones = new[] { towerA.Shrink(-CorpMargin), towerB.Shrink(-CorpMargin), span },
                Tops = new[] { topA, topB },
            };
        }

        return null;
    }

    /// <summary>
    /// The gateway: two towers (lit doors on their street faces, the company's name across their tops, masts) and the
    /// bridge between them, its name lit on both faces down the street, lights under it.
    /// </summary>
    private void AddGateway(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Corporate, 1));
        byte shade = CorporateFinish(ref rng), color = (byte)rng.Range(0, 6);
        var span = m.Parts[2];
        for (int i = 0; i < 2; i++)
        {
            var tower = m.Parts[i];
            var (low, high) = Terrain.RangeUnder(tower);
            float top = m.Tops[i];
            Add(blocks, tower, low - FoundationDepth, top, BlockKind.Building, shade);

            // A lit door on the face toward the street, 3 cm out from it.
            var th = tower.HalfExtents;
            float side = MathF.Sign(tower.ToLocal(span.Center).X), face = side * th.X;
            float door = Terrain.SurfaceAt(tower.ToWorld(new Vector2(face, 0f)));
            float d0 = face + side * 0.03f, d1 = face + side * 0.12f;
            Add(blocks, Local(tower, MathF.Min(d0, d1), MathF.Max(d0, d1), -2f, 2f), door - 0.2f, door + 3.2f, BlockKind.Sign, color);

            // The company's name across the top, on the faces seen down the street both ways.
            AddLogo(blocks, tower, top - 6f, top - 2f, color);
            AddLogo(blocks, tower with { Yaw = tower.Yaw + MathF.PI }, top - 6f, top - 2f, color);
            AddMasts(blocks, tower.Shrink(2f), top, ref rng, rng.Range(1, 3));
        }

        Add(blocks, span, m.SpanBottom, m.SpanTop, BlockKind.Building, shade);
        var sh = span.HalfExtents;
        foreach (float side in new[] { -1f, 1f })
        {
            float y0 = side > 0f ? sh.Y + 0.03f : -sh.Y - 0.15f;
            Add(blocks, Local(span, -sh.X * 0.55f, sh.X * 0.55f, y0, y0 + 0.12f), m.SpanBottom + 1.5f, m.SpanBottom + 4f, BlockKind.Sign, color);
        }

        for (float y = -sh.Y + 2f; y <= sh.Y - 1.9f; y += 4f)
        {
            Add(blocks, Local(span, -sh.X + 1f, sh.X - 1f, y - 0.1f, y + 0.1f), m.SpanBottom - 0.1f, m.SpanBottom - 0.02f, BlockKind.Sign, ColdLight);
        }
    }
}
