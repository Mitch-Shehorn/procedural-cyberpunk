using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// Landmarks: rare, big, memorable places to navigate by, at most one per 768 m region, seen from far off (the
/// game draws their silhouettes and lights past the chunks it has loaded). Each claims a superblock: its site, with
/// the local streets that would cross it left out (<see cref="RoadNetwork.LocalBlocked"/>). They are megastructures
/// (<see cref="MegastructuresNear"/> returns them too), so lots, entrances, catwalks and other megastructures keep
/// out of their ground the same way.
/// </summary>
/// <remarks>
/// A landmark's plan reads only districts, the heightfield, arterials and highways, never local streets, since
/// local streets read the landmark: there is no cycle.
/// </remarks>
public sealed partial class CityGenerator
{
    public const float LandmarkRegionSize = 768f;

    /// <summary>Chance a region has a landmark (where a site fits).</summary>
    private const float LandmarkChance = 0.85f;

    /// <summary>Local streets whose straight line from node to node passes this close to a landmark's site are left out
    /// (the margin covers their bow).</summary>
    private const float StreetClaimMargin = 18f;

    /// <summary>Ground kept clear round a landmark's site for its own use (no lots, no other megastructures).</summary>
    private const float LandmarkMargin = 6f;

    private readonly BoundedCache<(int, int), Megastructure?> _landmarkCache = new(512);

    /// <summary>Landmarks whose region touches <paramref name="area"/> (each kept inside its region).</summary>
    public List<Megastructure> LandmarksNear(Rect2 area)
    {
        int r0 = (int)MathF.Floor(area.MinX / LandmarkRegionSize), r1 = (int)MathF.Floor(area.MaxX / LandmarkRegionSize);
        int s0 = (int)MathF.Floor(area.MinZ / LandmarkRegionSize), s1 = (int)MathF.Floor(area.MaxZ / LandmarkRegionSize);
        var found = new List<Megastructure>();
        for (int s = s0; s <= s1; s++)
        for (int r = r0; r <= r1; r++)
        {
            if (LandmarkIn(r, s) is { } m) found.Add(m);
        }

        return found;
    }

    private Megastructure? LandmarkIn(int r, int s)
    {
        if (_landmarkCache.TryGetValue((r, s), out var cached)) return cached;
        return _landmarkCache.Set((r, s), PlanLandmark(r, s));
    }

    /// <summary>Whether a local street from <paramref name="a"/> to <paramref name="b"/> would cross a landmark's ground.</summary>
    private bool LandmarkBlocksStreet(Vector2 a, Vector2 b)
    {
        foreach (var m in LandmarksNear(Rect2.Around(a, b, StreetClaimMargin + 4f)))
        {
            if (m.Site.Shrink(-StreetClaimMargin).IntersectsSegment(a, b, 0f)) return true;
        }

        return false;
    }

    /// <summary>The landmark kinds a district can have, and the chance of the first.</summary>
    private static (MegastructureKind First, MegastructureKind Second, float FirstChance)? LandmarkKinds(DistrictType district) => district switch
    {
        DistrictType.CorpCore => (MegastructureKind.BroadcastTower, MegastructureKind.BroadcastTower, 1f),
        DistrictType.Residential => (MegastructureKind.Arena, MegastructureKind.BroadcastTower, 0.85f),
        DistrictType.Market => (MegastructureKind.Colossus, MegastructureKind.Arena, 0.6f),
        DistrictType.Industrial => (MegastructureKind.PowerStation, MegastructureKind.PowerStation, 1f),
        DistrictType.Slag => (MegastructureKind.Skyliner, MegastructureKind.Skyliner, 1f),
        _ => null,
    };

    /// <summary>The districts a landmark kind may stand in.</summary>
    private static bool LandmarkFits(MegastructureKind kind, DistrictType district) => kind switch
    {
        MegastructureKind.BroadcastTower => district is DistrictType.CorpCore or DistrictType.Residential,
        MegastructureKind.Arena => district is DistrictType.Residential or DistrictType.Market,
        MegastructureKind.Colossus => district is DistrictType.Market,
        MegastructureKind.PowerStation => district is DistrictType.Industrial,
        _ => district is DistrictType.Slag,
    };

