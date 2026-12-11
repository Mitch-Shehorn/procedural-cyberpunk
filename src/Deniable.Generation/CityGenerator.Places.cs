using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 2, massing (continued): places to find. Some surviving lots become a place instead of a
// building, each district its own:
//   - Corp Core: plazas with a monument (an obelisk, a twisted stack of slabs, a giant statue, a corporate
//     monolith), benches, trees in planters, lamps; towers going up on construction sites;
//   - Residential: construction sites, small plazas, shrines, courtyards behind the street;
//   - Market: market halls (rows of stalls under an open-sided roof), shrines, courtyards;
//   - Industrial: container yards under a gantry crane, junkyards, construction sites;
//   - Slag: junkyards, ramshackle market halls, shrines, courtyards.
//
// Big places stand on frontage slots laid out big for them (see AddLots, like garage slots); small ones
// (shrines, small plazas, scrap yards) on lots the open-lot roll left empty. A courtyard is a back lot
// reached through a passage under the frontage building in front of it (see IsCourtyard, CutPassage).
// Every decision comes from the lot alone (PlanPlace, cached with its verdict), like buildings.
public sealed partial class CityGenerator
{
    /// <summary>Paving lies this far above the ground: 1 cm under the natural surface, so between the ground and every street layer.</summary>
    private const float PavingLift = 0.07f;

    private const float PavingThickness = 0.6f;

    /// <summary>Chance a back lot that could be a courtyard is one.</summary>
    private const float CourtyardChance = 0.1f;

    /// <summary>A passage through a building to a courtyard: this wide either side of the middle...</summary>
    public const float PassageHalfWidth = 1.6f;

    /// <summary>...and this high over the building's ground floor.</summary>
    public const float PassageHeight = 3.6f;

    /// <summary>Paving styles.</summary>
    private const byte ConcretePaving = 0, StonePaving = 1, TilePaving = 2, BrickPaving = 3;

    /// <summary>Monument styles (see <see cref="BlockKind.Monument"/>).</summary>
    private const byte Concrete = 0, Bronze = 1, Lacquer = 2, DarkRoof = 3;

    /// <summary>Sign colors used for lights (see the renderer's neon palette): cold cyan, warm amber.</summary>
    private const byte ColdLight = 1, WarmLight = 2;

    // ---- planning

