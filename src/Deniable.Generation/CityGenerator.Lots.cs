using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 2, massing: lot candidates along every street, the conflict rule that decides which
// survive, and one building per surviving lot.
//
// The lot field is shared by every column and every stage that asks about lots, so nothing is
// worked out twice:
//   - lots per street (LotsAlong): every candidate along both sides of one street;
//   - lots per block (LotBlockAt): every candidate touching one chunk-sized block, plus which
//     of the block's site cells no candidate touches (open ground for entrances);
//   - survival per lot (Survives): the conflict rule's verdict for one candidate, and what the
//     lot became (UseOf): a building, parking or open ground.
// Each is a pure function of its key, so caching (and evicting) them never changes the city.
public sealed partial class CityGenerator
{
    /// <summary>Lots keep this far back from the ends of a street so corners stay open.</summary>
    private const float IntersectionClearance = 6f;

    /// <summary>
    /// Farthest any part of a lot (front or back row) reaches from its street's centerline.
    /// The largest lots (warehouse districts on a wide street) reach about 70 m.
    /// </summary>
    private const float LotReach = 90f;

    /// <summary>
    /// Rounds of the lot-conflict rule. Must be odd: odd rounds never keep two overlapping
    /// lots. More rounds leave fewer needless gaps. Each round only looks at direct rivals,
    /// whose verdicts are cached per lot, so any number of rounds stays consistent across
    /// chunk borders (it only costs time).
    /// </summary>
    private const int ConflictRounds = 3;

    /// <summary>Lots on arterials beat lots on side streets, which beat back lots behind the frontage.</summary>
    private const int ArterialFrontRank = 2, StreetFrontRank = 1, BackLotRank = 0;

    private const int MaxCachedLotStreets = 16_384;
    private const int MaxCachedLotBlocks = 2_048;
    private const int MaxCachedLotVerdicts = 65_536;

    /// <summary>How much of a lot a building leaves as a margin, so neighbors never touch.</summary>
    private const float BuildingInset = 0.25f;

    private static readonly float[] LotDepthScales = { 1f, 0.7f, 0.5f };

    private readonly BoundedCache<ulong, List<LotCandidate>> _lotsByStreet = new(MaxCachedLotStreets);
    private readonly BoundedCache<(int, int), LotBlock> _lotsByBlock = new(MaxCachedLotBlocks);
    private readonly BoundedCache<ulong, LotVerdict> _lotVerdicts = new(MaxCachedLotVerdicts);
    private readonly BoundedCache<(int, int), RoadsNearBlock> _roadsByBlock = new(MaxCachedLotBlocks);

    /// <summary>How far a building's walls and a parking lot's deck reach below the lowest ground under them, so no gap ever shows.</summary>
    private const float FoundationDepth = 0.5f;

    /// <param name="Front">Unit vector from the lot toward its street.</param>
    /// <param name="GarageSlot">Laid out at garage size, for a parking garage (see <see cref="ChooseParking"/>).</param>
    private readonly record struct LotCandidate(Obb2 Footprint, ulong Id, int Rank, Vector2 Front, bool GarageSlot = false)
    {
        /// <summary>Whether this lot wins a tie for the same ground against <paramref name="other"/>.</summary>
        public bool Outranks(LotCandidate other) => Rank > other.Rank || (Rank == other.Rank && Id > other.Id);
    }

    /// <summary>Every lot candidate touching one chunk-sized block, and which of its site cells are free of them.</summary>
    private sealed class LotBlock
    {
        public required List<LotCandidate> Lots { get; init; }

        public required SpatialIndex Index { get; init; }

        /// <summary>Per site cell of the block (row-major): 1 if no lot candidate touches it, -1 if one does, 0 not yet known.</summary>
        public sbyte[]? Free { get; set; }
    }

    /// <summary>The conflict rule's working for one lot: its higher-ranked overlapping rivals, its verdict per round, and what it became.</summary>
    private sealed class LotVerdict
    {
        public List<LotCandidate>? Rivals { get; set; }

        public bool?[] Survives { get; } = new bool?[ConflictRounds + 1];

        public LotUse? Use { get; set; }

        public ParkingSite? Parking { get; set; }
    }

    /// <summary>What a lot candidate became.</summary>
    private enum LotUse
    {
        /// <summary>A higher-ranked rival took its ground.</summary>
        Lost,
        /// <summary>Survived, but left open: a plaza, a gap in the wall.</summary>
        Open,
        Building,
        Parking,
    }

