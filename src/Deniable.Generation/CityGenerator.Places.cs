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
    private const byte ConcretePaving = 0, StonePaving = 1, TilePaving = 2, BrickPaving = 3, DirtPaving = 4, CourtPaving = 5;

    /// <summary>Monument styles (see <see cref="BlockKind.Monument"/>).</summary>
    private const byte Concrete = 0, Bronze = 1, Lacquer = 2, DarkRoof = 3;

    /// <summary>Sign colors used for lights (see the renderer's neon palette): cold cyan, warm amber.</summary>
    private const byte ColdLight = 1, WarmLight = 2;

    // ---- planning

    /// <summary>
    /// The place a lot becomes, or null: big places on slots laid out for them (<paramref name="large"/>), small
    /// ones on lots left open. Falls back to a simpler place where the ground or the lot is wrong for the first
    /// choice. Its variant (which version of the kind) comes from a stream of its own.
    /// </summary>
    private PlaceSite? PlanPlace(LotCandidate lot, bool large)
    {
        var c = lot.Footprint.Center;
        var district = Districts.GetDistrict(c.X, c.Y);
        var rng = new Rng(Hash(lot.Id, Salt.Places));
        float roll = rng.NextFloat();
        float variantRoll = new Rng(Hash(lot.Id, Salt.Places, 3)).NextFloat();
        var h = lot.Footprint.Shrink(BuildingInset).HalfExtents;
        var (low, high) = Terrain.RangeUnder(lot.Footprint);
        bool frontage = lot.Rank != BackLotRank;

        PlaceSite? Site(PlaceKind kind)
        {
            bool fits = kind switch
            {
                PlaceKind.Plaza => h.X >= 5f && h.Y >= 5f,
                PlaceKind.MarketHall => h.X >= 8f && h.Y >= 5f && high - low <= 3f,
                PlaceKind.ContainerYard => h.X >= 13f && h.Y >= 9f,
                PlaceKind.Junkyard => h.X >= 4.5f && h.Y >= 4.5f,
                PlaceKind.Shrine => h.X >= 3f && h.Y >= 4.6f,
                PlaceKind.SportsCage => h.X >= 6.5f && h.Y >= 6.5f && high - low <= SportsCageRelief,
                PlaceKind.Gardens => h.X >= 4.5f && h.Y >= 5f,
                PlaceKind.NightMarket => h.X >= 3.8f && h.Y >= 6f,
                PlaceKind.Substation => h.X >= 7f && h.Y >= 7.5f,
                PlaceKind.TruckDepot => h.X >= 12f && h.Y >= 7f,
                PlaceKind.Camp => h.X >= 4f && h.Y >= 4f,
                _ => true,
            };
            if (!fits) return null;
            if (kind == PlaceKind.ConstructionSite) return PlanConstructionSite(lot, district, rng, variantRoll, low, high, frontage);
            return new PlaceSite(lot.Footprint, lot.Id, kind, lot.Front, frontage, low, high, Variant: VariantOf(kind, district, variantRoll, h));
        }

        if (large)
        {
            return district switch
            {
                DistrictType.CorpCore => roll < 0.6f ? Site(PlaceKind.Plaza) : Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.Plaza),
                DistrictType.Residential => roll < 0.4f ? Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.Plaza)
                    : roll < 0.6f ? Site(PlaceKind.Plaza)
                    : roll < 0.8f ? Site(PlaceKind.SportsCage) ?? Site(PlaceKind.Plaza)
                    : Site(PlaceKind.Gardens),
                DistrictType.Market => roll < 0.6f ? Site(PlaceKind.MarketHall) ?? Site(PlaceKind.NightMarket)
                    : roll < 0.88f ? Site(PlaceKind.NightMarket)
                    : Site(PlaceKind.Plaza),
                DistrictType.Industrial => roll < 0.35f ? Site(PlaceKind.ContainerYard) ?? Site(PlaceKind.TruckDepot) ?? Site(PlaceKind.Junkyard)
                    : roll < 0.5f ? Site(PlaceKind.Junkyard)
                    : roll < 0.7f ? Site(PlaceKind.TruckDepot) ?? Site(PlaceKind.Substation) ?? Site(PlaceKind.Junkyard)
                    : roll < 0.85f ? Site(PlaceKind.Substation) ?? Site(PlaceKind.Junkyard)
                    : Site(PlaceKind.ConstructionSite) ?? Site(PlaceKind.TruckDepot) ?? Site(PlaceKind.Junkyard),
                _ => roll < 0.45f ? Site(PlaceKind.Junkyard)
                    : roll < 0.75f ? Site(PlaceKind.Camp)
                    : Site(PlaceKind.MarketHall) ?? Site(PlaceKind.Junkyard),
            };
        }

        return district switch
        {
            DistrictType.CorpCore => Site(PlaceKind.Plaza),
            DistrictType.Residential => roll < 0.3f ? Site(PlaceKind.Shrine)
                : roll < 0.45f ? Site(PlaceKind.Plaza)
                : roll < 0.6f ? Site(PlaceKind.Gardens)
                : roll < 0.72f ? Site(PlaceKind.SportsCage)
                : null,
            DistrictType.Market => roll < 0.4f ? Site(PlaceKind.Shrine) : roll < 0.65f ? Site(PlaceKind.NightMarket) : null,
            DistrictType.Industrial => roll < 0.25f ? Site(PlaceKind.Junkyard) : roll < 0.45f ? Site(PlaceKind.Substation) : roll < 0.6f ? Site(PlaceKind.TruckDepot) : null,
            _ => roll < 0.3f ? Site(PlaceKind.Shrine) : roll < 0.5f ? Site(PlaceKind.Junkyard) : roll < 0.7f ? Site(PlaceKind.Camp) : null,
        };
    }

    /// <summary>Plaza variants.</summary>
    public const byte MonumentPlaza = 0, FountainPlaza = 1, GrovePlaza = 2, ScreenPlaza = 3;

    /// <summary>Market hall variants: the roof.</summary>
    public const byte PitchedRoof = 0, SawtoothRoof = 1, LanternRoof = 2;

    /// <summary>Construction site variants: the stage.</summary>
    public const byte FrameStage = 0, PitStage = 1;

    /// <summary>Shrine variants.</summary>
    public const byte GateShrine = 0, PagodaShrine = 1, StatueShrine = 2, ScrapShrine = 3;

    /// <summary>Courtyard variants: what stands in it.</summary>
    public const byte TreeCourtyard = 0, AltarCourtyard = 1, HoopCourtyard = 2, NoodleCourtyard = 3;

    /// <summary>Which version of its kind a place is, from its own roll (0 for kinds with one version).</summary>
    private static byte VariantOf(PlaceKind kind, DistrictType district, float roll, Vector2 h)
    {
        bool large = h.X >= 11f && h.Y >= 11f;
        return kind switch
        {
            PlaceKind.Plaza when large && district == DistrictType.CorpCore =>
                roll < 0.4f ? MonumentPlaza : roll < 0.6f ? FountainPlaza : roll < 0.75f ? GrovePlaza : ScreenPlaza,
            PlaceKind.Plaza => roll < 0.45f ? MonumentPlaza : roll < 0.75f ? FountainPlaza : GrovePlaza,
            PlaceKind.MarketHall => roll < 0.4f ? PitchedRoof : roll < 0.7f ? SawtoothRoof : LanternRoof,
            PlaceKind.Shrine when district == DistrictType.Slag => roll < 0.6f ? ScrapShrine : roll < 0.8f ? GateShrine : StatueShrine,
            PlaceKind.Shrine => roll < 0.45f ? GateShrine : roll < 0.75f ? PagodaShrine : StatueShrine,
            PlaceKind.Courtyard when district == DistrictType.Market =>
                roll < 0.25f ? TreeCourtyard : roll < 0.45f ? AltarCourtyard : roll < 0.65f ? HoopCourtyard : NoodleCourtyard,
            PlaceKind.Courtyard => roll < 0.35f ? TreeCourtyard : roll < 0.6f ? AltarCourtyard : roll < 0.9f ? HoopCourtyard : NoodleCourtyard,
            _ => 0,
        };
    }

    /// <summary>
    /// A construction site: a concrete frame going up (its base: the ground floor slab, set back from the
    /// hoardings with room for the crane behind it; its floor height and how many floors are up), or, at an
    /// earlier stage, a pit dug for the foundations (its hole and floor). Null on ground too steep for a
    /// level slab with steps up to it from the street.
    /// </summary>
    private PlaceSite? PlanConstructionSite(LotCandidate lot, DistrictType district, Rng rng, float variantRoll, float low, float high, bool frontage)
    {
        var frame = Facing(lot.Footprint.Shrink(BuildingInset), lot.Front);
        var h = frame.HalfExtents;
        if (h.X < 9.5f || h.Y < 8f) return null;

        var frameBase = SkeletonBase(frame);
        var (baseLow, baseHigh) = Terrain.RangeUnder(frameBase);
        if (baseHigh - baseLow > 3f) return null;

        if (variantRoll < 0.3f)
        {
            float depth = 3.5f + variantRoll * 5f; // 3.5 to 5 m
            return new PlaceSite(lot.Footprint, lot.Id, PlaceKind.ConstructionSite, lot.Front, frontage, low, high,
                Floor: baseLow - depth, Variant: PitStage, Hole: frameBase);
        }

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

        return new PlaceSite(lot.Footprint, lot.Id, PlaceKind.ConstructionSite, lot.Front, frontage, low, high, frameBase, floor, levels,
            Variant: FrameStage);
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
        var c = lot.Footprint.Center;
        byte variant = VariantOf(PlaceKind.Courtyard, Districts.GetDistrict(c.X, c.Y), new Rng(Hash(lot.Id, Salt.Places, 3)).NextFloat(), frame.HalfExtents);
        return new PlaceSite(lot.Footprint, lot.Id, PlaceKind.Courtyard, lot.Front, false, low, high,
            Entry: frame.ToWorld(new Vector2(x, frame.HalfExtents.Y)), Variant: variant);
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
            case PlaceKind.Plaza: AddPlaza(blocks, frame, rng, district, p.Variant); break;
            case PlaceKind.MarketHall: AddMarketHall(blocks, frame, rng, p.Variant, district); break;
            case PlaceKind.Junkyard: AddJunkyard(blocks, frame, p.Front, rng); break;
            case PlaceKind.ContainerYard: AddContainerYard(blocks, frame, p.Front, rng); break;
            case PlaceKind.ConstructionSite when p.Variant == PitStage: AddConstructionPit(blocks, p, frame, rng); break;
            case PlaceKind.ConstructionSite: AddConstructionSite(blocks, p, frame, rng); break;
            case PlaceKind.Shrine: AddShrine(blocks, frame, rng, p.Variant); break;
            case PlaceKind.Courtyard: AddCourtyard(blocks, p, frame, rng, district); break;
            case PlaceKind.SportsCage: AddSportsCage(blocks, frame, p.Front, rng); break;
            case PlaceKind.Gardens: AddGardens(blocks, frame, p.Front, rng); break;
            case PlaceKind.NightMarket: AddNightMarket(blocks, frame, rng); break;
            case PlaceKind.Substation: AddSubstation(blocks, frame, p.Front, rng); break;
            case PlaceKind.TruckDepot: AddTruckDepot(blocks, frame, p.Front, rng); break;
            case PlaceKind.Camp: AddCamp(blocks, frame, rng); break;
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

    /// <summary>
    /// A paved square in one of four layouts: a monument with benches facing it, a dry fountain basin (water
    /// comes later), a grove of trees in planters along a path, or (corporate plazas) a giant screen with rows
    /// of benches facing it. Trees in planters at the corners, lamps along the edges, lit pylons at the way into
    /// a corporate plaza.
    /// </summary>
    private void AddPlaza(List<Block> blocks, Obb2 frame, Rng rng, DistrictType district, byte variant)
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
                AddGrove(blocks, frame, rng, seats);
                cornerTrees = false;
                break;
            case ScreenPlaza:
                AddScreen(blocks, frame, rng, seats);
                backCorners = false;
                break;
            default:
            {
                float reach = variant == FountainPlaza
                    ? AddFountain(blocks, frame.ToWorld(middle), frame.Yaw, rng, large)
                    : AddMonument(blocks, frame.ToWorld(middle), frame.Yaw, rng, large);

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
                AddPlanter(blocks, frame.ToWorld(local), 1.2f, frame.Yaw, rng);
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
    private float AddFountain(List<Block> blocks, Vector2 at, float yaw, Rng rng, bool large)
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
    private void AddGrove(List<Block> blocks, Obb2 frame, Rng rng, List<Vector2> seats)
    {
        var h = frame.HalfExtents;
        var rows = new List<float>();
        for (float y = -h.Y + 2.8f; y <= h.Y - 2.8f; y += 5.5f) rows.Add(y);
        for (float x = 2.75f; x <= h.X - 2.8f; x += 5.5f)
        foreach (float sx in new[] { -1f, 1f })
        foreach (float y in rows)
        {
            AddPlanter(blocks, frame.ToWorld(new Vector2(sx * x, y)), 1f, frame.Yaw, rng, 0.9f);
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
    private void AddScreen(List<Block> blocks, Obb2 frame, Rng rng, List<Vector2> seats)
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
    private void AddBench(List<Block> blocks, Vector2 at, float yaw, float? floor = null)
    {
        var seat = new Obb2(at, new Vector2(0.9f, 0.22f), yaw);
        var (low, high) = Terrain.RangeUnder(seat);
        float top = (floor ?? high + PavingLift) + 0.45f;
        Add(blocks, seat, low - 0.15f, top, BlockKind.Monument, Concrete);
        Add(blocks, new Obb2(seat.ToWorld(new Vector2(0f, -0.28f)), new Vector2(0.85f, 0.06f), yaw), low - 0.15f, top + 0.45f, BlockKind.Monument, Concrete);
    }

    /// <summary>A lamp post with a lit head.</summary>
    private void AddLamp(List<Block> blocks, Vector2 at, float yaw, byte color, float height = 4.5f, float? floor = null)
    {
        var pole = new Obb2(at, new Vector2(0.09f), yaw);
        var (low, high) = Terrain.RangeUnder(pole);
        high = floor ?? high;
        Add(blocks, pole, low - 0.2f, high + height, BlockKind.Column);
        Add(blocks, new Obb2(at, new Vector2(0.3f, 0.18f), yaw), high + height, high + height + 0.22f, BlockKind.Sign, color);
    }

    /// <summary>A square planter with a tree in it.</summary>
    private void AddPlanter(List<Block> blocks, Vector2 at, float half, float yaw, Rng rng, float scale = 1f, float? floor = null)
    {
        var box = new Obb2(at, new Vector2(half), yaw);
        float top = (floor ?? PavedTop(box)) + 0.6f;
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

    /// <summary>
    /// An open-sided hall on columns, its roof pitched, sawtoothed (glazing in each step) or flat with a
    /// raised lantern down the middle (glazed clerestories); rows of stalls inside, some rows tables and stools
    /// instead; light bars hung over the aisles, a lit sign hung over the way in. In the Slag the roof is
    /// rusted and tarps hang down the back.
    /// </summary>
    private void AddMarketHall(List<Block> blocks, Obb2 frame, Rng rng, byte variant, DistrictType district)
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
        void Row(float cy, float facing, bool tables)
        {
            for (float x = sx0 + 1.3f; x + 1.3f <= sx1; x += 2.8f)
            {
                if (MathF.Abs(x) < 3.1f) continue; // the aisle across the middle
                var spot = Between(frame, x - 1.3f, x + 1.3f, cy - facing * 0.9f, cy + facing * 0.95f);
                if (columns.Any(c => c.Overlaps(spot, 0f))) continue;
                if (tables) AddTable(blocks, frame, x, cy, rng);
                else AddStall(blocks, frame, x, cy, facing, rng);
            }
        }

        Row(y + 0.9f, 1f, false);
        y += 1.8f;
        while (y + 2.6f + 3.7f <= limit)
        {
            aisles.Add(y + 1.3f);
            y += 2.6f;
            bool tables = rng.Chance(0.25f);
            Row(y + 0.9f, -1f, tables);
            Row(y + 2.8f, 1f, tables);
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
            AddTruck(blocks, frame.ToWorld(new Vector2(truckSide * (Lane + 8f), h.Y - 6.2f)), frame.Yaw + truckSide * MathF.PI * 0.5f, rng);
        }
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
        AddSiteFittings(blocks, frame, p.Front, rng);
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

        AddTowerCrane(blocks, frame, p, rng);
    }

    /// <summary>A building site's hoardings (with the gate), the site office (two containers in a front corner) and lit advertising on the hoardings either side of the gate.</summary>
    private void AddSiteFittings(List<Block> blocks, Obb2 frame, Vector2 front, Rng rng)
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
    private void AddConstructionPit(List<Block> blocks, PlaceSite p, Obb2 frame, Rng rng)
    {
        AddSiteFittings(blocks, frame, p.Front, rng);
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

    /// <summary>Where a stair core's flights run in its frame: lanes 1.4 m wide from 0.8 m in from its -X side, 0.3 m apart...</summary>
    private const float StairLaneInset = 0.8f, StairLane = 1.4f, StairLaneGap = 0.3f;

    /// <summary>...from 1.5 m in from its -Y side, each flight 20 treads long (5 m).</summary>
    private const float StairBayStart = 1.5f, StairRun = 20f * StairTread;

    /// <summary>
    /// Switchback stairs through a stack of floor slabs, used by construction sites and megastructures' stair
    /// towers: two lanes side by side at the frame's -X end, flights alternating between them (A climbs toward
    /// +Y, B back toward -Y) so each starts where the one before arrived; flight k runs from
    /// <paramref name="levels"/>[k] to [k + 1] (any rise: the treads share the run). Every slab above the first
    /// covers the frame, holed over the flight arriving from below and railed round the hole except where people
    /// step off. The first level's floor is left to the caller. The frame needs 1.5 m landings past the lanes'
    /// ends (8.2 m deep at least) and 4.3 m for the lanes across.
    /// </summary>
    private static void AddStairCore(List<Block> blocks, Obb2 frame, IReadOnlyList<float> levels, BlockKind slab)
    {
        var s = frame.HalfExtents;
        float ax0 = -s.X + StairLaneInset, ax1 = ax0 + StairLane, bx0 = ax1 + StairLaneGap, bx1 = bx0 + StairLane;
        float ya = -s.Y + StairBayStart, yb = ya + StairRun;
        for (int k = 0; k + 1 < levels.Count; k++)
        {
            bool laneA = k % 2 == 0;
            AddStairsIn(blocks, frame, laneA ? ax0 : bx0, laneA ? ax1 : bx1, ya, yb, levels[k], levels[k + 1], towardPositiveZ: laneA);
        }

        for (int k = 1; k < levels.Count; k++)
        {
            bool fromA = (k - 1) % 2 == 0;
            float hx0 = fromA ? ax0 : bx0, hx1 = fromA ? ax1 : bx1;
            float top = levels[k], bottom = top - 0.3f;
            Add(blocks, Local(frame, -s.X, hx0, -s.Y, s.Y), bottom, top, slab);
            Add(blocks, Local(frame, hx1, s.X, -s.Y, s.Y), bottom, top, slab);
            Add(blocks, Local(frame, hx0, hx1, -s.Y, ya), bottom, top, slab);
            Add(blocks, Local(frame, hx0, hx1, yb, s.Y), bottom, top, slab);

            float rail = top + 1.05f;
            Add(blocks, Local(frame, hx0 - 0.15f, hx0 - 0.05f, ya, yb), top, rail, BlockKind.Railing);
            Add(blocks, Local(frame, hx1 + 0.05f, hx1 + 0.15f, ya, yb), top, rail, BlockKind.Railing);
            // The flight from A arrives at yb, from B at ya: rail the other end.
            if (fromA) Add(blocks, Local(frame, hx0 - 0.15f, hx1 + 0.15f, ya - 0.15f, ya - 0.05f), top, rail, BlockKind.Railing);
            else Add(blocks, Local(frame, hx0 - 0.15f, hx1 + 0.15f, yb + 0.05f, yb + 0.15f), top, rail, BlockKind.Railing);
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

    /// <summary>
    /// A small shrine on a paved path past stone lanterns and an incense burner: a red gate on the street
    /// and, on a platform at the back, a shrine house, a three-tiered pagoda or a seated statue; trees beside
    /// it. The Slag's are scrap: a shack under a rusted roof, candles on crates, lanterns strung across.
    /// </summary>
    private void AddShrine(List<Block> blocks, Obb2 frame, Rng rng, byte variant)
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

            AddLanternString(blocks, frame, h.Y - 1.2f, h.X - 0.3f, rng);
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
                AddTree(blocks, frame.ToWorld(new Vector2(sx * (h.X - 2f), -h.Y + 2.1f)), frame.Yaw, rng, scale: 0.7f);
            }
        }
    }

    // ---- courtyards

    /// <summary>
    /// A yard behind the street, reached through the passage under the building in front: a tree in a
    /// planter, a small altar, a basketball hoop on a painted court or a noodle stand with stools; benches along
    /// the sides, vending machines, washing or lanterns hung across. The way in from the passage stays clear.
    /// </summary>
    private void AddCourtyard(List<Block> blocks, PlaceSite p, Obb2 frame, Rng rng, DistrictType district)
    {
        var h = frame.HalfExtents;
        float entry = frame.ToLocal(p.Entry).X;
        float cx = Math.Clamp(entry > 0f ? entry - 3.6f : entry + 3.6f, -h.X + 3f, h.X - 3f);
        if (MathF.Abs(cx - entry) < 3f) cx = entry; // too narrow to step aside: the feature stands at the back, in line
        float cy = MathF.Abs(cx - entry) < 3f ? -h.Y + 3f : -h.Y * 0.25f;

        switch (p.Variant)
        {
            case AltarCourtyard:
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
                cy = back;
                break;
            }
            case HoopCourtyard:
            {
                // A hoop against the back over a painted patch of court.
                float courtTop = MathF.Min(-h.Y + 6.4f, h.Y - 1f);
                Pave(blocks, Local(frame, cx - 3f, cx + 3f, -h.Y + 0.4f, courtTop), CourtPaving);
                AddHoop(blocks, frame.ToWorld(new Vector2(cx, -h.Y + 0.5f)), frame.AxisZ);
                cy = -h.Y + 1f;
                break;
            }
            case NoodleCourtyard:
            {
                // A noodle stand at the back, stools in front of it, lanterns strung over.
                cy = -h.Y + 2.2f;
                AddStall(blocks, frame, cx, -h.Y + 1.6f, 1f, rng);
                byte stools = (byte)rng.Range(0, 6);
                foreach (float x in new[] { cx - 0.8f, cx, cx + 0.8f })
                {
                    var stool = Local(frame, x - 0.17f, x + 0.17f, -h.Y + 2.83f, -h.Y + 3.17f);
                    var (low, high) = Terrain.RangeUnder(stool);
                    Add(blocks, stool, low - 0.1f, high + PavingLift + 0.45f, BlockKind.Stall, stools);
                }

                AddLanternString(blocks, frame, -h.Y + 3.8f, h.X - 0.15f, rng);
                break;
            }
            default:
                Pave(blocks, Local(frame, cx - 2.2f, cx + 2.2f, cy - 2.2f, cy + 2.2f), BrickPaving);
                AddPlanter(blocks, frame.ToWorld(new Vector2(cx, cy)), 1.2f, frame.Yaw, rng, 1.15f);
                break;
        }

        // Vending machines against the side away from the way in, faces lit.
        float away = entry > 0f ? -1f : 1f;
        bool machines = h.X >= 3.5f && h.Y >= 5.5f && rng.Chance(0.45f);
        if (machines)
        {
            float yv = h.Y - 4.2f;
            foreach (float dy in new[] { -0.47f, 0.47f })
            {
                var box = Between(frame, away * (h.X - 0.1f), away * (h.X - 0.9f), yv + dy - 0.45f, yv + dy + 0.45f);
                var (low, high) = Terrain.RangeUnder(box);
                Add(blocks, box, low - 0.1f, high + 1.9f, BlockKind.Machine, (byte)rng.Range(0, 6));
                Add(blocks, Between(frame, away * (h.X - 0.92f), away * (h.X - 0.96f), yv + dy - 0.35f, yv + dy + 0.35f), high + 0.7f, high + 1.7f,
                    BlockKind.Sign, (byte)rng.Range(0, 6));
            }
        }

        // Benches along the sides, facing in.
        foreach (float sx in new[] { -1f, 1f })
        {
            if (!rng.Chance(0.7f) || h.X < 3.5f || (machines && sx == away)) continue;
            float y = rng.Range(-h.Y + 3f, MathF.Max(-h.Y + 3.05f, h.Y - 3.5f));
            AddBench(blocks, frame.ToWorld(new Vector2(sx * (h.X - 0.6f), y)), frame.Yaw + (sx > 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f));
        }

        // Washing lines (or lanterns) across the yard, above head height, clear of what stands in it.
        int lines = rng.Range(1, 4);
        for (int i = 0; i < lines; i++)
        {
            float y = rng.Range(-h.Y + 3.5f, MathF.Max(-h.Y + 3.55f, h.Y - 1.2f));
            if (MathF.Abs(y - cy) < 3f) continue;
            float reach = h.X - 0.15f;
            if (rng.Chance(0.35f))
            {
                AddLanternString(blocks, frame, y, reach, rng);
                continue;
            }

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
        if (district == DistrictType.Market && h.X >= 4.5f && h.Y >= 5f && p.Variant != NoodleCourtyard)
        {
            float sx = entry > 0f ? -h.X + 1.6f : h.X - 1.6f;
            AddStall(blocks, frame, sx, h.Y - 1.6f, -1f, rng);
        }
    }
}
