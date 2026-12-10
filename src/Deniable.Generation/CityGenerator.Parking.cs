using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 2, massing (continued): some surviving lots become parking instead of a building.
// Surface lots are paved with painted bays. Garages are open-sided decks joined by ramps that
// switch back from side to side, so the roof deck can be reached on foot from the street.
//
// Garage layout, in the frame of its long axis (X) and short axis (Z), seen from above:
//
//     +Z  | pillars and parapet along the edge                              |
//         | turn |  ramp up from even decks, climbing +X  ->          | turn |
//         | bay  |        middle: two rows of bays and an aisle        | bay  |
//         |      |          <- ramp up from odd decks, climbing -X     |      |
//     -Z  | pillars and parapet along the edge                              |
//
// A car comes off one ramp, drives on to the turning bay at that end, U-turns across the
// garage and goes up the next ramp, which starts at that end on the other side. So the ramp
// lanes sit a full turning circle apart, and each end keeps a clear bay to turn in.
// Each deck has a hole over the ramp arriving from below, railed on its open sides.
public sealed partial class CityGenerator
{
    private const float GarageRampRun = 14f;      // 3.2 m up over 14 m: a 23% ramp, about 13 degrees
    private const float GarageRampWidth = 3.6f;   // one lane, one way
    private const float GarageEdge = 0.6f;        // band along the long sides for pillars and parapets
    private const float GarageTurnBay = 7f;       // clear deck between each end wall and the ramps
    private const float CarTurnRadius = 6f;       // a car's turning circle, center line, about 12 m across

    // Garage-sized lots (see AddLots): room for two turning bays, a ramp and a full turning circle.
    private const float GarageLotWidthMin = 30f, GarageLotWidthMax = 38f;
    private const float GarageLotDepthMin = 26f, GarageLotDepthMax = 32f;
    private const float GarageDeckThickness = 0.3f;
    /// <summary>
    /// Pillars are a little narrower than the edge band they stand in and set 5 cm in from every
    /// outer face, so no face of a pillar ever lies in the plane of a deck edge, a parapet or a
    /// ramp wall (two surfaces in one plane flicker: z-fighting).
    /// </summary>
    private const float GaragePillarSize = 0.5f, GaragePillarInset = 0.05f;
    private const float GaragePillarSpacing = 8f;
    private const float ParapetHeight = 1.05f;
    private const float ParapetThickness = 0.25f;
    private const float RailingThickness = 0.1f;
    private const float RampWallThickness = 0.2f;

    /// <summary>
    /// How steeply the street may climb along a parking lot's front. The deck is level with the
    /// sidewalk at the middle of the front (the driveway); toward the ends the sidewalk rises above
    /// the deck or falls below it, and the retaining wall stands up there. At 5% the level stretch
    /// in the middle (within 10 cm) is at least 4 m wide, a lane.
    /// </summary>
    private const float MaxParkingFrontGrade = 0.05f;

    /// <summary>How far behind its front a parking deck may be dug into the hill...</summary>
    private const float MaxParkingCut = 8f;

    /// <summary>...or stand above the falling ground on a foundation.</summary>
    private const float MaxParkingFill = 5f;

    /// <summary>Points sampled along a lot's front to check it is level.</summary>
    private const int FrontSamples = 6;

    private const float BayWidth = 2.6f;
    private const float BayDepth = 5f;
    private const float BayAisle = 5f;
    private const float BayLineWidth = 0.12f;