    /// <summary>
    /// What a lot becomes: a building, parking, open ground, or nothing (it lost its ground to a
    /// rival). Decided from the lot alone, so every column that asks agrees (the ground of every
    /// column a lot reaches into is cut around its parking and left out under its building).
    /// Cached with the lot's verdict.
    /// </summary>
    private (LotUse Use, ParkingSite? Parking) UseOf(LotCandidate lot)
    {
        var verdict = VerdictFor(lot);
        if (verdict.Use is { } known) return (known, verdict.Parking);

        if (!Survives(lot, ConflictRounds)) verdict.Use = LotUse.Lost;
        else if (ChooseParking(lot) is { } site)
        {
            verdict.Use = LotUse.Parking;
            verdict.Parking = site;
        }
        else verdict.Use = new Rng(Hash(lot.Id, Salt.Buildings)).Chance(OpenLotChance) ? LotUse.Open : LotUse.Building;

        return (verdict.Use.Value, verdict.Parking);
    }

    /// <summary>Share of surviving lots (not parking) left open.</summary>
    private const float OpenLotChance = 0.06f;

    /// <summary>
    /// One building (or parking, see <see cref="ChooseParking"/>) on every lot owned by this column that survives the conflict rule:
    /// lots on both sides of every street, in a frontage row and a back row, compete for
    /// the ground where they overlap (see <see cref="Survives"/>).
    /// </summary>
    private List<BuildingMass> PlaceBuildings(int cx, int cz, List<ParkingSite> parking)
    {
        var chunk = Config.ChunkRect(cx, cz);
        var buildings = new List<BuildingMass>();
        var owned = LotBlockAt(cx, cz).Lots
            .Where(l => chunk.Contains(l.Footprint.Center))
            .OrderBy(l => l.Id);

        foreach (var lot in owned)
        {
            var (use, site) = UseOf(lot);
            if (use == LotUse.Parking) parking.Add(site!.Value);
            if (use != LotUse.Building) continue;

            var footprint = lot.Footprint.Shrink(BuildingInset);
            var (baseLow, baseHigh) = Terrain.RangeUnder(footprint);
            var rng = new Rng(Hash(lot.Id, Salt.Buildings));
            rng.Chance(OpenLotChance); // the roll that left some lots open (see UseOf)

            var profile = Districts.GetProfile(lot.Footprint.Center.X, lot.Footprint.Center.Y);
            float height = rng.Chance(profile.TowerChance)
                ? rng.Range(profile.MaxHeight, profile.TowerMaxHeight)
                : rng.Range(profile.MinHeight, profile.MaxHeight);

            // Stand on the highest ground under the footprint; the foundation drops below the lowest,
            // so buildings on a slope show their foundations on the downhill side, and the ground
            // (left out under the building) never shows a gap beneath its walls.
            float headroom = MathF.Floor((Config.BandTop(Config.MaxBand) - baseHigh) / Config.FloorHeight) * Config.FloorHeight;
            height = MathF.Max(MathF.Min(Snap(height, Config.FloorHeight), headroom), Config.FloorHeight);

            buildings.Add(new BuildingMass(footprint, height, lot.Id, baseLow - FoundationDepth, baseHigh));
        }

        return buildings;
    }

    /// <summary>
    /// The conflict rule. Round 0 keeps every lot; a lot survives round r if none of its
    /// higher-ranked overlapping rivals survived round r - 1. That converges toward "best lot
    /// wins" while each verdict depends only on lots a few hops away, never on which column
    /// asks.
    /// </summary>
    private bool Survives(LotCandidate lot, int round)
    {
        if (round == 0) return true;

        var verdict = VerdictFor(lot);
        if (verdict.Survives[round] is { } known) return known;

        bool result = true;
        foreach (var rival in RivalsOf(lot, verdict))
        {
            if (Survives(rival, round - 1))
            {
                result = false;
                break;
            }
        }

        verdict.Survives[round] = result;
        return result;
    }

    private LotVerdict VerdictFor(LotCandidate lot) =>
        _lotVerdicts.TryGetValue(lot.Id, out var verdict) ? verdict : _lotVerdicts.Set(lot.Id, new LotVerdict());

    /// <summary>Higher-ranked candidates overlapping <paramref name="lot"/>, from every block its bounds touch.</summary>
    private List<LotCandidate> RivalsOf(LotCandidate lot, LotVerdict verdict)
    {
        if (verdict.Rivals is { } known) return known;

        var bounds = lot.Footprint.Bounds();
        var rivals = new List<LotCandidate>();
        var (b0x, b0z) = BlockOf(bounds.MinX, bounds.MinZ);
        var (b1x, b1z) = BlockOf(bounds.MaxX, bounds.MaxZ);
        for (int bz = b0z; bz <= b1z; bz++)
        for (int bx = b0x; bx <= b1x; bx++)
        {
            var block = LotBlockAt(bx, bz);
            foreach (int k in block.Index.Near(bounds))
            {
                var other = block.Lots[k];
                if (!other.Outranks(lot) || !other.Footprint.Overlaps(lot.Footprint)) continue;
                if (!rivals.Contains(other)) rivals.Add(other); // a lot spanning two blocks is found twice
            }
        }

        return verdict.Rivals = rivals;
    }