    /// <summary>The heading of the arterial passing nearest <paramref name="p"/> (within 300 m; 0 where there is none).</summary>
    private float ArterialHeadingNear(Vector2 p)
    {
        float best = float.MaxValue, heading = 0f;
        foreach (var e in Roads.EdgesNear(new Rect2(p.X - 300f, p.Y - 300f, p.X + 300f, p.Y + 300f), RoadClass.Arterial))
        foreach (var sg in e.Segments)
        {
            float d = GeometryMath.DistanceToSegment(p, sg.A, sg.B);
            if (d < best)
            {
                best = d;
                heading = MathF.Atan2(sg.B.Y - sg.A.Y, sg.B.X - sg.A.X);
            }
        }

        return heading;
    }

    /// <summary>A landmark's site half size, and how far the ground under it may fall.</summary>
    private static (Vector2 Half, float Relief) LandmarkSize(MegastructureKind kind, ref Rng rng) => kind switch
    {
        MegastructureKind.BroadcastTower => (new Vector2(rng.Range(32f, 40f)), 8f),
        MegastructureKind.Arena => (new Vector2(rng.Range(62f, 70f), rng.Range(52f, 58f)), 7f),
        MegastructureKind.PowerStation => (new Vector2(rng.Range(74f, 86f), rng.Range(54f, 62f)), 10f),
        MegastructureKind.Colossus => (new Vector2(rng.Range(36f, 42f)), 6f),
        _ => (new Vector2(rng.Range(86f, 96f), rng.Range(40f, 46f)), 14f),
    };

    /// <summary>
    /// A landmark for region (r, s): a few tries at a spot well inside the region, its kind from the district there,
    /// its site turned at random, over ground of that district, not too steep, clear of arterials and highways.
    /// <see cref="Megastructure.Level"/> is the highest ground under the site plus the paving's lift.
    /// </summary>
    private Megastructure? PlanLandmark(int r, int s)
    {
        var rng = new Rng(Hash(WorldSeed, Salt.Landmarks, r, s));
        if (!rng.Chance(LandmarkChance)) return null;

        var region = new Rect2(r * LandmarkRegionSize, s * LandmarkRegionSize, (r + 1) * LandmarkRegionSize, (s + 1) * LandmarkRegionSize);

        // The first try to land in a district with landmarks settles the kind; the rest look for a site for it nearby (else
        // the kinds that fit most easily would crowd out the big ones).
        MegastructureKind? settled = null;
        var anchor = Vector2.Zero;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            var c = new Vector2(rng.Range(region.MinX + 160f, region.MaxX - 160f), rng.Range(region.MinZ + 160f, region.MaxZ - 160f));
            if (settled is not null) c = anchor + new Vector2(rng.Range(-150f, 150f), rng.Range(-150f, 150f));
            float turn = rng.Chance(0.5f) ? 0f : MathF.PI * 0.5f;
            float pick = rng.NextFloat();
            ulong id = Hash(WorldSeed, Salt.Landmarks, r, s, attempt);
            var district = Districts.GetDistrict(c.X, c.Y);
            if (LandmarkKinds(district) is not { } kinds) continue;
            if (settled is null)
            {
                settled = pick < kinds.FirstChance ? kinds.First : kinds.Second;
                anchor = c;
            }

            var kind = settled.Value;
            if (!LandmarkFits(kind, district)) continue;
            float yaw = ArterialHeadingNear(c) + turn;
            var sizeRng = new Rng(id);
            var (half, relief) = LandmarkSize(kind, ref sizeRng);

            // Moved to the middle of the room between the arterials and highways either way; it must fit there.
            var big = KeepFromMain(new Rect2(c.X - 260f, c.Y - 260f, c.X + 260f, c.Y + 260f));
            var ax = new Vector2(MathF.Cos(yaw), MathF.Sin(yaw));
            var ay = new Vector2(-ax.Y, ax.X);
            float px = Room(c, ax, big), nx = Room(c, -ax, big);
            if (px + nx < 4f) continue;
            c += ax * ((px - nx) * 0.5f);
            float py = Room(c, ay, big), ny = Room(c, -ay, big);
            c += ay * ((py - ny) * 0.5f);
            if ((px + nx) * 0.5f < half.X + StreetClaimMargin + 2f || (py + ny) * 0.5f < half.Y + StreetClaimMargin + 2f) continue;
            if (!region.Contains(c) || !LandmarkFits(kind, Districts.GetDistrict(c.X, c.Y))) continue;
            var site = new Obb2(c, half, yaw);
            var inner = new Rect2(region.MinX + 40f, region.MinZ + 40f, region.MaxX - 40f, region.MaxZ - 40f);
            var sb = site.Shrink(-StreetClaimMargin).Bounds();
            if (sb.MinX < inner.MinX || sb.MinZ < inner.MinZ || sb.MaxX > inner.MaxX || sb.MaxZ > inner.MaxZ) continue;
            var corners = site.Corners();
            if (corners.Count(p => LandmarkFits(kind, Districts.GetDistrict(p.X, p.Y))) < 3) continue;

            var (low, high) = HeightRange(site);
            if (high - low > relief) continue;

            var claim = site.Shrink(-StreetClaimMargin);
            bool clear = true;
            foreach (var e in Roads.EdgesNear(claim.Bounds().Expand(30f), RoadClass.Arterial))
            foreach (var sg in e.Segments)
            {
                if (clear && claim.IntersectsSegment(sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback)) clear = false;
            }

            foreach (var e in Roads.EdgesNear(claim.Bounds().Expand(60f), RoadClass.Highway))
            foreach (var sg in e.Segments)
            {
                if (clear && claim.IntersectsSegment(sg.A, sg.B, e.Width * 0.5f + 20f)) clear = false;
            }

            if (!clear) continue;

            return new Megastructure
            {
                Id = id,
                Kind = kind,
                Variant = (byte)sizeRng.Range(0, 4),
                Floors = 0,
                Site = site,
                Level = high + PavingLift,
                Zones = new[] { site.Shrink(-LandmarkMargin) },
            };
        }