    /// <summary>
    /// Whether this lot becomes parking, and what kind. The deck is level with the sidewalk at the
    /// middle of the lot's front, so the street may only climb gently along it; behind it the deck
    /// may be dug into rising ground or stand on a foundation over falling ground, within limits. Garages go only on garage-sized slots (see <see cref="AddLots"/>);
    /// a slot that cannot hold one becomes a surface lot. Decided from the lot alone.
    /// </summary>
    private ParkingSite? ChooseParking(LotCandidate lot)
    {
        var footprint = lot.Footprint.Shrink(BuildingInset);
        var (frontA, frontB) = FrontEdge(lot.Footprint, lot.Front);
        float frontLow = float.MaxValue, frontHigh = float.MinValue;
        for (int k = 0; k <= FrontSamples; k++)
        {
            float h = Roads.StreetHeight(Vector2.Lerp(frontA, frontB, k / (float)FrontSamples));
            frontLow = MathF.Min(frontLow, h);
            frontHigh = MathF.Max(frontHigh, h);
        }

        if (frontHigh - frontLow > MaxParkingFrontGrade * Vector2.Distance(frontA, frontB)) return null;

        // The deck sits DeckLift above this: level with the sidewalk at the middle of the front.
        float baseHigh = Roads.StreetHeight((frontA + frontB) * 0.5f) - SidewalkDrop;
        var (low, high) = Terrain.RangeUnder(lot.Footprint);
        if (high - baseHigh > MaxParkingCut || baseHigh - low > MaxParkingFill) return null;

        float baseLow = MathF.Min(low, baseHigh) - FoundationDepth;

        var profile = Districts.GetProfile(footprint.Center.X, footprint.Center.Y);
        var rng = new Rng(Hash(lot.Id, Salt.Parking));
        float roll = rng.NextFloat();
        int levels = rng.Range(profile.GarageLevelsMin, profile.GarageLevelsMax + 1);
        if (lot.GarageSlot && GarageFrame(footprint) is { } frame)
        {
            float room = Config.BandTop(Config.MaxBand) - baseHigh - ParapetHeight - 1f;
            levels = Math.Min(levels, (int)(room / ParkingSite.LevelHeight));
            if (levels >= 1) return new ParkingSite(frame, lot.Id, ParkingKind.Garage, baseHigh, levels, baseLow, lot.Footprint, lot.Front);
        }

        // A garage slot with no room for a garage is paved instead, if a row of bays fits.
        bool baysFit = MathF.Min(footprint.HalfExtents.X, footprint.HalfExtents.Y) * 2f >= BayDepth + BayAisle + 1f;
        return (lot.GarageSlot || roll < profile.ParkingLotChance) && baysFit
            ? new ParkingSite(footprint, lot.Id, ParkingKind.SurfaceLot, baseHigh, 0, baseLow, lot.Footprint, lot.Front)
            : null;
    }

    /// <summary>The side of a lot facing its street: the edge whose outward direction is closest to <paramref name="front"/>.</summary>
    private static (Vector2 A, Vector2 B) FrontEdge(Obb2 lot, Vector2 front)
    {
        var c = lot.Corners();
        int best = 0;
        float bestDot = float.MinValue;
        for (int k = 0; k < 4; k++)
        {
            float d = Vector2.Dot(Vector2.Normalize((c[k] + c[(k + 1) % 4]) * 0.5f - lot.Center), front);
            if (d > bestDot)
            {
                bestDot = d;
                best = k;
            }
        }

        return (c[best], c[(best + 1) % 4]);
    }

    /// <summary>The footprint turned so X runs along its long side, if a garage's ramps fit in it.</summary>
    private static Obb2? GarageFrame(Obb2 footprint)
    {
        var half = footprint.HalfExtents;
        var frame = half.X >= half.Y ? footprint : new Obb2(footprint.Center, new Vector2(half.Y, half.X), footprint.Yaw + MathF.PI * 0.5f);
        // Each ramp has a turning bay beyond both of its ends; the two ramp lanes are a turning circle apart.
        bool longEnough = frame.HalfExtents.X * 2f >= 2f * GarageTurnBay + GarageRampRun;
        bool wideEnough = frame.HalfExtents.Y - GarageEdge - GarageRampWidth * 0.5f >= CarTurnRadius;
        return longEnough && wideEnough ? frame : null;
    }

    private void AddParking(List<Block> blocks, IEnumerable<ParkingSite> sites)
    {
        foreach (var site in sites)
        {
            if (site.Kind == ParkingKind.SurfaceLot) AddSurfaceLot(blocks, site);
            else AddGarage(blocks, site);

            // The lot is cut out of the ground (see BuildGround); a retaining wall rings it in the
            // margin between the lot's edge and the deck. It only rises into a parapet where the
            // ground outside stands well above or below the deck, so the level middle of the front
            // (the driveway) stays open.
            float deck = site.DeckTop(0);
            AddRetainingWall(blocks, site.Lot, BuildingInset, deck, deck, open: null);
        }
    }

    private static void AddSurfaceLot(List<Block> blocks, ParkingSite site)
    {
        var f = site.Footprint;
        float top = site.Base + ParkingSite.DeckLift;
        blocks.Add(Block.FromFootprint(f, MathF.Min(site.Foundation, site.Base - 0.05f), top, BlockKind.ParkingLot));

        var half = f.HalfExtents;
        AddBays(blocks, f, -half.X + 0.5f, half.X - 0.5f, -half.Y + 0.5f, half.Y - 0.5f, top);
    }

