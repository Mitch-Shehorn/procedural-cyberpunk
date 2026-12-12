using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 2, massing (continued): places to find. Some surviving lots become a place instead of a
// building, each district its own:
//   - Corp Core: plazas, construction sites;
//   - Residential: construction sites, plazas, shrines, sports cages, community gardens, courtyards;
//   - Market: market halls, night markets, shrines, courtyards;
//   - Industrial: container yards, junkyards, truck depots, substations, construction sites;
//   - Slag: junkyards, camps, ramshackle market halls, shrines, courtyards.
//
// This file plans places and cuts passages; each family is built in its own file (CityGenerator.Places.Plazas.cs,
// .Markets.cs, .Yards.cs, .Construction.cs, .Shrines.cs, .Courtyards.cs, .Recreation.cs, .Camps.cs).
//
// Big places stand on frontage slots laid out big for them (see AddLots, like garage slots); small ones
// (shrines, small plazas, scrap yards) on lots the open-lot roll left empty. A courtyard is a back lot
// reached through a passage under the frontage building in front of it (see IsCourtyard, CutPassage).
// Every decision comes from the lot alone (PlanPlace, cached with its verdict), like buildings.
public sealed partial class CityGenerator
{
    /// <summary>Chance a back lot that could be a courtyard is one.</summary>
    private const float CourtyardChance = 0.1f;

    /// <summary>A passage through a building to a courtyard: this wide either side of the middle...</summary>
    public const float PassageHalfWidth = 1.6f;

    /// <summary>...and this high over the building's ground floor.</summary>
    public const float PassageHeight = 3.6f;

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
            if (kind == PlaceKind.ConstructionSite) return PlanConstructionSite(lot, district, ref rng, variantRoll, low, high, frontage);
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
    private PlaceSite? PlanConstructionSite(LotCandidate lot, DistrictType district, ref Rng rng, float variantRoll, float low, float high, bool frontage)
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

    // ---- building a place

    /// <summary>Builds a place's blocks: each kind (and variant) in its own builder.</summary>
    private void AddPlace(List<Block> blocks, PlaceSite p)
    {
        var frame = Facing(p.Lot.Shrink(BuildingInset), p.Front);
        var rng = new Rng(Hash(p.Id, Salt.Places, 1));
        var district = Districts.GetDistrict(p.Lot.Center.X, p.Lot.Center.Y);
        switch (p.Kind)
        {
            case PlaceKind.Plaza: AddPlaza(blocks, frame, ref rng, district, p.Variant); break;
            case PlaceKind.MarketHall: AddMarketHall(blocks, frame, ref rng, p.Variant, district); break;
            case PlaceKind.Junkyard: AddJunkyard(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.ContainerYard: AddContainerYard(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.ConstructionSite when p.Variant == PitStage: AddConstructionPit(blocks, p, frame, ref rng); break;
            case PlaceKind.ConstructionSite: AddConstructionSite(blocks, p, frame, ref rng); break;
            case PlaceKind.Shrine: AddShrine(blocks, frame, ref rng, p.Variant); break;
            case PlaceKind.Courtyard: AddCourtyard(blocks, p, frame, ref rng, district); break;
            case PlaceKind.SportsCage: AddSportsCage(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.Gardens: AddGardens(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.NightMarket: AddNightMarket(blocks, frame, ref rng); break;
            case PlaceKind.Substation: AddSubstation(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.TruckDepot: AddTruckDepot(blocks, frame, p.Front, ref rng); break;
            case PlaceKind.Camp: AddCamp(blocks, frame, ref rng); break;
        }
    }
}