        return null;
    }

    /// <summary>Arterial and highway pieces near an area, each with how far a landmark's ground keeps from its centerline.</summary>
    private List<(Vector2 A, Vector2 B, float Keep)> KeepFromMain(Rect2 area)
    {
        var near = new List<(Vector2, Vector2, float)>();
        foreach (var e in Roads.EdgesNear(area, RoadClass.Arterial))
        foreach (var sg in e.Segments) near.Add((sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback));
        foreach (var e in Roads.EdgesNear(area, RoadClass.Highway))
        foreach (var sg in e.Segments) near.Add((sg.A, sg.B, e.Width * 0.5f + 20f));
        return near;
    }

    /// <summary>How far from <paramref name="from"/> along <paramref name="dir"/> (in 8 m steps, up to 240 m) before a road's keep.</summary>
    private static float Room(Vector2 from, Vector2 dir, List<(Vector2 A, Vector2 B, float Keep)> roads)
    {
        // Only the pieces that come near the ray at all.
        var end = from + dir * 240f;
        var near = roads.Where(r => GeometryMath.DistanceToSegment(r.A, from, end) < 260f || GeometryMath.DistanceToSegment(r.B, from, end) < 260f).ToList();
        for (float d = 0f; d < 240f; d += 8f)
        {
            var p = from + dir * d;
            foreach (var (a, b, keep) in near)
            {
                if (GeometryMath.DistanceToSegment(p, a, b) < keep) return MathF.Max(0f, d - 4f);
            }
        }

        return 240f;
    }

    /// <summary>The natural ground's lowest and highest heights over a footprint, sampled every 8 m (the heightfield
    /// alone: the terrain map reads the streets, which read the landmarks).</summary>
    private (float Low, float High) HeightRange(Obb2 box)
    {
        float low = float.MaxValue, high = float.MinValue;
        var h = box.HalfExtents;
        int nx = Math.Max(2, (int)MathF.Ceiling(h.X * 2f / 8f)), ny = Math.Max(2, (int)MathF.Ceiling(h.Y * 2f / 8f));
        for (int i = 0; i <= nx; i++)
        for (int j = 0; j <= ny; j++)
        {
            var p = box.ToWorld(new Vector2(-h.X + h.X * 2f * i / nx, -h.Y + h.Y * 2f * j / ny));
            float y = Heightfield.Height(p.X, p.Y);
            low = MathF.Min(low, y);
            high = MathF.Max(high, y);
        }

        return (low, high);
    }

    /// <summary>
    /// A megastructure's blocks (every block it adds, before they are handed to the columns that own them): the game
    /// draws landmarks from far off with the big ones and the lights among them.
    /// </summary>
    public IReadOnlyList<Block> MegastructureBlocks(Megastructure m) => BuiltBlocks(m);
}