    private static void AddGarage(List<Block> blocks, ParkingSite site)
    {
        var f = site.Footprint;
        float L = f.HalfExtents.X, W = f.HalfExtents.Y;

        // Ground deck, flush with the ground around it.
        blocks.Add(Block.FromFootprint(f, MathF.Min(site.Foundation, site.Base - GarageDeckThickness), site.DeckTop(0), BlockKind.GarageDeck));

        // Ramps run along the long sides, and where one does, its outer wall is the garage's edge:
        // no strip of deck beside it, and the parapets of the decks it leaves and reaches stop for it.
        for (int k = 0; k < site.Levels; k++)
        {
            var (x0, x1, z0, z1, climbsPlusX) = RampSpan(k, L, W);
            float low = site.DeckTop(k), high = site.DeckTop(k + 1);
            bool onPlusZ = z1 > 0f;

            // The ramp from deck k to deck k + 1: a low wall on its inner side, the full edge band as its outer wall.
            var climb = climbsPlusX ? RampRise.TowardPositiveX : RampRise.TowardNegativeX;
            // The inner wall stands beside the ramp, not on its edge (their faces would share a plane).
            var inner = onPlusZ ? (z0, z0 + RampWallThickness) : (z1 - RampWallThickness, z1);
            float rampFrom = onPlusZ ? z0 + RampWallThickness : z0, rampTo = onPlusZ ? z1 : z1 - RampWallThickness;
            blocks.Add(Block.FromFootprint(Local(f, x0, x1, rampFrom, rampTo), low, high, BlockKind.GarageRamp) with { Rise = climb });
            var outer = onPlusZ ? (z1, W) : (-W, z0);
            foreach (var (c, d) in new[] { inner, outer })
            {
                AddSlab(blocks, f, x0, x1, c, d, low, low + ParapetHeight, BlockKind.StairWall);
                blocks.Add(Block.FromFootprint(Local(f, x0, x1, c, d), low + ParapetHeight, high + ParapetHeight, BlockKind.StairWall) with { Rise = climb });
            }

            // Deck k + 1, open over this ramp out to the edge.
            float top = high, bottom = high - GarageDeckThickness;
            AddSlab(blocks, f, -L, x0, -W, W, bottom, top, BlockKind.GarageDeck);
            AddSlab(blocks, f, x1, L, -W, W, bottom, top, BlockKind.GarageDeck);
            if (onPlusZ) AddSlab(blocks, f, x0, x1, -W, z0, bottom, top, BlockKind.GarageDeck);
            else AddSlab(blocks, f, x0, x1, z1, W, bottom, top, BlockKind.GarageDeck);

            // Railings along the hole's inner side and across its low end, out to the edge (the top end is open: that is the way off the ramp).
            float rail = top + ParapetHeight;
            if (onPlusZ) AddSlab(blocks, f, x0, x1, z0 - RailingThickness, z0, top, rail, BlockKind.Railing);
            else AddSlab(blocks, f, x0, x1, z1, z1 + RailingThickness, top, rail, BlockKind.Railing);
            float railFrom = onPlusZ ? z0 : -W + ParapetThickness, railTo = onPlusZ ? W - ParapetThickness : z1;
            if (climbsPlusX) AddSlab(blocks, f, x0 - RailingThickness, x0, railFrom, railTo, top, rail, BlockKind.Railing);
            else AddSlab(blocks, f, x1, x1 + RailingThickness, railFrom, railTo, top, rail, BlockKind.Railing);

            // Parapet around the deck's edge, broken where the ramp arriving here (k) and the one leaving (k + 1) run along it.
            var gaps = new List<(float From, float To, bool PlusZ)> { (x0, x1, onPlusZ) };
            if (k + 1 < site.Levels)
            {
                var next = RampSpan(k + 1, L, W);
                gaps.Add((next.X0, next.X1, next.Z1 > 0f));
            }

            AddLongParapet(W - ParapetThickness, W, plusZ: true);
            AddLongParapet(-W, -W + ParapetThickness, plusZ: false);
            AddSlab(blocks, f, -L, -L + ParapetThickness, -W + ParapetThickness, W - ParapetThickness, top, rail, BlockKind.GarageWall);
            AddSlab(blocks, f, L - ParapetThickness, L, -W + ParapetThickness, W - ParapetThickness, top, rail, BlockKind.GarageWall);

            void AddLongParapet(float c, float d, bool plusZ)
            {
                float from = -L;
                foreach (var gap in gaps.Where(g => g.PlusZ == plusZ).OrderBy(g => g.From))
                {
                    AddSlab(blocks, f, from, gap.From, c, d, top, rail, BlockKind.GarageWall);
                    from = gap.To;
                }

                AddSlab(blocks, f, from, L, c, d, top, rail, BlockKind.GarageWall);
            }
        }

        // Bays on every deck, in the middle between the two ramp lanes.
        float middle = W - GarageEdge - GarageRampWidth - 0.3f;
        for (int level = 0; level <= site.Levels; level++)
        {
            AddBays(blocks, f, -L + GarageTurnBay, L - GarageTurnBay, -middle, middle, site.DeckTop(level));
        }

        // Pillars along the long sides and across the ends, holding up every deck to the roof.
        float pillarTop = site.DeckTop(site.Levels) - GarageDeckThickness;
        float p = GaragePillarSize * 0.5f, edge = GaragePillarInset + p; // pillar centers sit this far in from an outer face
        // Where the parapets and deck edges break for the ramps: a pillar face must not land there.
        var breaks = new List<float>();
        for (int k = 0; k < site.Levels; k++)
        {
            var span = RampSpan(k, L, W);
            breaks.Add(span.X0);
            breaks.Add(span.X1);
        }

        int alongX = Math.Max(1, (int)MathF.Ceiling((2f * (L - edge)) / GaragePillarSpacing));
        for (int i = 0; i <= alongX; i++)
        {
            float x = -L + edge + i * 2f * (L - edge) / alongX;
            foreach (float b in breaks)
            {
                if (MathF.Abs(x + p - b) < 0.02f) x -= 0.05f;
                else if (MathF.Abs(x - p - b) < 0.02f) x += 0.05f;
            }

            AddSlab(blocks, f, x - p, x + p, W - edge - p, W - edge + p, site.DeckTop(0), pillarTop, BlockKind.GaragePillar);
            AddSlab(blocks, f, x - p, x + p, -W + edge - p, -W + edge + p, site.DeckTop(0), pillarTop, BlockKind.GaragePillar);
        }

        int alongZ = Math.Max(1, (int)MathF.Ceiling((2f * (W - edge)) / GaragePillarSpacing));
        for (int i = 1; i < alongZ; i++)
        {
            float z = -W + edge + i * 2f * (W - edge) / alongZ;
            AddSlab(blocks, f, L - edge - p, L - edge + p, z - p, z + p, site.DeckTop(0), pillarTop, BlockKind.GaragePillar);
            AddSlab(blocks, f, -L + edge - p, -L + edge + p, z - p, z + p, site.DeckTop(0), pillarTop, BlockKind.GaragePillar);
        }
    }

