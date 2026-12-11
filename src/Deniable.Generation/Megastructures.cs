using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

public enum MegastructureKind
{
    /// <summary>
    /// A huge housing slab on legs over the streets: straight, curved or bent, stepping with the ground,
    /// galleries on every floor, a stair tower beside it joined to it by bridges.
    /// </summary>
    HiveBlock,

    /// <summary>A corporate headquarters after the OCP tower: a stem widening upward in tiers, on a plaza.</summary>
    CorpTower,

    /// <summary>A truncated pyramid after FIESP: front and back stepping in floor by floor, on a plaza.</summary>
    CorpPyramid,

    /// <summary>A bundle of square tubes after the Sears Tower, ending at different heights, on a podium and plaza.</summary>
    TowerBundle,

    /// <summary>Two towers either side of a street joined high over it by a bridge block of offices.</summary>
    Gateway,

    /// <summary>The Slag: one or two broken towers, rubble and trees growing up around them.</summary>
    RuinedTowers,

    /// <summary>A landmark: a broadcast tower some 300 m tall, its lit pod two thirds up, beacons on its mast.</summary>
    BroadcastTower,

    /// <summary>A landmark: an oval arena, its stands stepping down to the field, gates through them, floodlights.</summary>
    Arena,

    /// <summary>A landmark: a power station, cooling towers on legs, a striped chimney, a turbine hall.</summary>
    PowerStation,

    /// <summary>A landmark: a giant robed guardian on a stepped pedestal, its visor lit.</summary>
    Colossus,

    /// <summary>A landmark: a crashed skyliner broken in three across its ground, shacks built against it.</summary>
    Skyliner,
}

/// <summary>
/// A structure too big for a lot, decided from coordinates alone on a coarse grid of regions (a few at most
/// per region, kept inside it and apart), so every chunk works out the same ones and builds its own slice.
/// </summary>
/// <remarks>
/// A hive block's body runs along <see cref="Spine"/> (segment k from point k to k + 1), <see cref="HalfDepth"/>
/// either side of it, with <see cref="CityGenerator.HiveGallery"/> galleries beyond on both sides. Segment k's first
/// floor is <see cref="FirstFloor"/>[k] (floors 4 m apart, on a world lattice of multiples of 4 m so neighboring
/// segments' floors line up) and its roof <see cref="Roof"/>(k). The stair tower, if any, stands on the
/// <see cref="TowerSide"/> of segment <see cref="TowerSegment"/>, its levels <see cref="TowerLevels"/> (the first is its
/// ground floor). <see cref="Zones"/> are kept clear: no lots, no undercity entrances, no catwalks.
/// </remarks>
public sealed class Megastructure
{
    public required ulong Id { get; init; }

    public required MegastructureKind Kind { get; init; }

    /// <summary>The shape's version: for a hive block, straight, curved or bent (see <see cref="CityGenerator.StraightHive"/>).</summary>
    public required byte Variant { get; init; }

    public Vector2[] Spine { get; init; } = Array.Empty<Vector2>();

    public float HalfDepth { get; init; }

    public required int Floors { get; init; }

    public float[] FirstFloor { get; init; } = Array.Empty<float>();

    /// <summary>The site of every kind but the hive block: its local +Y faces the street in front (the gateway's: along its street).</summary>
    public Obb2 Site { get; init; }

    /// <summary>A corporate plaza's top (paved, level), or the ground the ruins stand on (their lowest point).</summary>
    public float Level { get; init; }

    /// <summary>The main parts: the gateway's two towers and its bridge; the ruins' towers.</summary>
    public IReadOnlyList<Obb2> Parts { get; init; } = Array.Empty<Obb2>();

    /// <summary>The gateway's bridge: its underside and top.</summary>
    public float SpanBottom { get; init; }

    public float SpanTop { get; init; }

    /// <summary>The gateway's towers' roofs (one per tower, in <see cref="Parts"/> order).</summary>
    public float[] Tops { get; init; } = Array.Empty<float>();

    public Obb2? Tower { get; init; }

    public int TowerSegment { get; init; }

    /// <summary>+1: the tower stands on the left of the spine (looking from its first point), -1: the right.</summary>
    public float TowerSide { get; init; }

    public float[] TowerLevels { get; init; } = Array.Empty<float>();

    public required IReadOnlyList<Obb2> Zones { get; init; }

    /// <summary>The legs: in two rows under the body, laid out between the streets (see <see cref="HiveLeg"/>).</summary>
    public IReadOnlyList<HiveLeg> Legs { get; init; } = Array.Empty<HiveLeg>();

    public int Segments => Spine.Length - 1;

    public float Roof(int segment) => FirstFloor[segment] + Floors * PlaceSite.LevelHeight;

    /// <summary>The underside of segment k's body: the first floor's slab.</summary>
    public float Underside(int segment) => FirstFloor[segment] - CityGenerator.HiveSlab;

    /// <summary>Segment k's body, local X along the spine, local +Y (Z) to its left.</summary>
    public Obb2 Body(int segment) => Obb2.AlongSegment(Spine[segment], Spine[segment + 1], HalfDepth, 0f);
}

/// <summary>A hive leg: under segment <paramref name="Segment"/>, at <paramref name="X"/> along it (from its middle),
/// in the row on side <paramref name="Side"/> (+1 left of the spine, -1 right).</summary>
public readonly record struct HiveLeg(int Segment, float X, float Side);

public sealed partial class CityGenerator
{
    /// <summary>Megastructures are planned one region at a time, this big.</summary>
    public const float MegaRegionSize = 256f;

    /// <summary>Galleries run along a hive block's long faces on every floor, this wide...</summary>
    public const float HiveGallery = 1.6f;

    /// <summary>...its first floor's slab is this thick...</summary>
    public const float HiveSlab = 0.4f;

    /// <summary>...and its underside clears the highest street or ground under it by this much (the girders
    /// carrying it over a street hang <see cref="HiveGirderDepth"/> below that).</summary>
    public const float HiveClearance = 9.5f;

    /// <summary>Legs: blade piers across the rows, this far in from the body's faces, about this far apart along them.</summary>
    public const float HiveLegInset = 2.2f, HiveLegSpacing = 6.5f, HiveLegHalfX = 0.9f, HiveLegHalfY = 1.2f;