    private (int X, int Z) BlockOf(float x, float z) =>
        ((int)MathF.Floor(x / Config.ChunkSize), (int)MathF.Floor(z / Config.ChunkSize));

    /// <summary>Every lot candidate whose bounds touch the chunk-sized block (bx, bz). Cached.</summary>
    private LotBlock LotBlockAt(int bx, int bz)
    {
        // Most lookups land in the same block as the one before; skip the cache for those.
        if (_lastLotBlock is not null && _lastLotBlockKey == (bx, bz)) return _lastLotBlock;

        var block = LookUpLotBlock(bx, bz);
        _lastLotBlock = block;
        _lastLotBlockKey = (bx, bz);
        return block;
    }

    private LotBlock? _lastLotBlock;
    private (int, int) _lastLotBlockKey;

    private LotBlock LookUpLotBlock(int bx, int bz)
    {
        if (_lotsByBlock.TryGetValue((bx, bz), out var cached)) return cached;

        var rect = Config.ChunkRect(bx, bz);
        var reach = rect.Expand(LotReach);
        var lots = new List<LotCandidate>();
        foreach (var roadClass in new[] { RoadClass.Local, RoadClass.Arterial })
        foreach (var edge in Roads.EdgesNear(reach, roadClass))
        foreach (var lot in LotsAlong(edge))
        {
            if (lot.Footprint.Bounds().Overlaps(rect)) lots.Add(lot);
        }

        var block = new LotBlock { Lots = lots, Index = new SpatialIndex(lots.Select(l => l.Footprint.Bounds())) };
        return _lotsByBlock.Set((bx, bz), block);
    }

