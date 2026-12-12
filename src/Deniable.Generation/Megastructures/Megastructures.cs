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
}