    /// <summary>A beam runs under each row of legs; where legs stand far apart (a street between) a deeper girder.</summary>
    public const float HiveBeamDepth = 1.2f, HiveGirderDepth = 2.4f, HiveGirderSpan = 12f;

    /// <summary>Longest a hive may reach between legs along a row (over the widest street), and past the last leg at an end.</summary>
    public const float HiveMaxSpan = 34f, HiveMaxOverhang = 10f;

    /// <summary>Hive shapes.</summary>
    public const byte StraightHive = 0, CurvedHive = 1, BentHive = 2;

    /// <summary>Chance a region whose middle is Residential gets a hive block.</summary>
    private const float HiveChance = 0.8f;

    /// <summary>Ground kept clear round a hive block beyond its galleries.</summary>
    private const float HiveMargin = 8f;

    /// <summary>The gap between a hive block's gallery and its stair tower, crossed by bridges.</summary>
    private const float TowerGap = 5f;

    public const float TowerHalfWidth = 4f, TowerHalfDepth = 4.5f;

    private readonly BoundedCache<(int, int), List<Megastructure>> _megaCache = new(2_000);
    private readonly BoundedCache<ulong, List<Block>> _megaBlocks = new(64);

    /// <summary>Megastructures whose region touches <paramref name="area"/> (each kept inside its region).</summary>
    public List<Megastructure> MegastructuresNear(Rect2 area)
    {
        int r0 = (int)MathF.Floor(area.MinX / MegaRegionSize), r1 = (int)MathF.Floor(area.MaxX / MegaRegionSize);
        int s0 = (int)MathF.Floor(area.MinZ / MegaRegionSize), s1 = (int)MathF.Floor(area.MaxZ / MegaRegionSize);
        var found = new List<Megastructure>();
        for (int s = s0; s <= s1; s++)
        for (int r = r0; r <= r1; r++)
        {
            found.AddRange(MegastructuresIn(r, s));
        }

        found.AddRange(LandmarksNear(area));
        return found;
    }

    /// <summary>Whether a footprint reaches into ground a megastructure keeps clear.</summary>
    private bool UnderMegastructure(Obb2 footprint)
    {
        foreach (var m in MegastructuresNear(footprint.Bounds()))
        foreach (var zone in m.Zones)
        {
            if (zone.Overlaps(footprint, 0f)) return true;
        }

        return false;
    }

    /// <summary>A region's megastructures: a hive block where its middle is Residential, then corporate ones over
    /// Corp Core ground and ruins in the Slag, each clear of those planned before it.</summary>
    private List<Megastructure> MegastructuresIn(int r, int s)
    {
        if (_megaCache.TryGetValue((r, s), out var cached)) return cached;
        // Planned clear of the landmarks first (their ground is taken), then of each other.
        var region = new Rect2(r * MegaRegionSize, s * MegaRegionSize, (r + 1) * MegaRegionSize, (s + 1) * MegaRegionSize);
        var taken = LandmarksNear(region);
        int landmarks = taken.Count;
        if (PlanHive(r, s) is { } hive && !Clashes(hive, taken)) taken.Add(hive);
        PlanCorporate(r, s, taken);
        PlanRuins(r, s, taken);
        return _megaCache.Set((r, s), taken.GetRange(landmarks, taken.Count - landmarks));
    }

    /// <summary>The blocks of a megastructure owned by a chunk: those whose footprint's center lies in it.</summary>
    private void AddMegastructures(List<Block> blocks, Rect2 chunk, List<Megastructure> megastructures)
    {
        // (Only those whose ground comes near the chunk: everything a megastructure adds stays within its zones, and
        // building one, a landmark above all, is the costly part.)
        var near = chunk.Expand(16f);
        foreach (var m in megastructures)
        {
            if (!m.Zones.Any(z => z.Bounds().Overlaps(near))) continue;
            foreach (var b in BuiltBlocks(m))
            {
                if (chunk.Contains(b.Footprint.Center)) blocks.Add(b);
            }
        }
    }

    /// <summary>Every block of a megastructure, long ones in pieces, built once and cached by id.</summary>
    private List<Block> BuiltBlocks(Megastructure m)
    {
        if (_megaBlocks.TryGetValue(m.Id, out var all)) return all;

        var built = new List<Block>();
        switch (m.Kind)
        {
            case MegastructureKind.HiveBlock: AddHiveBlock(built, m); break;
            case MegastructureKind.CorpTower: AddCorpTower(built, m); break;
            case MegastructureKind.CorpPyramid: AddCorpPyramid(built, m); break;
            case MegastructureKind.TowerBundle: AddTowerBundle(built, m); break;
            case MegastructureKind.Gateway: AddGateway(built, m); break;
            case MegastructureKind.RuinedTowers: AddRuinedTowers(built, m); break;
            case MegastructureKind.BroadcastTower: AddBroadcastTower(built, m); break;
            case MegastructureKind.Arena: AddArena(built, m); break;
            case MegastructureKind.PowerStation: AddPowerStation(built, m); break;
            case MegastructureKind.Colossus: AddColossus(built, m); break;
            case MegastructureKind.Skyliner: AddSkyliner(built, m); break;
        }

        all = new List<Block>(built.Count);
        foreach (var b in built) AddInPieces(all, b);
        return _megaBlocks.Set(m.Id, all);
    }

    /// <summary>Longest piece a megastructure block is built in: each column owns the pieces centered in it,
    /// so a long body streams in with the ground under it instead of with whichever column holds its middle.</summary>
    private const float MegaPieceLength = 24f;