    /// <summary>
    /// Whether no lot candidate touches site cell (i, j). Candidates, not surviving
    /// buildings, decide this, so the answer is the same in every column that asks.
    /// Worked out per cell on first use and kept with the block.
    /// </summary>
    private bool IsLotFree(int i, int j)
    {
        int perBlock = (int)(Config.ChunkSize / Config.TerrainCellSize);
        int bx = FloorDiv(i, perBlock), bz = FloorDiv(j, perBlock);
        var block = LotBlockAt(bx, bz);
        block.Free ??= new sbyte[perBlock * perBlock];

        int k = (j - bz * perBlock) * perBlock + (i - bx * perBlock);
        if (block.Free[k] == 0)
        {
            var rect = Terrain.CellRect(i, j);
            var box = new Obb2(rect.Center, new Vector2(Config.TerrainCellSize * 0.5f), 0f);
            bool free = true;
            foreach (int n in block.Index.Near(rect))
            {
                if (block.Lots[n].Footprint.Overlaps(box, tolerance: 0f))
                {
                    free = false;
                    break;
                }
            }

            block.Free[k] = free ? (sbyte)1 : (sbyte)-1;
        }

        return block.Free[k] > 0;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>
    /// Every lot candidate along both sides of a street. Cached per street: the result
    /// depends only on the street and the roads around it, never on which column asks.
    /// </summary>
    private List<LotCandidate> LotsAlong(RoadEdge edge)
    {
        if (_lotsByStreet.TryGetValue(edge.Id, out var cached)) return cached;

        var lots = new List<LotCandidate>();
        AddLots(lots, edge, side: 1);
        AddLots(lots, edge, side: -1);
        return _lotsByStreet.Set(edge.Id, lots);
    }

    /// <summary>
    /// Lots along one side of a street, each turned to follow the street where it stands:
    /// a frontage lot on the sidewalk and, when there is room, a back lot behind it.
    /// Each lot gives up depth rather than touch a road.
    /// </summary>
    private void AddLots(List<LotCandidate> candidates, RoadEdge edge, int side)
    {
        var profile = DistrictProfile.For(edge.District);
        var rng = new Rng(Hash(edge.Id, Salt.LotCandidates, side));
        int frontRank = edge.Class == RoadClass.Arterial ? ArterialFrontRank : StreetFrontRank;
        float frontStart = edge.Width * 0.5f + Config.StreetSetback;
        float along = IntersectionClearance;

        for (int index = 0; ; index++)
        {
            float width = rng.Range(profile.LotWidthMin, profile.LotWidthMax);
            float frontDepth = rng.Range(profile.LotDepthMin, profile.LotDepthMax);
            float backDepth = rng.Range(profile.LotDepthMin, profile.LotDepthMax);
            float backGap = rng.Range(0f, 3f);                      // courtyard or back alley
            float gap = rng.Chance(0.15f) ? rng.Range(2f, 4f) : 0f; // narrow alley to the next lot

            // Now and then a frontage slot is laid out big enough for a parking garage, with room
            // for cars to turn at the ends of its ramps. Its own random stream, so the lots around
            // it keep their sizes.
            var garageRng = new Rng(Hash(edge.Id, Salt.Parking, side, index));
            float garageChance = frontRank == ArterialFrontRank ? profile.GarageChance : profile.GarageChance * 0.3f;
            bool garage = garageRng.Chance(garageChance);
            float garageWidth = garageRng.Range(GarageLotWidthMin, GarageLotWidthMax);
            float garageDepth = garageRng.Range(GarageLotDepthMin, GarageLotDepthMax);
            if (garage && along + garageWidth <= edge.Length - IntersectionClearance)
            {
                width = garageWidth;
                frontDepth = garageDepth;
            }
            else
            {
                garage = false;
            }

            if (along + width > edge.Length - IntersectionClearance) break;

            var (point, tangent) = edge.Sample(along + width * 0.5f);
            var normal = GeometryMath.Perpendicular(tangent) * side;
            float yaw = MathF.Atan2(tangent.Y, tangent.X);

            if (FitLot(point, normal, yaw, width, frontStart, frontDepth) is { } front)
            {
                candidates.Add(new LotCandidate(front, Hash(edge.Id, side, index), frontRank, -normal, garage));

                float backStart = frontStart + front.HalfExtents.Y * 2f + backGap;
                if (FitLot(point, normal, yaw, width, backStart, backDepth) is { } back)
                {
                    candidates.Add(new LotCandidate(back, Hash(edge.Id, side, index + 1_000_000), BackLotRank, -normal));
                }
            }

            along += width + gap;
        }
    }

    /// <summary>
    /// The deepest of a few shrinking depths at which a lot starting <paramref name="start"/>
    /// from the street keeps clear of every road, or null if even the shallowest touches one.
    /// </summary>
    private Obb2? FitLot(Vector2 point, Vector2 normal, float yaw, float width, float start, float depth)
    {
        foreach (float scale in LotDepthScales)
        {
            float d = depth * scale;
            if (d < 6f) break;

            var footprint = new Obb2(point + normal * (start + d * 0.5f), new Vector2(width * 0.5f, d * 0.5f), yaw);
            if (ClearOfRoads(footprint)) return footprint;
        }

        return null;
    }

    /// <summary>Whether a lot keeps clear of every street, and of every highway with room for the deck's shoulders.</summary>
    private bool ClearOfRoads(Obb2 footprint)
    {
        var bounds = footprint.Bounds().Expand(5f);
        var (b0x, b0z) = BlockOf(bounds.MinX, bounds.MinZ);
        var (b1x, b1z) = BlockOf(bounds.MaxX, bounds.MaxZ);
        for (int bz = b0z; bz <= b1z; bz++)
        for (int bx = b0x; bx <= b1x; bx++)
        {
            var roads = RoadsInBlock(bx, bz);
            foreach (var s in roads.Streets)
            {
                if (s.Bounds.Overlaps(bounds) && footprint.IntersectsSegment(s.A, s.B, s.Width * 0.5f + 0.5f)) return false;
            }

            foreach (var s in roads.Highways)
            {
                if (s.Bounds.Overlaps(bounds) && footprint.IntersectsSegment(s.A, s.B, s.Width * 0.5f + 4f)) return false;
            }
        }

        return true;
    }

    /// <summary>Road pieces whose paved area touches the chunk-sized block (bx, bz): streets and arterials, and highways.</summary>
    private sealed record RoadsNearBlock(RoadSegment[] Streets, RoadSegment[] Highways);

    private RoadsNearBlock RoadsInBlock(int bx, int bz)
    {
        if (_roadsByBlock.TryGetValue((bx, bz), out var cached)) return cached;

        var rect = Config.ChunkRect(bx, bz);
        var streets = Roads.EdgesNear(rect, RoadClass.Local)
            .Concat(Roads.EdgesNear(rect, RoadClass.Arterial))
            .SelectMany(e => e.Segments)
            .Where(s => s.Bounds.Overlaps(rect))
            .ToArray();
        var highways = Roads.EdgesNear(rect, RoadClass.Highway)
            .SelectMany(e => e.Segments)
            .Where(s => s.Bounds.Overlaps(rect))
            .ToArray();
        return _roadsByBlock.Set((bx, bz), new RoadsNearBlock(streets, highways));
    }
}