    /// <summary>
    /// The place a lot becomes, or null: big places on slots laid out for them (<paramref name="large"/>), small
    /// ones on lots left open. Falls back to a simpler place where the ground or the lot is wrong for the first choice.
    /// </summary>
    private PlaceSite? PlanPlace(LotCandidate lot, bool large)
    {
        var c = lot.Footprint.Center;
        var district = Districts.GetDistrict(c.X, c.Y);
        var rng = new Rng(Hash(lot.Id, Salt.Places));
        float roll = rng.NextFloat();
        var h = lot.Footprint.Shrink(BuildingInset).HalfExtents;
        var (low, high) = Terrain.RangeUnder(lot.Footprint);
        bool frontage = lot.Rank != BackLotRank;

        PlaceSite? Site(PlaceKind kind) => kind switch
        {
            PlaceKind.Plaza when h.X < 5f || h.Y < 5f => null,
            PlaceKind.MarketHall when h.X < 8f || h.Y < 5f || high - low > 3f => null,
            PlaceKind.ContainerYard when h.X < 13f || h.Y < 9f => null,
            PlaceKind.Junkyard when h.X < 4.5f || h.Y < 4.5f => null,
            PlaceKind.Shrine when h.X < 3f || h.Y < 4.6f => null,
            PlaceKind.ConstructionSite => PlanConstructionSite(lot, district, rng, low, high, frontage),
            _ => new PlaceSite(lot.Footprint, lot.Id, kind, lot.Front, frontage, low, high),
        };

        if (large)
        {
            return district switch
            {
                DistrictType.CorpCore => roll < 0.6f ? Site(PlaceKind.Plaza) : Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.Plaza),
                DistrictType.Residential => roll < 0.55f ? Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.Plaza) : Site(PlaceKind.Plaza),
                DistrictType.Market => roll < 0.85f ? Site(PlaceKind.MarketHall) ?? Site(PlaceKind.Plaza) : Site(PlaceKind.Plaza),
                DistrictType.Industrial => roll < 0.5f ? Site(PlaceKind.ContainerYard) ?? Site(PlaceKind.Junkyard)
                    : roll < 0.78f ? Site(PlaceKind.Junkyard)
                    : Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.Junkyard),
                _ => roll < 0.7f ? Site(PlaceKind.Junkyard) : Site(PlaceKind.MarketHall) ?? Site(PlaceKind.Junkyard),
            };
        }

        return district switch
        {
            DistrictType.CorpCore => Site(PlaceKind.Plaza),
            DistrictType.Residential => roll < 0.35f ? Site(PlaceKind.Shrine) : roll < 0.55f ? Site(PlaceKind.Plaza) : null,
            DistrictType.Market => roll < 0.45f ? Site(PlaceKind.Shrine) : null,
            DistrictType.Industrial => roll < 0.5f ? Site(PlaceKind.Junkyard) : null,
            _ => roll < 0.35f ? Site(PlaceKind.Shrine) : roll < 0.6f ? Site(PlaceKind.Junkyard) : null,
        };
    }

    /// <summary>
    /// A concrete frame going up: its base (the ground floor slab, set back from the hoardings, with room
    /// for the crane behind it), its floor height and how many floors are up. Null on ground too steep
    /// for a level slab with steps up to it from the street.
    /// </summary>
    private PlaceSite? PlanConstructionSite(LotCandidate lot, DistrictType district, Rng rng, float low, float high, bool frontage)
    {
        var frame = Facing(lot.Footprint.Shrink(BuildingInset), lot.Front);
        var h = frame.HalfExtents;
        if (h.X < 9.5f || h.Y < 8f) return null;

        var frameBase = SkeletonBase(frame);
        var (baseLow, baseHigh) = Terrain.RangeUnder(frameBase);
        if (baseHigh - baseLow > 3f) return null;

        float floor = baseHigh + 0.3f;
        var (stepsLow, _) = Terrain.RangeUnder(Local(frame, -1.6f, 1.6f, h.Y - 3.5f, h.Y - 0.4f));
        if (floor - stepsLow > 2f) return null;

        int levels = district switch
        {
            DistrictType.CorpCore => rng.Range(6, 13),
            DistrictType.Residential => rng.Range(4, 9),
            _ => rng.Range(2, 5),
        };

        // Room above the top floor for the crane.
        levels = Math.Min(levels, (int)((Config.BandTop(Config.MaxBand) - 24f - floor) / PlaceSite.LevelHeight));
        if (levels < 2) return null;

        return new PlaceSite(lot.Footprint, lot.Id, PlaceKind.ConstructionSite, lot.Front, frontage, low, high, frameBase, floor, levels);
    }

    /// <summary>The ground floor slab of a construction site: 2 m in from the sides, 3.5 m from the front, 4.5 m from the back (at least 8 m deep: room for the stairs).</summary>
    private static Obb2 SkeletonBase(Obb2 frame)
    {
        var h = frame.HalfExtents;
        return Local(frame, -h.X + 2f, h.X - 2f, -h.Y + 4.5f, h.Y - 3.5f);
    }

    /// <summary>
    /// Whether a back lot is a courtyard: in a district that builds them, by its own roll, with the frontage
    /// lot in front of it standing (a building, not parking, a place or open ground) and wide enough for a
    /// passage, and the passage in line with the courtyard. Decided from the two lots alone; the building in
    /// front asks the same question to know whether to cut its passage (see <see cref="PlanBuilding"/>).
    /// </summary>
    private bool IsCourtyard(LotCandidate lot)
    {
        if (lot.Rank != BackLotRank || lot.Partner is null || !BuildsCourtyards(lot.Footprint.Center)) return false;
        if (!new Rng(Hash(lot.Id, Salt.Places, 2)).Chance(CourtyardChance)) return false;

        var front = PartnerOf(lot);
        if (!BuildsCourtyards(front.Footprint.Center) || front.GarageSlot || front.PlaceSlot || IsLeftOpen(front)) return false;
        if (front.Footprint.HalfExtents.X < 3.75f) return false;
        if (MathF.Abs(lot.Footprint.ToLocal(front.Footprint.Center).X) > lot.Footprint.HalfExtents.X - 2.2f) return false;

        return Survives(lot, ConflictRounds) && Survives(front, ConflictRounds) && ChooseParking(front) is null;
    }

    private bool BuildsCourtyards(Vector2 p) =>
        Districts.GetDistrict(p.X, p.Y) is DistrictType.Residential or DistrictType.Market or DistrictType.Slag;

    /// <summary>A courtyard: its <see cref="PlaceSite.Entry"/> is where the passage from the street comes in.</summary>
    private PlaceSite PlanCourtyard(LotCandidate lot)
    {
        var front = PartnerOf(lot);
        var (low, high) = Terrain.RangeUnder(lot.Footprint);
        var frame = Facing(lot.Footprint.Shrink(BuildingInset), lot.Front);
        float x = frame.ToLocal(front.Footprint.Center).X;
        return new PlaceSite(lot.Footprint, lot.Id, PlaceKind.Courtyard, lot.Front, false, low, high,
            Entry: frame.ToWorld(new Vector2(x, frame.HalfExtents.Y)));
    }

    /// <summary>Like <see cref="Local"/>, whichever way round the bounds are given.</summary>
    private static Obb2 Between(Obb2 frame, float xa, float xb, float za, float zb) =>
        Local(frame, MathF.Min(xa, xb), MathF.Max(xa, xb), MathF.Min(za, zb), MathF.Max(za, zb));

    /// <summary>The box turned so its local +Y side faces <paramref name="front"/> (the same rectangle).</summary>
    private static Obb2 Facing(Obb2 box, Vector2 front) => FrontSign(box, front) > 0f ? box : box with { Yaw = box.Yaw + MathF.PI };

    // ---- passages

    /// <summary>The passage through a building's ground floor: the middle of its footprint, front to back.</summary>
    public static Obb2 PassageThrough(BuildingMass b) =>
        Local(b.Footprint, -PassageHalfWidth, PassageHalfWidth, -b.Footprint.HalfExtents.Y, b.Footprint.HalfExtents.Y);

    /// <summary>
    /// Cuts a passage through the ground floor of the building whose blocks start at <paramref name="first"/>:
    /// its walls are split either side of it and bridge over it, anything else standing in it is taken
    /// out (awnings, signs and galleries hang high enough), and it is paved and lit.
    /// </summary>
    private void CutPassage(List<Block> blocks, int first, BuildingMass b)
    {
        var f = b.Footprint;
        var h = f.HalfExtents;
        float ceiling = b.BaseHigh + PassageHeight;
        var corridor = Local(f, -PassageHalfWidth, PassageHalfWidth, -h.Y - 0.6f, h.Y + 0.6f);

        var kept = new List<Block>();
        bool bridged = false;
        for (int i = first; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block.Bounds.Min.Y >= ceiling - 0.01f || block.Rise != RampRise.None || !block.Footprint.Overlaps(corridor, 0.01f) ||
                block.Kind is BlockKind.Awning or BlockKind.Sign or BlockKind.Ledge)
            {
                kept.Add(block);
                continue;
            }

            if (block.Kind != BlockKind.Building) continue; // a shack, a heap: out of the way

            // The block's extent in the building's frame (its blocks are turned with it).
            var bf = block.Footprint;
            var center = f.ToLocal(bf.Center);
            float ex = MathF.Abs(Vector2.Dot(f.AxisX, bf.AxisX)) * bf.HalfExtents.X + MathF.Abs(Vector2.Dot(f.AxisX, bf.AxisZ)) * bf.HalfExtents.Y;
            float ez = MathF.Abs(Vector2.Dot(f.AxisZ, bf.AxisX)) * bf.HalfExtents.X + MathF.Abs(Vector2.Dot(f.AxisZ, bf.AxisZ)) * bf.HalfExtents.Y;
            float x0 = center.X - ex, x1 = center.X + ex, z0 = center.Y - ez, z1 = center.Y + ez;
            float bottom = block.Bounds.Min.Y, top = block.Bounds.Max.Y;

            if (x0 < -PassageHalfWidth - 0.01f) kept.Add(Piece(x0, -PassageHalfWidth, bottom, top));
            if (x1 > PassageHalfWidth + 0.01f) kept.Add(Piece(PassageHalfWidth, x1, bottom, top));
            if (top > ceiling + 0.01f && x0 < PassageHalfWidth && x1 > -PassageHalfWidth)
            {
                kept.Add(Piece(MathF.Max(x0, -PassageHalfWidth), MathF.Min(x1, PassageHalfWidth), ceiling, top));
                bridged = true;
            }

            Block Piece(float a, float c, float lo, float hi) =>
                Block.FromFootprint(Local(f, a, c, z0, z1), lo, hi, BlockKind.Building) with { Style = block.Style };
        }

        blocks.RemoveRange(first, blocks.Count - first);
        blocks.AddRange(kept);

        // Paved through; lit only under a ceiling (a shanty or a ruin with nothing over the way gets a path, no light).
        Pave(blocks, PassageThrough(b), BrickPaving);
        if (bridged) Add(blocks, Local(f, -0.12f, 0.12f, -h.Y + 0.6f, h.Y - 0.6f), ceiling - 0.14f, ceiling - 0.04f, BlockKind.Sign, ColdLight);
    }

    // ---- geometry

    private void AddPlace(List<Block> blocks, PlaceSite p)
    {
        var frame = Facing(p.Lot.Shrink(BuildingInset), p.Front);
        var rng = new Rng(Hash(p.Id, Salt.Places, 1));
        var district = Districts.GetDistrict(p.Lot.Center.X, p.Lot.Center.Y);
        switch (p.Kind)
        {
            case PlaceKind.Plaza: AddPlaza(blocks, frame, rng, district); break;
            case PlaceKind.MarketHall: AddMarketHall(blocks, frame, rng); break;
            case PlaceKind.Junkyard: AddJunkyard(blocks, frame, p.Front, rng); break;
            case PlaceKind.ContainerYard: AddContainerYard(blocks, frame, p.Front, rng); break;
            case PlaceKind.ConstructionSite: AddConstructionSite(blocks, p, frame, rng); break;
            case PlaceKind.Shrine: AddShrine(blocks, frame, rng); break;
            case PlaceKind.Courtyard: AddCourtyard(blocks, p, frame, rng, district); break;
        }
    }

    /// <summary>Paving draped over the ground (see <see cref="PavingLift"/>).</summary>
    private void Pave(List<Block> blocks, Obb2 area, byte style)
    {
        int first = blocks.Count;
        AddDraped(blocks, area, Terrain.SurfaceAt, PavingLift, BlockKind.Paving, PavingThickness);
        for (int i = first; i < blocks.Count; i++) blocks[i] = blocks[i] with { Style = style };
    }

    /// <summary>The top of the paving at the highest point under a footprint.</summary>
    private float PavedTop(Obb2 footprint) => Terrain.RangeUnder(footprint).High + PavingLift;

    /// <summary>A box standing on the ground, sunk a little into it, <paramref name="height"/> above its highest point.</summary>
    private void Stand(List<Block> blocks, Obb2 footprint, float height, BlockKind kind, byte style = 0)
    {
        var (low, high) = Terrain.RangeUnder(footprint);
        Add(blocks, footprint, low - 0.15f, high + PavingLift + height, kind, style);
    }

    // ---- plazas

    /// <summary>A paved square: a monument, benches facing it, trees in planters at the corners, lamps along the edges.</summary>
    private void AddPlaza(List<Block> blocks, Obb2 frame, Rng rng, DistrictType district)
    {
        var h = frame.HalfExtents;
        bool large = h.X >= 11f && h.Y >= 11f;
        Pave(blocks, frame, ConcretePaving);

        var center = frame.ToWorld(new Vector2(0f, -h.Y * 0.15f));
        float reach = AddMonument(blocks, center, frame.Yaw, rng, large);

        // Benches on a ring around it, facing it.
        var seats = new List<Vector2>();
        int benches = large ? 6 : 3;
        float ring = reach + 2.4f;
        float turn = rng.Range(0f, MathF.PI * 2f);
        for (int k = 0; k < benches; k++)
        {
            float a = turn + k * MathF.PI * 2f / benches;
            var local = new Vector2(0f, -h.Y * 0.15f) + new Vector2(MathF.Cos(a), MathF.Sin(a)) * ring;
            if (MathF.Abs(local.X) > h.X - 1.4f || MathF.Abs(local.Y) > h.Y - 1.4f) continue;
            AddBench(blocks, frame.ToWorld(local), frame.Yaw + a + MathF.PI * 0.5f);
            seats.Add(local);
        }

        // Trees in planters at the corners, clear of the ring, their crowns (up to 2.75 m across the corners) inside the lot.
        if (h.X >= 7f && h.Y >= 7f)
        {
            foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in new[] { -1f, 1f })
            {
                var local = new Vector2(sx * (h.X - 2.8f), sy * (h.Y - 2.8f));
                if (Vector2.Distance(local, new Vector2(0f, -h.Y * 0.15f)) < ring + 3.2f) continue;
                AddPlanter(blocks, frame.ToWorld(local), 1.2f, frame.Yaw, rng);
            }
        }

        // Lamps along the front and back edges.
        float run = MathF.Max(0f, h.X - 5.5f);
        int lamps = Math.Max(1, (int)(run * 2f / 9f) + 1);
        for (int i = 0; i < lamps; i++)
        {
            float x = lamps == 1 ? 0f : -run + run * 2f * i / (lamps - 1);
            foreach (float y in new[] { -h.Y + 0.6f, h.Y - 0.6f })
            {
                if (seats.Any(q => Vector2.Distance(q, new Vector2(x, y)) < 1.4f)) continue;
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
                float top = PavedTop(plinth) + 0.4f;
                Stand(blocks, plinth, 0.4f, BlockKind.Monument, Concrete);
                Add(blocks, new Obb2(at, new Vector2(0.3f), frame.Yaw), top, top + 6f, BlockKind.Sign, color);
            }
        }
    }

    /// <summary>
    /// A monument on a stepped plinth: an obelisk, a twisted stack of slabs, a giant statue raising a
    /// torch, or a corporate monolith with its logo lit on both faces. Returns how far it reaches from its center.
    /// </summary>
    private float AddMonument(List<Block> blocks, Vector2 at, float yaw, Rng rng, bool large)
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

    /// <summary>A concrete bench whose seat faces along its local +Y, with a backrest behind it.</summary>
    private void AddBench(List<Block> blocks, Vector2 at, float yaw)
    {
        var seat = new Obb2(at, new Vector2(0.9f, 0.22f), yaw);
        var (low, high) = Terrain.RangeUnder(seat);
        float top = high + PavingLift + 0.45f;
        Add(blocks, seat, low - 0.15f, top, BlockKind.Monument, Concrete);
        Add(blocks, new Obb2(seat.ToWorld(new Vector2(0f, -0.28f)), new Vector2(0.85f, 0.06f), yaw), low - 0.15f, top + 0.45f, BlockKind.Monument, Concrete);
    }

    /// <summary>A lamp post with a lit head.</summary>
    private void AddLamp(List<Block> blocks, Vector2 at, float yaw, byte color, float height = 4.5f)
    {
        var pole = new Obb2(at, new Vector2(0.09f), yaw);
        var (low, high) = Terrain.RangeUnder(pole);
        Add(blocks, pole, low - 0.2f, high + height, BlockKind.Column);
        Add(blocks, new Obb2(at, new Vector2(0.3f, 0.18f), yaw), high + height, high + height + 0.22f, BlockKind.Sign, color);
    }

    /// <summary>A square planter with a tree in it.</summary>
    private void AddPlanter(List<Block> blocks, Vector2 at, float half, float yaw, Rng rng, float scale = 1f)
    {
        var box = new Obb2(at, new Vector2(half), yaw);
        float top = PavedTop(box) + 0.6f;
        Add(blocks, box, Terrain.RangeUnder(box).Low - 0.15f, top, BlockKind.Median);
        AddTree(blocks, at, yaw, rng, top - 0.05f, scale);
    }

    /// <summary>
    /// A gray-box tree: a trunk and a crown of two squares turned 45° apart (an octagon) with a smaller one on
    /// top, reaching up to 2.75 m (times <paramref name="scale"/>) from the trunk. The crown starts at least
    /// 2.1 m over the ground under it, so people walk under it.
    /// </summary>
    private void AddTree(List<Block> blocks, Vector2 at, float yaw, Rng rng, float? standsOn = null, float scale = 1f)
    {
        var trunk = new Obb2(at, new Vector2(0.18f * scale), yaw);
        float r = rng.Range(1.4f, 2.1f) * scale;
        var crown = new Obb2(at, new Vector2(r * 0.924f), yaw);
        float bottom = standsOn ?? Terrain.RangeUnder(trunk).Low - 0.15f;
        float crownBottom = MathF.Max(Terrain.RangeUnder(crown).High + 2.1f, (standsOn ?? Terrain.RangeUnder(trunk).High) + rng.Range(1.9f, 2.9f) * scale);
        float crownTop = crownBottom + rng.Range(1.8f, 2.6f) * scale;
        byte leaves = (byte)rng.Range(1, 3);
        Add(blocks, trunk, bottom, crownBottom + 0.5f, BlockKind.Tree, 0);
        Add(blocks, crown, crownBottom, crownTop, BlockKind.Tree, leaves);
        Add(blocks, crown with { Yaw = yaw + MathF.PI / 4f }, crownBottom, crownTop, BlockKind.Tree, leaves);
        Add(blocks, new Obb2(at, new Vector2(r * 0.55f), yaw + MathF.PI / 8f), crownTop, crownTop + 0.8f * scale, BlockKind.Tree, leaves);
    }

    // ---- market halls

    /// <summary>An open-sided hall: a pitched roof on columns, rows of stalls inside, light bars, a lit sign over the way in.</summary>
    private void AddMarketHall(List<Block> blocks, Obb2 frame, Rng rng)
    {
        var h = frame.HalfExtents;
        Pave(blocks, frame, TilePaving);

        // The hall, and its roof overhanging it by 0.6 m.
        float x0 = -h.X + 1f, x1 = h.X - 1f, y0 = -h.Y + 1f, y1 = h.Y - 1.5f;
        var hall = Local(frame, x0, x1, y0, y1);
        float eave = Terrain.RangeUnder(hall).High + PavingLift + 5.5f;
        float ry0 = y0 - 0.6f, ry1 = y1 + 0.6f, ridgeY = (ry0 + ry1) * 0.5f;
        float ridge = eave + MathF.Min((ry1 - ry0) * 0.2f, 5f);
        const float RoofThickness = 0.3f;
        blocks.Add(Block.Draped(Local(frame, x0 - 0.6f, x1 + 0.6f, ry0, ridgeY), new Vector4(eave, eave, ridge, ridge), RoofThickness, BlockKind.Roof));
        blocks.Add(Block.Draped(Local(frame, x0 - 0.6f, x1 + 0.6f, ridgeY, ry1), new Vector4(ridge, ridge, eave, eave), RoofThickness, BlockKind.Roof));
        float Underside(float y) => eave + (ridge - eave) * (1f - MathF.Abs(y - ridgeY) / (ridgeY - ry0)) - RoofThickness;

        // Columns along the front and back, down the sides of a deep hall, and under the ridge of a very deep one.
        var columns = new List<Obb2>();
        void Column(float x, float y)
        {
            var box = Local(frame, x - 0.22f, x + 0.22f, y - 0.22f, y + 0.22f);
            columns.Add(box);
            Add(blocks, box, Terrain.RangeUnder(box).Low - 0.2f, Underside(y) + 0.1f, BlockKind.Column);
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

        if (y1 - y0 > 16f)
        {
            for (float x = x0 + 8f; x < x1 - 4f; x += 8f)
            {
                if (MathF.Abs(x) > 2.5f) Column(x, ridgeY);
            }
        }

        // Rows of stalls with aisles between: one row backing onto the back, then pairs back to back,
        // a clear aisle across the middle and room to come in at the front.
        float sx0 = x0 + 0.6f, sx1 = x1 - 0.6f;
        float limit = y1 - 3f;
        float y = y0 + 0.6f;
        var aisles = new List<float>();
        void Row(float cy, float facing)
        {
            for (float x = sx0 + 1.3f; x + 1.3f <= sx1; x += 2.8f)
            {
                if (MathF.Abs(x) < 3.1f) continue; // the aisle across the middle
                var spot = Between(frame, x - 1.3f, x + 1.3f, cy - facing * 0.9f, cy + facing * 0.95f);
                if (columns.Any(c => c.Overlaps(spot, 0f))) continue;
                AddStall(blocks, frame, x, cy, facing, rng);
            }
        }

        Row(y + 0.9f, 1f);
        y += 1.8f;
        while (y + 2.6f + 3.7f <= limit)
        {
            aisles.Add(y + 1.3f);
            y += 2.6f;
            Row(y + 0.9f, -1f);
            Row(y + 2.8f, 1f);
            y += 3.7f;
        }

        aisles.Add((y + limit) * 0.5f);

        // Light bars over the aisles, under the roof.
        byte light = rng.Chance(0.5f) ? WarmLight : ColdLight;
        foreach (float ay in aisles)
        {
            Add(blocks, Local(frame, x0 + 1f, x1 - 1f, ay - 0.08f, ay + 0.08f), eave - 0.92f, eave - 0.8f, BlockKind.Sign, light);
            // Hung from the roof on rods.
            for (float x = x0 + 2f; x < x1 - 1.5f; x += 4f)
            {
                Add(blocks, Local(frame, x - 0.03f, x + 0.03f, ay - 0.03f, ay + 0.03f), eave - 0.8f, Underside(ay) + 0.05f, BlockKind.Railing);
            }
        }

        // The sign over the way in, under the front eave.
        float w = MathF.Min((x1 - x0) * 0.3f, 6f);
        Add(blocks, Local(frame, -w, w, y1 + 0.2f, y1 + 0.35f), eave - 1.7f, eave - 0.45f, BlockKind.Sign, (byte)rng.Range(0, 6));
        foreach (float x in new[] { -w * 0.7f, w * 0.7f })
        {
            Add(blocks, Local(frame, x - 0.03f, x + 0.03f, y1 + 0.245f, y1 + 0.305f), eave - 0.45f, Underside(y1 + 0.275f) + 0.05f, BlockKind.Railing);
        }
    }

    /// <summary>A stall at (<paramref name="cx"/>, <paramref name="cy"/>), its counter facing <paramref name="facing"/> (±1 along the frame's Y): shelves behind, a canopy on two posts, a lantern.</summary>
    private void AddStall(List<Block> blocks, Obb2 frame, float cx, float cy, float facing, Rng rng)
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

    // ---- junkyards

    /// <summary>
    /// A fenced scrapyard: crushed cars stacked along the back and sides, wrecks and heaps in the middle,
    /// an office by the gate, and in a big yard a crane with a magnet and a car crusher. A lane runs in
    /// from the gate.
    /// </summary>
    private void AddJunkyard(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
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
                AddScrapCrane(blocks, frame, craneBase, rng);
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
            AddCrushedStack(blocks, spot, rng, large ? rng.Range(2, 7) : rng.Range(1, 5));
        }

        // ...and the sides.
        foreach (float side in new[] { -1f, 1f })
        {
            for (float y = -h.Y + 3.2f; y + 4f <= h.Y - 2.5f; y += 4.4f)
            {
                var spot = new Obb2(frame.ToWorld(new Vector2(side * (h.X - 1.5f), y + 2f)), new Vector2(2f, 0.95f), frame.Yaw + MathF.PI * 0.5f);
                if (!Fits(spot, 0.1f)) continue;
                taken.Add(spot);
                AddCrushedStack(blocks, spot, rng, large ? rng.Range(2, 6) : rng.Range(1, 4));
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

        // Wrecks and heaps in the middle.
        int tries = large ? 40 : 12;
        for (int i = 0; i < tries; i++)
        {
            var at = frame.ToWorld(new Vector2(rng.Range(-h.X, h.X), rng.Range(-h.Y, h.Y)));
            if (rng.Chance(0.65f))
            {
                var car = new Obb2(at, new Vector2(2.1f, 0.9f), rng.Range(0f, MathF.PI * 2f));
                if (!Fits(car, 0.6f)) continue;
                taken.Add(car);
                AddWreck(blocks, car, rng);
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
    private void AddCrushedStack(List<Block> blocks, Obb2 spot, Rng rng, int count)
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
    private void AddWreck(List<Block> blocks, Obb2 car, Rng rng)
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
    private void AddScrapCrane(List<Block> blocks, Obb2 frame, Obb2 craneBase, Rng rng)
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

    // ---- container yards

    /// <summary>
    /// A fenced yard of container stacks in rows two wide, aisles between them and a lane up the middle,
    /// a gantry crane straddling one row, light masts and a container office by the gate.
    /// </summary>
    private void AddContainerYard(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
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
        if (rows.Count > firstGantryRow && h.X >= 13f)
        {
            int row = rng.Range(firstGantryRow, rows.Count);
            float side = rng.Chance(0.5f) ? 1f : -1f;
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
    }

    // ---- construction sites

    /// <summary>Site stairs are steep: 20 cm risers on 25 cm treads, a flight of 20 between floors 4 m apart.</summary>
    private const float StairTread = 0.25f;

    /// <summary>
    /// A concrete frame going up behind hoardings: a ground floor slab with steps up from the gate, floor
    /// slabs on a grid of columns, switchback stairs to the top (each slab holed and railed over the flight
    /// arriving from below), column stubs on the top floor, a tower crane behind, a site office, and lit
    /// advertising on the hoardings.
    /// </summary>
    private void AddConstructionSite(List<Block> blocks, PlaceSite p, Obb2 frame, Rng rng)
    {
        var h = frame.HalfExtents;
        AddFence(blocks, frame, p.Front, gate: 5f);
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

        // The stair bay at one end: two lanes side by side, flights alternating between them (A climbs
        // toward +Y, B back toward -Y), so each flight starts where the one before it arrived.
        float ax0 = -s.X + 0.8f, ax1 = ax0 + 1.4f, bx0 = ax1 + 0.3f, bx1 = bx0 + 1.4f;
        float ya = -s.Y + 1.5f, yb = ya + 20f * StairTread;
        for (int k = 0; k < p.Levels; k++)
        {
            bool laneA = k % 2 == 0;
            AddStairsIn(blocks, sk, laneA ? ax0 : bx0, laneA ? ax1 : bx1, ya, yb, p.FloorTop(k), p.FloorTop(k + 1), towardPositiveZ: laneA);
        }

        // Floor slabs, each holed over the flight arriving from below and railed around the hole except where people step off.
        for (int k = 1; k <= p.Levels; k++)
        {
            bool fromA = (k - 1) % 2 == 0;
            float hx0 = fromA ? ax0 : bx0, hx1 = fromA ? ax1 : bx1;
            float top = p.FloorTop(k), bottom = top - 0.3f;
            Add(blocks, Local(sk, -s.X, hx0, -s.Y, s.Y), bottom, top, BlockKind.Skeleton);
            Add(blocks, Local(sk, hx1, s.X, -s.Y, s.Y), bottom, top, BlockKind.Skeleton);
            Add(blocks, Local(sk, hx0, hx1, -s.Y, ya), bottom, top, BlockKind.Skeleton);
            Add(blocks, Local(sk, hx0, hx1, yb, s.Y), bottom, top, BlockKind.Skeleton);

            float rail = top + 1.05f;
            Add(blocks, Local(sk, hx0 - 0.15f, hx0 - 0.05f, ya, yb), top, rail, BlockKind.Railing);
            Add(blocks, Local(sk, hx1 + 0.05f, hx1 + 0.15f, ya, yb), top, rail, BlockKind.Railing);
            // The flight from A arrives at yb, from B at ya: rail the other end.
            if (fromA) Add(blocks, Local(sk, hx0 - 0.15f, hx1 + 0.15f, ya - 0.15f, ya - 0.05f), top, rail, BlockKind.Railing);
            else Add(blocks, Local(sk, hx0 - 0.15f, hx1 + 0.15f, yb + 0.05f, yb + 0.15f), top, rail, BlockKind.Railing);
        }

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

        AddTowerCrane(blocks, frame, p, rng);

        // The site office: two containers in a front corner. Lit advertising on the hoardings either side of the gate.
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

    /// <summary>A tower crane behind the frame: a footing, a mast, a jib reaching across the site (never out of it), a counterweight, a hook.</summary>
    private void AddTowerCrane(List<Block> blocks, Obb2 frame, PlaceSite p, Rng rng)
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

    /// <summary>
    /// A staircase from <paramref name="low"/> to <paramref name="high"/> over the rectangle (x0..x1, z0..z1)
    /// of <paramref name="frame"/>, climbing along its local Z: the same as <see cref="AddStairs"/>, turned
    /// with the frame (about 20 cm risers drawn as steps over a smooth slope people walk on).
    /// </summary>
    private static void AddStairsIn(List<Block> blocks, Obb2 frame, float x0, float x1, float z0, float z1, float low, float high, bool towardPositiveZ)
    {
        float sign = towardPositiveZ ? 1f : -1f;
        float length = z1 - z0;
        float foot = towardPositiveZ ? z0 : z1;
        int steps = Math.Max(1, (int)MathF.Round((high - low) / StairRiser));
        float tread = length / steps, riser = (high - low) / steps;

        Obb2 Span(float a, float b)
        {
            float p = foot + sign * a, q = foot + sign * b;
            return Local(frame, x0, x1, MathF.Min(p, q), MathF.Max(p, q));
        }

        var climb = towardPositiveZ ? RampRise.TowardPositiveZ : RampRise.TowardNegativeZ;
        blocks.Add(Block.FromFootprint(Span(-tread * 0.5f, length - tread * 0.5f), low, high, BlockKind.EntranceStairs) with { Rise = climb });
        for (int k = 0; k < steps; k++)
        {
            blocks.Add(Block.FromFootprint(Span(k * tread, (k + 1) * tread), low, low + (k + 1) * riser, BlockKind.Stairs));
        }
    }

    // ---- shrines

    /// <summary>A small shrine: a red gate on the street, a paved path past stone lanterns and an incense burner, a shrine house on a platform, trees beside it.</summary>
    private void AddShrine(List<Block> blocks, Obb2 frame, Rng rng)
    {
        var h = frame.HalfExtents;
        Pave(blocks, Local(frame, -1.2f, 1.2f, -h.Y + 1f, h.Y), StonePaving);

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

        // The shrine house on its platform, offerings lit in front of it.
        var platform = Local(frame, -2f, 2f, -h.Y + 0.5f, -h.Y + 3.6f);
        var (low, high) = Terrain.RangeUnder(platform);
        float hp = high + 0.45f;
        Add(blocks, platform, low - 0.2f, hp, BlockKind.Monument, Concrete);
        Add(blocks, Local(frame, -1.3f, 1.3f, -h.Y + 0.8f, -h.Y + 2.9f), hp, hp + 2.2f, BlockKind.Monument, Lacquer);
        Add(blocks, Local(frame, -1.8f, 1.8f, -h.Y + 0.4f, -h.Y + 3.3f), hp + 2.2f, hp + 2.5f, BlockKind.Monument, DarkRoof);
        Add(blocks, Local(frame, -1.5f, 1.5f, -h.Y + 1.2f, -h.Y + 2.5f), hp + 2.5f, hp + 2.9f, BlockKind.Monument, DarkRoof);
        Add(blocks, Local(frame, -0.7f, 0.7f, -h.Y + 2.95f, -h.Y + 3.2f), hp, hp + 0.3f, BlockKind.Sign, WarmLight);

        // Stone lanterns either side of the path, an incense burner on it.
        float yl = (-h.Y + 3.6f + yg) * 0.5f;
        foreach (float sx in new[] { -1.9f, 1.9f })
        {
            var post = Local(frame, sx - 0.18f, sx + 0.18f, yl - 0.18f, yl + 0.18f);
            float gl = PavedTop(post);
            Add(blocks, post, Terrain.RangeUnder(post).Low - 0.1f, gl + 1.1f, BlockKind.Monument, Concrete);
            Add(blocks, Local(frame, sx - 0.26f, sx + 0.26f, yl - 0.26f, yl + 0.26f), gl + 1.1f, gl + 1.5f, BlockKind.Sign, WarmLight);
            Add(blocks, Local(frame, sx - 0.33f, sx + 0.33f, yl - 0.33f, yl + 0.33f), gl + 1.5f, gl + 1.62f, BlockKind.Monument, DarkRoof);
        }

        var burner = Local(frame, -0.35f, 0.35f, -h.Y + 4.05f, -h.Y + 4.75f);
        Stand(blocks, burner, 0.8f, BlockKind.Monument, Bronze);

        if (h.X >= 5.6f)
        {
            foreach (float sx in new[] { -1f, 1f })
            {
                AddTree(blocks, frame.ToWorld(new Vector2(sx * (h.X - 2f), -h.Y + 2.1f)), frame.Yaw, rng, scale: 0.7f);
            }
        }
    }

    // ---- courtyards

    /// <summary>
    /// A yard behind the street, reached through the passage under the building in front: a tree in a
    /// planter or a small altar at the back, benches along the sides, washing hung across on lines.
    /// The way in from the passage stays clear.
    /// </summary>
    private void AddCourtyard(List<Block> blocks, PlaceSite p, Obb2 frame, Rng rng, DistrictType district)
    {
        var h = frame.HalfExtents;
        float entry = frame.ToLocal(p.Entry).X;
        float cx = Math.Clamp(entry > 0f ? entry - 3.6f : entry + 3.6f, -h.X + 3f, h.X - 3f);
        if (MathF.Abs(cx - entry) < 3f) cx = entry; // too narrow to step aside: the feature stands at the back, in line
        float cy = MathF.Abs(cx - entry) < 3f ? -h.Y + 3f : -h.Y * 0.25f;

        float roll = rng.NextFloat();
        if (roll < 0.5f)
        {
            Pave(blocks, Local(frame, cx - 2.2f, cx + 2.2f, cy - 2.2f, cy + 2.2f), BrickPaving);
            AddPlanter(blocks, frame.ToWorld(new Vector2(cx, cy)), 1.2f, frame.Yaw, rng, 1.15f);
        }
        else
        {
            // A small altar against the back.
            float back = -h.Y + 0.9f;
            var platform = Local(frame, cx - 1.2f, cx + 1.2f, back - 0.5f, back + 0.5f);
            var (low, high) = Terrain.RangeUnder(platform);
            float hp = high + 0.4f;
            Add(blocks, platform, low - 0.2f, hp, BlockKind.Monument, Concrete);
            Add(blocks, Local(frame, cx - 0.7f, cx + 0.7f, back - 0.35f, back + 0.15f), hp, hp + 1f, BlockKind.Monument, Lacquer);
            Add(blocks, Local(frame, cx - 0.5f, cx + 0.5f, back + 0.2f, back + 0.4f), hp, hp + 0.25f, BlockKind.Sign, WarmLight);
            Add(blocks, Local(frame, cx - 0.85f, cx + 0.85f, back - 0.45f, back + 0.3f), hp + 1f, hp + 1.18f, BlockKind.Monument, DarkRoof);
        }

        // Benches along the sides, facing in.
        foreach (float sx in new[] { -1f, 1f })
        {
            if (!rng.Chance(0.7f) || h.X < 3.5f) continue;
            float y = rng.Range(-h.Y + 3f, MathF.Max(-h.Y + 3.05f, h.Y - 3.5f));
            AddBench(blocks, frame.ToWorld(new Vector2(sx * (h.X - 0.6f), y)), frame.Yaw + (sx > 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f));
        }

        // Washing lines across the yard, above head height.
        int lines = rng.Range(1, 4);
        for (int i = 0; i < lines; i++)
        {
            float y = rng.Range(-h.Y + 3.5f, MathF.Max(-h.Y + 3.55f, h.Y - 1.2f));
            if (MathF.Abs(y - cy) < 3f) continue; // clear of the tree or the altar
            float reach = h.X - 0.15f;
            var strip = Local(frame, -reach, reach, y - 0.3f, y + 0.3f);
            var (low, high) = Terrain.RangeUnder(strip);
            float line = high + 2.62f;
            foreach (float sx in new[] { -reach, reach })
            {
                Add(blocks, Local(frame, sx - 0.06f, sx + 0.06f, y - 0.06f, y + 0.06f), low - 0.1f, line + 0.2f, BlockKind.Column);
            }

            Add(blocks, Local(frame, -reach, reach, y - 0.015f, y + 0.015f), line, line + 0.04f, BlockKind.Railing);
            for (float x = -reach + 0.5f; x < reach - 0.6f; x += rng.Range(0.9f, 1.6f))
            {
                // Each piece stops short of the far post (never flush with it).
                float w = MathF.Min(rng.Range(0.25f, 0.45f), (reach - 0.12f - x) * 0.5f);
                Add(blocks, Local(frame, x, x + w * 2f, y - 0.02f, y + 0.02f), line - rng.Range(0.35f, 0.6f), line + 0.03f, BlockKind.Awning, (byte)rng.Range(0, 6));
                x += w * 2f;
            }
        }

        // A market courtyard keeps a stall in a corner.
        if (district == DistrictType.Market && h.X >= 4.5f && h.Y >= 5f)
        {
            float sx = entry > 0f ? -h.X + 1.6f : h.X - 1.6f;
            AddStall(blocks, frame, sx, h.Y - 1.6f, -1f, rng);
        }
    }
}