    private static void AddInPieces(List<Block> blocks, Block b)
    {
        var f = b.Footprint;
        int nx = (int)MathF.Ceiling(f.HalfExtents.X * 2f / MegaPieceLength), nz = (int)MathF.Ceiling(f.HalfExtents.Y * 2f / MegaPieceLength);
        if (b.Rise != RampRise.None || (nx <= 1 && nz <= 1))
        {
            blocks.Add(b);
            return;
        }

        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            float x0 = -f.HalfExtents.X + f.HalfExtents.X * 2f * i / nx, x1 = -f.HalfExtents.X + f.HalfExtents.X * 2f * (i + 1) / nx;
            float z0 = -f.HalfExtents.Y + f.HalfExtents.Y * 2f * j / nz, z1 = -f.HalfExtents.Y + f.HalfExtents.Y * 2f * (j + 1) / nz;
            Add(blocks, Local(f, x0, x1, z0, z1), b.Bounds.Min.Y, b.Bounds.Max.Y, b.Kind, b.Style);
        }
    }

    // ---- planning

    /// <summary>
    /// A hive block for region (r, s), or null: a few tries at a shape inside the region, mostly over
    /// Residential ground, away from highways; floors stepped with the ground under each segment; a stair
    /// tower where one fits clear of the streets.
    /// </summary>
    private Megastructure? PlanHive(int r, int s)
    {
        var rng = new Rng(Hash(WorldSeed, Salt.Megastructures, r, s));
        if (!rng.Chance(HiveChance)) return null;

        var region = new Rect2(r * MegaRegionSize, s * MegaRegionSize, (r + 1) * MegaRegionSize, (s + 1) * MegaRegionSize);
        for (int attempt = 0; attempt < HiveAttempts; attempt++)
        {
            var center = new Vector2(region.MinX + MegaRegionSize * rng.Range(0.3f, 0.7f), region.MinZ + MegaRegionSize * rng.Range(0.3f, 0.7f));
            byte shape = (byte)rng.Range(0, 3);
            float length = rng.Range(110f, 180f);
            float halfDepth = rng.Range(7f, 9f);

            // Along the nearest local street or square to it, so the rows of legs run between the streets and
            // cross them rather than running down one.
            float yaw = StreetHeadingNear(center) + (rng.Chance(0.5f) ? 0f : MathF.PI * 0.5f) + rng.Range(-0.06f, 0.06f);
            float turn = shape switch
            {
                CurvedHive => rng.Range(0.7f, 1.4f) * (rng.Chance(0.5f) ? 1f : -1f),
                BentHive => rng.Range(0.5f, 0.85f) * (rng.Chance(0.5f) ? 1f : -1f),
                _ => 0f,
            };
            int floors = rng.Range(12, 23);
            float towerSide = rng.Chance(0.5f) ? 1f : -1f;

            if (Districts.GetDistrict(center.X, center.Y) != DistrictType.Residential) continue;
            var spine = HiveSpine(center, yaw, length, shape, turn);
            var legs = LayHiveLegs(region, spine, halfDepth);
            if (BestHiveWindow(spine, legs) is not { } window) continue;
            var part = spine[window.Start..(window.End + 1)];
            var partLegs = legs.Where(l => l.Segment >= window.Start && l.Segment < window.End).Select(l => l with { Segment = l.Segment - window.Start }).ToList();
            if (TryHive(region, part, partLegs, halfDepth, floors, shape, towerSide, Hash(WorldSeed, Salt.Megastructures, r, s, attempt)) is { } hive) return hive;
        }

        return null;
    }

    /// <summary>Tries at a hive per region: most are turned down for a row of legs that would run along a street.</summary>
    private const int HiveAttempts = 16;

    /// <summary>The heading of the local street passing nearest <paramref name="p"/> (0 where there is none).</summary>
    private float StreetHeadingNear(Vector2 p)
    {
        float best = float.MaxValue, heading = 0f;
        foreach (var e in Roads.EdgesNear(new Rect2(p.X - 60f, p.Y - 60f, p.X + 60f, p.Y + 60f), RoadClass.Local))
        foreach (var sg in e.Segments)
        {
            var d = sg.B - sg.A;
            float len2 = d.LengthSquared();
            if (len2 < 1e-4f) continue;
            float t = Math.Clamp(Vector2.Dot(p - sg.A, d) / len2, 0f, 1f);
            float dist = Vector2.DistanceSquared(p, sg.A + d * t);
            if (dist < best)
            {
                best = dist;
                heading = MathF.Atan2(d.Y, d.X);
            }
        }

        return heading;
    }

    /// <summary>A hive's spine: segments about 18 m long; a curve turns a little at every joint, a bend once in the middle.</summary>
    private static Vector2[] HiveSpine(Vector2 center, float yaw, float length, byte shape, float turn)
    {
        int n = Math.Max(2, (int)MathF.Ceiling(length / 18f));
        float step = length / n;
        var points = new Vector2[n + 1];
        float heading = yaw;
        for (int k = 0; k < n; k++)
        {
            if (k > 0 && shape == CurvedHive) heading += turn / (n - 1);
            if (k == n / 2 && shape == BentHive) heading += turn;
            points[k + 1] = points[k] + new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * step;
        }

        // Centered on its bounds' middle.
        var min = points[0];
        var max = points[0];
        foreach (var p in points)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }

        var offset = center - (min + max) * 0.5f;
        for (int k = 0; k <= n; k++) points[k] += offset;
        return points;
    }

    private Megastructure? TryHive(Rect2 region, Vector2[] spine, List<HiveLeg> legs, float halfDepth, int floors, byte shape, float towerSide, ulong id)
    {
        int n = spine.Length - 1;
        var zones = new List<Obb2>();
        for (int k = 0; k < n; k++)
        {
            zones.Add(Obb2.AlongSegment(spine[k], spine[k + 1], halfDepth + HiveGallery + HiveMargin, HiveMargin));
        }

        // Inside the region, mostly over Residential ground, clear of highways.
        var inner = new Rect2(region.MinX + 2f, region.MinZ + 2f, region.MaxX - 2f, region.MaxZ - 2f);
        foreach (var z in zones)
        {
            var b = z.Bounds();
            if (b.MinX < inner.MinX || b.MinZ < inner.MinZ || b.MaxX > inner.MaxX || b.MaxZ > inner.MaxZ) return null;
        }

        int residential = spine.Count(p => Districts.GetDistrict(p.X, p.Y) == DistrictType.Residential);
        if (residential * 10 < spine.Length * 7) return null;

        foreach (var highway in Roads.EdgesNear(region.Expand(40f), RoadClass.Highway))
        foreach (var seg in highway.Segments)
        foreach (var z in zones)
        {
            if (z.IntersectsSegment(seg.A, seg.B, highway.Width * 0.5f + 10f)) return null;
        }

        // Each segment's first floor clears the highest ground (and street) under it, on the 4 m lattice.
        var first = new float[n];
        int top = floors;
        for (int k = 0; k < n; k++)
        {
            var reach = Obb2.AlongSegment(spine[k], spine[k + 1], halfDepth + HiveGallery, 0f);
            float high = Terrain.RangeUnder(reach).High;
            first[k] = PlaceSite.LevelHeight * MathF.Ceiling((high + HiveClearance + HiveSlab) / PlaceSite.LevelHeight);
            top = Math.Min(top, (int)((Config.BandTop(Config.MaxBand) - 16f - first[k]) / PlaceSite.LevelHeight));
        }

        if (top < 8) return null;
        floors = top;

        var hive = new Megastructure
        {
            Id = id,
            Kind = MegastructureKind.HiveBlock,
            Variant = shape,
            Spine = spine,
            HalfDepth = halfDepth,
            Floors = floors,
            FirstFloor = first,
            Zones = zones,
            Legs = legs,
        };

        return PlaceTower(hive, region, towerSide) ?? hive;
    }

    /// <summary>
    /// The stair tower beside a hive block: off the middle-most segment whose side has room, the tower and the
    /// steps up to it clear of every street. Its ground floor stands on the highest ground under it; its next
    /// level is the first lattice floor at least 0.6 m higher, and so on up to the roof of its segment.
    /// </summary>
    private Megastructure? PlaceTower(Megastructure hive, Rect2 region, float side)
    {
        int n = hive.Segments;
        var order = Enumerable.Range(0, n).OrderBy(k => MathF.Abs(k - (n - 1) * 0.5f)).ThenBy(k => k);
        var streets = Roads.EdgesNear(region.Expand(30f), RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(region.Expand(30f), RoadClass.Arterial));
        streets.AddRange(Roads.CanalsNear(region.Expand(30f)));

        foreach (int k in order)
        {
            var a = hive.Spine[k];
            var b = hive.Spine[k + 1];
            if (Vector2.Distance(a, b) < 10f) continue;
            var dir = Vector2.Normalize(b - a);
            var normal = new Vector2(-dir.Y, dir.X) * side;
            var center = (a + b) * 0.5f + normal * (hive.HalfDepth + HiveGallery + TowerGap + TowerHalfDepth);
            var tower = new Obb2(center, new Vector2(TowerHalfWidth, TowerHalfDepth), MathF.Atan2(-normal.X, normal.Y)); // local +Y away from the hive
            var reach = Local(tower, -TowerHalfWidth - 1f, TowerHalfWidth + 1f, -TowerHalfDepth, TowerHalfDepth + 6f);

            var bounds = reach.Bounds();
            if (bounds.MinX < region.MinX + 2f || bounds.MinZ < region.MinZ + 2f || bounds.MaxX > region.MaxX - 2f || bounds.MaxZ > region.MaxZ - 2f) continue;
            if (streets.Any(e => e.Segments.Any(sg => reach.IntersectsSegment(sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback + 0.5f)))) continue;
            var (low, high) = Terrain.RangeUnder(tower);
            if (high - low > 2f) continue;

            float ground = high + 0.3f;
            var levels = new List<float> { ground };
            if (hive.Roof(k) < ground + 12f) continue;
            for (float level = PlaceSite.LevelHeight * MathF.Ceiling((ground + 0.6f) / PlaceSite.LevelHeight); level <= hive.Roof(k) + 0.01f; level += PlaceSite.LevelHeight)
            {
                levels.Add(level);
            }

            var zones = new List<Obb2>(hive.Zones) { reach.Shrink(-2f) };
            return new Megastructure
            {
                Id = hive.Id,
                Kind = hive.Kind,
                Variant = hive.Variant,
                Spine = hive.Spine,
                HalfDepth = hive.HalfDepth,
                Floors = hive.Floors,
                FirstFloor = hive.FirstFloor,
                Zones = zones,
                Legs = hive.Legs,
                Tower = tower,
                TowerSegment = k,
                TowerSide = side,
                TowerLevels = levels.ToArray(),
            };
        }

        return null;
    }

    /// <summary>
    /// Legs for a hive: two rows of blade piers about <see cref="HiveLegSpacing"/> apart. A leg that would stand on a
    /// street (or its sidewalk) slides along its row, up to 6 m, until clear, so legs gather at the street edges; one
    /// that cannot is left out (<see cref="BestHiveWindow"/> keeps only stretches the legs carry).
    /// </summary>
    private List<HiveLeg> LayHiveLegs(Rect2 region, Vector2[] spine, float halfDepth)
    {
        // The street segments near each body segment, with how far a leg must keep from their centerlines.
        var min = spine[0];
        var max = spine[0];
        foreach (var p in spine)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }

        var area = new Rect2(min.X - 40f, min.Y - 40f, max.X + 40f, max.Y + 40f);
        var streets = Roads.EdgesNear(area, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(area, RoadClass.Arterial));
        streets.AddRange(Roads.CanalsNear(area));
        int n = spine.Length - 1;
        var near = new List<(Vector2 A, Vector2 B, float Keep)>[n];
        for (int k = 0; k < n; k++)
        {
            var body = Obb2.AlongSegment(spine[k], spine[k + 1], halfDepth, 0f);
            near[k] = new List<(Vector2, Vector2, float)>();
            foreach (var e in streets)
            {
                float keep = e.Width * 0.5f + Config.StreetSetback + 0.3f;
                foreach (var sg in e.Segments)
                {
                    if (body.IntersectsSegment(sg.A, sg.B, keep + 0.5f)) near[k].Add((sg.A, sg.B, keep));
                }
            }
        }

        var legs = new List<HiveLeg>();
        foreach (float side in new[] { 1f, -1f })
        {
            float y = side * (halfDepth - HiveLegInset);
            for (int k = 0; k < n; k++)
            {
                var body = Obb2.AlongSegment(spine[k], spine[k + 1], halfDepth, 0f);
                float hx = body.HalfExtents.X;
                int count = Math.Max(2, (int)MathF.Round((hx * 2f - 4f) / HiveLegSpacing) + 1);
                var placed = new List<float>();
                for (int i = 0; i < count; i++)
                {
                    float target = -hx + 2f + (hx * 2f - 4f) * i / (count - 1);
                    for (int t = 0; t <= 16; t++)
                    {
                        float x = target + (t % 2 == 0 ? 1f : -1f) * ((t + 1) / 2) * 0.75f;
                        if (x < -hx + 1f || x > hx - 1f || placed.Any(p => MathF.Abs(p - x) < 3f)) continue;
                        var leg = Local(body, x - HiveLegHalfX, x + HiveLegHalfX, y - HiveLegHalfY, y + HiveLegHalfY);
                        bool onStreet = false;
                        foreach (var (a, b, keep) in near[k])
                        {
                            if (leg.IntersectsSegment(a, b, keep))
                            {
                                onStreet = true;
                                break;
                            }
                        }

                        if (onStreet) continue;
                        placed.Add(x);
                        legs.Add(new HiveLeg(k, x, side));
                        break;
                    }
                }
            }
        }

        return legs;
    }

    /// <summary>Shortest a hive is kept when its ends are cut back to where legs carry it.</summary>
    private const float HiveMinLength = 90f;

    /// <summary>
    /// The longest run of segments [Start, End) at least <see cref="HiveMinLength"/> long that the legs carry: along
    /// each row no span longer than <see cref="HiveMaxSpan"/> and no end reaching past its last leg by more than
    /// <see cref="HiveMaxOverhang"/>. A row of legs running down a street fails everywhere.
    /// </summary>
    private static (int Start, int End)? BestHiveWindow(Vector2[] spine, List<HiveLeg> legs)
    {
        int n = spine.Length - 1;
        var at = new float[n + 1];
        for (int k = 0; k < n; k++) at[k + 1] = at[k] + Vector2.Distance(spine[k], spine[k + 1]);

        for (int size = n; size >= 1; size--)
        for (int a = 0; a + size <= n; a++)
        {
            int b = a + size;
            if (at[b] - at[a] < HiveMinLength) return null;
            bool carried = true;
            foreach (float side in new[] { 1f, -1f })
            {
                var row = legs.Where(l => l.Side == side && l.Segment >= a && l.Segment < b)
                    .Select(l => at[l.Segment] + Vector2.Distance(spine[l.Segment], spine[l.Segment + 1]) * 0.5f + l.X)
                    .OrderBy(x => x).ToList();
                if (row.Count == 0 || row[0] - at[a] > HiveMaxOverhang || at[b] - row[^1] > HiveMaxOverhang) carried = false;
                for (int i = 1; carried && i < row.Count; i++)
                {
                    if (row[i] - row[i - 1] > HiveMaxSpan) carried = false;
                }

                if (!carried) break;
            }

            if (carried) return (a, b);
        }

        return null;
    }

    // ---- geometry

    /// <summary>Whether a hive floor at <paramref name="height"/> exists in segment k.</summary>
    private static bool HasFloor(Megastructure m, int k, float height) =>
        height >= m.FirstFloor[k] - 0.01f && height <= m.FirstFloor[k] + (m.Floors - 1) * PlaceSite.LevelHeight + 0.01f;

    /// <summary>
    /// A hive block: legs between the streets, a body on top stepping with the ground, beveled at its bends,
    /// lit underneath; a gallery with a railing on every floor of both long faces (the far side divided into
    /// balconies by fins); end railings where a gallery stops; parapets, tanks, plant rooms, masts and a lit
    /// sign on the roofs; billboards, pipes and service boxes on the gable ends; the stair tower and its bridges.
    /// </summary>
    private void AddHiveBlock(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Megastructures, 1));
        int n = m.Segments;
        float hd = m.HalfDepth, outer = hd + HiveGallery;
        byte shade = (byte)rng.Range(0, 4);
        // The bridge from the tower to its segment's gallery, in that segment's frame: where it lands along it.
        float bridgeAt = float.NaN;
        if (m.Tower is { } t)
        {
            var landing = t.ToWorld(new Vector2(TowerBridgeX, 0f));
            bridgeAt = m.Body(m.TowerSegment).ToLocal(landing).X;
        }

        bool BridgeLevel(int k, float height) => k == m.TowerSegment && m.Tower is not null && IsBridgeLevel(m, height);

        for (int k = 0; k < n; k++)
        {
            var body = m.Body(k);
            float hx = body.HalfExtents.X;
            float under = m.Underside(k), roof = m.Roof(k);
            Add(blocks, body, under, roof, BlockKind.Building, shade);

            // How much each end of the segment's railings is cut back on the inside of a bend (railings of
            // the two segments would otherwise cross), and which side is the inside.
            float startTurn = k > 0 ? Turn(m.Spine[k - 1], m.Spine[k], m.Spine[k + 1]) : 0f;
            float endTurn = k + 1 < n ? Turn(m.Spine[k], m.Spine[k + 1], m.Spine[k + 2]) : 0f;

            // The structure: per row, its legs (blade piers), a beam along the row on top of them, and where legs
            // stand far apart (a street between) a deeper girder. Beams run on through a bend to meet the next
            // segment's, unless that one stands at another height.
            foreach (float side in new[] { 1f, -1f })
            {
                float y = side * (hd - HiveLegInset), y0 = y - HiveLegHalfY, y1 = y + HiveLegHalfY;
                var xs = m.Legs.Where(l => l.Segment == k && l.Side == side).Select(l => l.X).OrderBy(x => x).ToList();
                foreach (float x in xs)
                {
                    var leg = Local(body, x - HiveLegHalfX, x + HiveLegHalfX, y0 + 0.05f, y1 - 0.05f);
                    Add(blocks, leg, Terrain.RangeUnder(leg).Low - FoundationDepth, under - HiveBeamDepth + 0.01f, BlockKind.Column);
                }

                float reachOut = MathF.Abs(y) + HiveLegHalfY;
                float x0 = -hx - (k > 0 && m.FirstFloor[k - 1] == m.FirstFloor[k] ? reachOut * MathF.Tan(MathF.Abs(startTurn) * 0.5f) : 0f);
                float x1 = hx + (k + 1 < n && m.FirstFloor[k + 1] == m.FirstFloor[k] ? reachOut * MathF.Tan(MathF.Abs(endTurn) * 0.5f) : 0f);
                Add(blocks, Local(body, x0, x1, y0, y1), under - HiveBeamDepth, under, BlockKind.Ledge);

                var stops = new List<float> { x0 };
                stops.AddRange(xs);
                stops.Add(x1);
                for (int i = 1; i < stops.Count; i++)
                {
                    bool end = i == 1 || i == stops.Count - 1;
                    if (stops[i] - stops[i - 1] <= (end ? HiveGirderSpan * 0.5f : HiveGirderSpan)) continue;
                    // (Its ends a few centimeters inside the legs, not in the plane of their faces.)
                    float g0 = i == 1 ? stops[0] : stops[i - 1] - HiveLegHalfX + 0.05f, g1 = i == stops.Count - 1 ? stops[i] : stops[i] + HiveLegHalfX - 0.05f;
                    Add(blocks, Local(body, g0, g1, y0 + 0.15f, y1 - 0.15f), under - HiveGirderDepth, under - HiveBeamDepth + 0.03f, BlockKind.Ledge);
                }
            }

            // Lights under the body, between the rows.
            float lit = hd - HiveLegInset - HiveLegHalfY - 0.4f;
            for (float x = -hx + 4f; x <= hx - 3.9f; x += 8f)
            {
                Add(blocks, Local(body, x - 0.1f, x + 0.1f, -lit, lit), under - 0.1f, under - 0.02f, BlockKind.Sign, ColdLight);
            }

            // Galleries on both faces, every floor.
            foreach (float side in new[] { 1f, -1f })
            {
                float y0 = side > 0f ? hd : -outer, y1 = side > 0f ? outer : -hd;
                float r = outer - 0.09f;
                float cutStart = side * startTurn > 0f ? r * MathF.Tan(MathF.Abs(startTurn) * 0.5f) : 0f;
                float cutEnd = side * endTurn > 0f ? r * MathF.Tan(MathF.Abs(endTurn) * 0.5f) : 0f;
                float ra = side > 0f ? outer - 0.13f : -outer + 0.05f, rb = ra + 0.08f;
                bool balconies = m.Tower is not null ? side != m.TowerSide : side < 0f;

                for (int j = 0; j < m.Floors; j++)
                {
                    float f = m.FirstFloor[k] + j * PlaceSite.LevelHeight;
                    Add(blocks, Local(body, -hx, hx, y0, y1), f - 0.35f, f, BlockKind.Ledge);

                    float x0 = -hx + cutStart, x1 = hx - cutEnd;
                    if (side == m.TowerSide && BridgeLevel(k, f)) AddRailingWithGap(blocks, body, x0, x1, ra, rb, f, bridgeAt);
                    else Add(blocks, Local(body, x0, x1, ra, rb), f, f + 1.05f, BlockKind.Railing);

                    // A gallery stopping at a hive end or a step: railed across its end.
                    bool startOpen = k > 0 && HasFloor(m, k - 1, f), endOpen = k + 1 < n && HasFloor(m, k + 1, f);
                    float ga = side > 0f ? hd + 0.05f : -outer + 0.05f, gb = side > 0f ? outer - 0.05f : -hd - 0.05f;
                    if (!startOpen) Add(blocks, Local(body, -hx + 0.05f, -hx + 0.13f, ga, gb), f, f + 1.05f, BlockKind.Railing);
                    if (!endOpen) Add(blocks, Local(body, hx - 0.13f, hx - 0.05f, ga, gb), f, f + 1.05f, BlockKind.Railing);
                }

                // Fins dividing the far side's galleries into balconies, full height.
                if (balconies)
                {
                    for (float x = -hx + 3f; x <= hx - 2.9f; x += 6f)
                    {
                        if (x - 0.2f < -hx + cutStart || x + 0.2f > hx - cutEnd) continue;    // into the next segment, inside a bend
                        Add(blocks, Local(body, x - 0.1f, x + 0.1f, y0, y1), under, roof, BlockKind.Ledge);
                    }
                }

                // The roof's parapet along this face (opened where the tower's bridge lands).
                float pa = side > 0f ? hd - 0.13f : -hd + 0.05f, pb = pa + 0.08f;
                float px0 = -hx + (side * startTurn > 0f ? hd * MathF.Tan(MathF.Abs(startTurn) * 0.5f) : 0f);
                float px1 = hx - (side * endTurn > 0f ? hd * MathF.Tan(MathF.Abs(endTurn) * 0.5f) : 0f);
                if (side == m.TowerSide && BridgeLevel(k, roof)) AddRailingWithGap(blocks, body, px0, px1, pa, pb, roof, bridgeAt);
                else Add(blocks, Local(body, px0, px1, pa, pb), roof, roof + 1.05f, BlockKind.Railing);
            }

            // Roof ends where the next roof is lower (or the hive ends): a parapet across.
            if (k == 0 || m.Roof(k - 1) < roof - 0.01f) Add(blocks, Local(body, -hx + 0.05f, -hx + 0.13f, -hd + 0.13f, hd - 0.13f), roof, roof + 1.05f, BlockKind.Railing);
            if (k + 1 == n || m.Roof(k + 1) < roof - 0.01f) Add(blocks, Local(body, hx - 0.13f, hx - 0.05f, -hd + 0.13f, hd - 0.13f), roof, roof + 1.05f, BlockKind.Railing);

            AddRoofTop(blocks, body, roof, rng, k == n / 2);

            // The bend into the next segment: bevel pieces on the outside, body and every floor both share,
            // with a railing along the bevel's edge.
            // (A bend too slight to open more than a few centimeters gets none: its bevels would be slivers.)
            if (k + 1 < n && Obb2.Joint(m.Spine[k], m.Spine[k + 1], m.Spine[k + 2], hd) is { } bodyJoint
                && Obb2.Joint(m.Spine[k], m.Spine[k + 1], m.Spine[k + 2], outer) is { } galleryJoint && galleryJoint.HalfExtents.X >= 0.02f)
            {
                Add(blocks, bodyJoint, MathF.Min(under, m.Underside(k + 1)), MathF.Max(roof, m.Roof(k + 1)), BlockKind.Building, shade);

                // The gallery's bevel starts just inside the body's chord (not at the spine, where its inner face would lie in the body's).
                var outside = JointOutside(m.Spine[k], m.Spine[k + 1], m.Spine[k + 2]);
                float sign = Vector2.Dot(galleryJoint.AxisZ, outside) > 0f ? 1f : -1f;
                float edge = sign * galleryJoint.HalfExtents.Y;
                float inner = -edge + sign * (bodyJoint.HalfExtents.Y * 2f - 0.05f);
                float e0 = edge - sign * 0.13f, e1 = edge - sign * 0.05f;
                var hl = galleryJoint.HalfExtents.X;
                var band = Local(galleryJoint, -hl, hl, MathF.Min(inner, edge), MathF.Max(inner, edge));
                for (int j = 0; j < m.Floors; j++)
                {
                    float f = m.FirstFloor[k] + j * PlaceSite.LevelHeight;
                    if (!HasFloor(m, k + 1, f)) continue;
                    Add(blocks, band, f - 0.35f, f, BlockKind.Ledge);
                    Add(blocks, Local(galleryJoint, -hl, hl, MathF.Min(e0, e1), MathF.Max(e0, e1)), f, f + 1.05f, BlockKind.Railing);
                }
            }
        }

        AddGableEnds(blocks, m, rng);
        if (m.Tower is not null) AddHiveTower(blocks, m);
    }

    private static Rect2 BoundsOf(IReadOnlyList<Obb2> boxes)
    {
        var b = boxes[0].Bounds();
        foreach (var box in boxes)
        {
            var o = box.Bounds();
            b = new Rect2(MathF.Min(b.MinX, o.MinX), MathF.Min(b.MinZ, o.MinZ), MathF.Max(b.MaxX, o.MaxX), MathF.Max(b.MaxZ, o.MaxZ));
        }

        return b;
    }

    /// <summary>The signed turn at p (radians, positive turning left) from a through p to b.</summary>
    private static float Turn(Vector2 a, Vector2 p, Vector2 b)
    {
        var d1 = Vector2.Normalize(p - a);
        var d2 = Vector2.Normalize(b - p);
        return MathF.Atan2(d1.X * d2.Y - d1.Y * d2.X, Vector2.Dot(d1, d2));
    }

    /// <summary>The outside of the bend at p, as <see cref="Obb2.Joint"/> sees it.</summary>
    private static Vector2 JointOutside(Vector2 a, Vector2 p, Vector2 b)
    {
        var d1 = Vector2.Normalize(p - a);
        var d2 = Vector2.Normalize(b - p);
        var along = Vector2.Normalize(d1 + d2);
        var left = new Vector2(-along.Y, along.X);
        return d1.X * d2.Y - d1.Y * d2.X > 0f ? -left : left;
    }

    /// <summary>A railing from x0 to x1 (between y0 and y1 of the frame) with a 2.6 m gap round <paramref name="gapAt"/> for a bridge.</summary>
    private static void AddRailingWithGap(List<Block> blocks, Obb2 frame, float x0, float x1, float y0, float y1, float floor, float gapAt)
    {
        float g0 = gapAt - TowerBridgeHalf - 0.1f, g1 = gapAt + TowerBridgeHalf + 0.1f;
        if (g0 > x0 + 0.2f) Add(blocks, Local(frame, x0, MathF.Min(g0, x1), y0, y1), floor, floor + 1.05f, BlockKind.Railing);
        if (g1 < x1 - 0.2f) Add(blocks, Local(frame, MathF.Max(g1, x0), x1, y0, y1), floor, floor + 1.05f, BlockKind.Railing);
    }

    /// <summary>On a roof: a water tank or two, a plant room, a mast, and (one per hive) a lit sign on posts.</summary>
    private void AddRoofTop(List<Block> blocks, Obb2 body, float roof, Rng rng, bool sign)
    {
        float hx = body.HalfExtents.X, hd = body.HalfExtents.Y;
        float x = -hx + 3f;
        while (x < hx - 3f)
        {
            float pick = rng.NextFloat();
            if (pick < 0.3f && x + 3f < hx - 2f)
            {
                float r = rng.Range(1f, 1.5f), tall = rng.Range(2.4f, 3.4f);
                var at = body.ToWorld(new Vector2(x + r, rng.Range(-hd + 3f + r, MathF.Max(-hd + 3.1f + r, hd - 3f - r))));
                Add(blocks, new Obb2(at, new Vector2(r * 0.924f), body.Yaw), roof, roof + tall, BlockKind.Tank);
                Add(blocks, new Obb2(at, new Vector2(r * 0.924f), body.Yaw + MathF.PI / 4f), roof, roof + tall, BlockKind.Tank);
                x += r * 2f + 2f;
            }
            else if (pick < 0.5f && x + 5f < hx - 2f)
            {
                Add(blocks, Local(body, x, x + 4f, -2f, 1.5f), roof, roof + 3f, BlockKind.Shed);
                x += 6f;
            }
            else if (pick < 0.62f)
            {
                float y = rng.Range(-hd + 3f, hd - 3f);
                Add(blocks, Local(body, x - 0.08f, x + 0.08f, y - 0.08f, y + 0.08f), roof, roof + rng.Range(5f, 9f), BlockKind.Stack);
                x += 3f;
            }
            else
            {
                x += 3f;
            }
        }

        if (sign && hx > 7f)
        {
            float w = MathF.Min(hx - 2f, 7f);
            foreach (float px in new[] { -w + 0.5f, w - 0.5f })
            {
                Add(blocks, Local(body, px - 0.15f, px + 0.15f, -0.15f, 0.15f), roof, roof + 2f, BlockKind.Machine, 1);
            }

            Add(blocks, Local(body, -w, w, -0.15f, 0.15f), roof + 2f, roof + 5f, BlockKind.Sign, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>The blank gable ends: a tall billboard, pipes running up, service boxes.</summary>
    private void AddGableEnds(List<Block> blocks, Megastructure m, Rng rng)
    {
        foreach (bool start in new[] { true, false })
        {
            int k = start ? 0 : m.Segments - 1;
            var body = m.Body(k);
            float hx = body.HalfExtents.X, hd = m.HalfDepth;
            float under = m.Underside(k), roof = m.Roof(k);
            float face = start ? -hx : hx, outward = start ? -1f : 1f;
            float Out(float d) => face + outward * d;

            if (roof - under > 24f && rng.Chance(0.75f))
            {
                float w = MathF.Min(hd * 0.6f, 6f), b0 = under + 8f, b1 = MathF.Min(roof - 6f, b0 + rng.Range(14f, 28f));
                Add(blocks, Local(body, MathF.Min(Out(0.03f), Out(0.12f)), MathF.Max(Out(0.03f), Out(0.12f)), -w, w), b0, b1, BlockKind.Sign, (byte)rng.Range(0, 6));
            }

            foreach (float y in new[] { -hd + 1.5f, hd - 1.5f })
            {
                Add(blocks, Local(body, MathF.Min(Out(0.02f), Out(0.32f)), MathF.Max(Out(0.02f), Out(0.32f)), y - 0.15f, y + 0.15f), under, roof, BlockKind.Machine, 1);
                for (float z = under + 3f; z < roof - 4f; z += rng.Range(10f, 18f))
                {
                    float yb = y > 0f ? y - 1.2f : y + 0.4f;
                    Add(blocks, Local(body, MathF.Min(Out(0.02f), Out(0.52f)), MathF.Max(Out(0.02f), Out(0.52f)), yb, yb + 0.8f), z, z + 1.1f, BlockKind.Machine, 0);
                }
            }
        }
    }

    // ---- the stair tower

    /// <summary>The bridge leaves the tower from its landing at the end facing the hive: this far along it, this wide either side.</summary>
    public const float TowerBridgeX = -1.4f, TowerBridgeHalf = 1.2f;

    /// <summary>Bridges cross to every third floor of the tower's segment, its first floor and its roof.</summary>
    public static bool IsBridgeLevel(Megastructure m, float height)
    {
        int k = m.TowerSegment;
        if (MathF.Abs(height - m.Roof(k)) < 0.01f) return true;
        if (!HasFloor(m, k, height)) return false;
        int j = (int)MathF.Round((height - m.FirstFloor[k]) / PlaceSite.LevelHeight);
        return j % 3 == 0;
    }

    /// <summary>
    /// The stair tower: a podium with steps up from the ground, switchback stairs to the hive's roof (see
    /// <see cref="AddStairCore"/>) on the side away from a solid core, corner piers, railings round every level
    /// (opened at the bridges), the core rising over the top as a plant room, and bridges with railings across to
    /// the galleries (and the roof).
    /// </summary>
    private void AddHiveTower(List<Block> blocks, Megastructure m)
    {
        var t = m.Tower!.Value;
        var levels = m.TowerLevels;
        float sx = TowerHalfWidth, sy = TowerHalfDepth;
        var (low, _) = Terrain.RangeUnder(t);
        float ground = levels[0], top = levels[^1];

        Add(blocks, t, low - FoundationDepth, ground, BlockKind.Ledge);
        AddStairCore(blocks, t, levels, BlockKind.Ledge);
        float core = -sx + StairLaneInset + 2f * StairLane + StairLaneGap + 1.7f; // past a 1.5 m walk beside the lanes
        Add(blocks, Local(t, core, sx, -sy, sy), ground, top + 3.5f, BlockKind.Ledge);
        foreach (float y in new[] { -sy, sy - 0.5f })
        {
            Add(blocks, Local(t, -sx, -sx + 0.5f, y, y + 0.5f), ground, top, BlockKind.Ledge);
        }

        // Steps up to the podium from the ground on the far side.
        var foot = Local(t, -2.6f, -0.2f, sy, sy + 5f);
        float stepsLow = Terrain.RangeUnder(foot).Low;
        if (ground - stepsLow > 0.12f)
        {
            int steps = Math.Max(1, (int)MathF.Round((ground - stepsLow) / StairRiser));
            AddStairsIn(blocks, t, -2.6f, -0.2f, sy, sy + MathF.Min(steps * 0.3f, 5f), stepsLow, ground, towardPositiveZ: false);
        }

        // Railings round each level above the ground, and the bridges across.
        var body = m.Body(m.TowerSegment);
        var landing = t.ToWorld(new Vector2(TowerBridgeX, -sy));
        float gallery = MathF.Abs(body.ToLocal(landing).Y) - (m.HalfDepth + HiveGallery);
        for (int i = 1; i < levels.Length; i++)
        {
            float level = levels[i], rail = level + 1.05f;
            Add(blocks, Local(t, -sx + 0.15f, -sx + 0.23f, -sy + 0.5f, sy - 0.5f), level, rail, BlockKind.Railing);
            Add(blocks, Local(t, -sx + 0.5f, core, sy - 0.13f, sy - 0.05f), level, rail, BlockKind.Railing);
            bool bridge = IsBridgeLevel(m, level);
            float b0 = TowerBridgeX - TowerBridgeHalf, b1 = TowerBridgeX + TowerBridgeHalf;
            if (bridge)
            {
                Add(blocks, Local(t, -sx + 0.5f, b0 - 0.1f, -sy + 0.05f, -sy + 0.13f), level, rail, BlockKind.Railing);
                Add(blocks, Local(t, b1 + 0.1f, core, -sy + 0.05f, -sy + 0.13f), level, rail, BlockKind.Railing);

                // Onto the gallery (overlapping it a little), or at the roof, where there is none, up to the body's face.
                bool roof = MathF.Abs(level - m.Roof(m.TowerSegment)) < 0.01f;
                float reach = roof ? gallery + HiveGallery : gallery;
                Add(blocks, Local(t, b0, b1, -sy - reach - (roof ? 0f : 0.3f), -sy + 0.3f), level - HiveSlab, level, BlockKind.Ledge);
                Add(blocks, Local(t, b0 + 0.05f, b0 + 0.13f, -sy - reach + 0.05f, -sy - 0.05f), level, rail, BlockKind.Railing);
                Add(blocks, Local(t, b1 - 0.13f, b1 - 0.05f, -sy - reach + 0.05f, -sy - 0.05f), level, rail, BlockKind.Railing);
            }
            else
            {
                Add(blocks, Local(t, -sx + 0.5f, core, -sy + 0.05f, -sy + 0.13f), level, rail, BlockKind.Railing);
            }
        }

        // Slit windows lit up the core's outer face.
        Add(blocks, Local(t, sx + 0.02f, sx + 0.08f, -0.3f, 0.3f), ground + 3f, top + 2f, BlockKind.Sign, WarmLight);
    }
}