    /// <summary>
    /// Where the ramp up from deck <paramref name="level"/> runs, in the garage's frame: even decks
    /// climb +X along the +Z side, odd decks climb -X along the -Z side, each starting at the edge
    /// of a turning bay.
    /// </summary>
    internal static (float X0, float X1, float Z0, float Z1, bool ClimbsPlusX) RampSpan(int level, float halfLength, float halfWidth)
    {
        float L = halfLength, W = halfWidth;
        return level % 2 == 0
            ? (-L + GarageTurnBay, -L + GarageTurnBay + GarageRampRun, W - GarageEdge - GarageRampWidth, W - GarageEdge, true)
            : (L - GarageTurnBay - GarageRampRun, L - GarageTurnBay, -W + GarageEdge, -W + GarageEdge + GarageRampWidth, false);
    }

    /// <summary>
    /// Painted bays in the local rectangle [x0, x1] × [z0, z1]: two rows facing an aisle if it is
    /// deep enough, else one row along its far side, else none.
    /// </summary>
    private static void AddBays(List<Block> blocks, Obb2 frame, float x0, float x1, float z0, float z1, float top)
    {
        float depth = z1 - z0;
        var rows = new List<(float From, float To)>();
        if (depth >= 2f * BayDepth + BayAisle)
        {
            rows.Add((z0, z0 + BayDepth));
            rows.Add((z1 - BayDepth, z1));
        }
        else if (depth >= BayDepth + BayAisle)
        {
            rows.Add((z1 - BayDepth, z1));
        }

        int bays = (int)((x1 - x0) / BayWidth);
        if (bays < 1) return;

        float start = (x0 + x1 - bays * BayWidth) * 0.5f;
        foreach (var (from, to) in rows)
        for (int i = 0; i <= bays; i++)
        {
            float x = start + i * BayWidth;
            AddSlab(blocks, frame, x - BayLineWidth * 0.5f, x + BayLineWidth * 0.5f, from, to, top - 0.005f, top + 0.01f,
                BlockKind.ParkingMarking);
        }
    }

    /// <summary>A box over the local rectangle [x0, x1] × [z0, z1] of <paramref name="frame"/>; skipped if it has no area.</summary>
    private static void AddSlab(List<Block> blocks, Obb2 frame, float x0, float x1, float z0, float z1, float bottom, float top, BlockKind kind)
    {
        if (x1 - x0 < 0.01f || z1 - z0 < 0.01f) return;
        blocks.Add(Block.FromFootprint(Local(frame, x0, x1, z0, z1), bottom, top, kind));
    }

    /// <summary>A box in <paramref name="frame"/>'s local coordinates (x along it, z across), turned with it.</summary>
    private static Obb2 Local(Obb2 frame, float x0, float x1, float z0, float z1) =>
        new(frame.ToWorld(new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f)), new Vector2((x1 - x0) * 0.5f, (z1 - z0) * 0.5f), frame.Yaw);
}
