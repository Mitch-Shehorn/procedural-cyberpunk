using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

public enum EntranceKind
{
    /// <summary>A sealed door in a tall terrace wall beside a street. Not built since the ground became smooth (no terrace walls).</summary>
    HillsidePortal,

    /// <summary>A stair pit dug into open ground beside a sidewalk, ending at a sealed door.</summary>
    Stairwell,
}

/// <summary>
/// An undercity entrance, laid out on the site cells (see <see cref="TerrainMap"/>).
/// <see cref="Cell"/> is the top stair cell; <see cref="Into"/> is the unit grid step leading
/// down the stairs, away from the street. The stairs start at <see cref="GroundY"/>, level with
/// the ground at the pit's street end, and reach the door at <see cref="FloorY"/>.
/// </summary>
public readonly record struct Entrance(
    EntranceKind Kind,
    (int I, int J) Cell,
    (int I, int J) Into,
    float FloorY,
    float GroundY,
    float Score)
{
    /// <summary>Number of cells a stairwell's pit runs: two of stairs and a landing.</summary>
    public const int PitLength = 3;

    public (int I, int J) Step(int k) => (Cell.I + Into.I * k, Cell.J + Into.J * k);

    /// <summary>The grid step across the entrance (perpendicular to <see cref="Into"/>).</summary>
    public (int I, int J) Across => (Into.J != 0 ? 1 : 0, Into.I != 0 ? 1 : 0);

    /// <summary>Cells dug out (stairwells only): the stairs and the landing.</summary>
    public IEnumerable<(int I, int J)> PitCells()
    {
        if (Kind != EntranceKind.Stairwell) yield break;
        for (int k = 0; k < PitLength; k++) yield return Step(k);
    }

    /// <summary>Cells nothing else may use: the pit and everything around it.</summary>
    public IEnumerable<(int I, int J)> ReservedCells()
    {
        int length = Kind == EntranceKind.Stairwell ? PitLength + 1 : 1;
        var across = Across;
        for (int k = -1; k < length; k++)
        for (int a = -1; a <= 1; a++)
        {
            var (i, j) = Step(k);
            yield return (i + across.I * a, j + across.J * a);
        }
    }
}

public sealed partial class CityGenerator
{
    private const int MaxCachedEntranceRegions = 4_000;

    /// <summary>How deep a stairwell is dug: one building floor.</summary>
    private const float StairwellDepth = 4f;

    /// <summary>The concrete wall ringing a stairwell pit, outside the pit's own cells.</summary>
    private const float PitWallThickness = 0.3f;

    /// <summary>How much the ground may rise or fall along the pit's street end (the top of the stairs is level)...</summary>
    private const float MaxPitFrontStep = 0.15f;

    /// <summary>...and over the whole pit and its wall.</summary>
    private const float MaxPitRelief = 1.5f;

    /// <summary>How far out from the sidewalk the search walks.</summary>
    private const float MaxWalk = 20f;

    private static readonly int[] BothSides = { 1, -1 };
    private static readonly int[] LeftThenRight = { -1, 1 };

    private readonly BoundedCache<(int, int), Entrance?> _entranceCache = new(MaxCachedEntranceRegions);

    /// <summary>Entrances whose cell lies in <paramref name="area"/> (each region's pick, if any).</summary>
    public List<Entrance> EntrancesNear(Rect2 area)
    {
        float size = Config.EntranceRegionSize;
        int r0 = (int)MathF.Floor(area.MinX / size), r1 = (int)MathF.Floor(area.MaxX / size);
        int s0 = (int)MathF.Floor(area.MinZ / size), s1 = (int)MathF.Floor(area.MaxZ / size);
        var found = new List<Entrance>();

        for (int s = s0; s <= s1; s++)
        for (int r = r0; r <= r1; r++)
        {
            if (RegionEntrance(r, s) is { } entrance)
            {
                var center = Terrain.CellRect(entrance.Cell.I, entrance.Cell.J).Center;
                if (area.Contains(center)) found.Add(entrance);
            }
        }

        return found;
    }

    private Entrance? RegionEntrance(int r, int s)
    {
        if (_entranceCache.TryGetValue((r, s), out var cached)) return cached;
        return _entranceCache.Set((r, s), PickEntrance(r, s));
    }

    /// <summary>
    /// The best entrance spot in one region: every street-side spot that already looks like
    /// an entrance is scored, and the highest score wins. Depends only on the region, so every
    /// chunk that asks gets the same answer.
    /// </summary>
    private Entrance? PickEntrance(int r, int s)
    {
        if (!new Rng(Hash(WorldSeed, Salt.Entrances, r, s)).Chance(Config.EntranceChance)) return null;

        float size = Config.EntranceRegionSize;
        var region = new Rect2(r * size, s * size, (r + 1) * size, (s + 1) * size);
        var streets = Roads.EdgesNear(region.Expand(24f), RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(region.Expand(24f), RoadClass.Arterial));


        Entrance? best = null;
        ulong bestTie = 0;
        var walk = new List<(int I, int J)>(24);

        // A walk reaches about 20 m from the sidewalk, so a piece of street further than that from
        // the region cannot place an entrance in it.
        var reach = region.Expand(MaxWalk + 2f * Config.TerrainCellSize);
        foreach (var edge in streets)
        {
            foreach (var segment in edge.Segments)
            {
                if (!reach.Overlaps(segment.Bounds.Expand(Config.StreetSetback))) continue;

                foreach (int side in BothSides)
                {
                    if (Candidate(edge, segment, side) is not { } candidate) continue;

                    var center = Terrain.CellRect(candidate.Cell.I, candidate.Cell.J).Center;
                    if (!region.Contains(center)) continue;

                    ulong tie = Hash(WorldSeed, Salt.Entrances, candidate.Cell.I, candidate.Cell.J);
                    bool better = best is null || candidate.Score > best.Value.Score ||
                                  (candidate.Score == best.Value.Score && tie > bestTie);
                    if (better)
                    {
                        best = candidate;
                        bestTie = tie;
                    }
                }
            }
        }

        return best;

        // Open ground: no lot candidate touches the cell, so no building can ever stand on the entrance.
        bool IsOpen((int I, int J) cell) => IsLotFree(cell.I, cell.J) && !Terrain.IsPaved(cell.I, cell.J);

        // Walk out from the sidewalk, cell by cell: the first cell clear of street paving, entered
        // straight from a paved one, may start a stairwell dug away from the street.
        Entrance? Candidate(RoadEdge edge, RoadSegment segment, int side)
        {
            var direction = Vector2.Normalize(segment.B - segment.A);
            var normal = GeometryMath.Perpendicular(direction) * side;
            var start = segment.Midpoint + normal * (segment.Width * 0.5f + Config.StreetSetback);
            float arterialBonus = edge.Class == RoadClass.Arterial ? 4f : 0f;

            walk.Clear();
            for (float t = -0.5f; t <= MaxWalk; t += 1f)
            {
                var p = start + normal * t;
                var cell = Terrain.CellAt(p.X, p.Y);
                if (walk.Count == 0 || walk[^1] != cell) walk.Add(cell);
            }

            for (int k = 0; k + 1 < walk.Count; k++)
            {
                var (a, b) = (walk[k], walk[k + 1]);
                var into = (I: b.I - a.I, J: b.J - a.J);
                if (Math.Abs(into.I) + Math.Abs(into.J) != 1) return null; // only straight across a cell edge
                if (!Terrain.IsPaved(a.I, a.J)) return null;
                if (Terrain.IsPaved(b.I, b.J)) continue;

                var probe = new Entrance(EntranceKind.Stairwell, b, into, 0f, 0f, 0f);
                if (StairwellGround(probe) is not { } ground) return null;

                return probe with
                {
                    GroundY = ground,
                    FloorY = ground - StairwellDepth,
                    Score = 6f + (ground < 4f ? 3f : 0f) + arterialBonus,
                };
            }

            return null;
        }

        // Open ground for the pit, with open ground beyond its far end and along both sides (where
        // its wall goes), about level along its street end and not too steep over all. Returns the
        // height the stairs start at: the highest ground along the street end.
        float? StairwellGround(Entrance e)
        {
            for (int k = 0; k <= Entrance.PitLength; k++)
            {
                if (!IsOpen(e.Step(k))) return null;
            }

            var across = e.Across;
            for (int k = 0; k < Entrance.PitLength; k++)
            foreach (int a in LeftThenRight)
            {
                var (i, j) = e.Step(k);
                if (!IsOpen((i + across.I * a, j + across.J * a))) return null;
            }

            var (frontA, frontB) = PitFront(e);
            float frontLow = float.MaxValue, frontHigh = float.MinValue;
            for (int k = 0; k <= 4; k++)
            {
                float h = Terrain.SurfaceAt(Vector2.Lerp(frontA, frontB, k / 4f));
                frontLow = MathF.Min(frontLow, h);
                frontHigh = MathF.Max(frontHigh, h);
            }

            if (frontHigh - frontLow > MaxPitFrontStep) return null;

            var (low, high) = Terrain.RangeUnder(PitHole(e));
            return high - low > MaxPitRelief ? null : frontHigh;
        }
    }

    /// <summary>The pit's own cells (the stairs and the landing) as one rectangle.</summary>
    private Rect2 PitRect(Entrance e)
    {
        var first = Terrain.CellRect(e.Cell.I, e.Cell.J);
        var last = Terrain.CellRect(e.Step(Entrance.PitLength - 1).I, e.Step(Entrance.PitLength - 1).J);
        return new Rect2(MathF.Min(first.MinX, last.MinX), MathF.Min(first.MinZ, last.MinZ),
            MathF.Max(first.MaxX, last.MaxX), MathF.Max(first.MaxZ, last.MaxZ));
    }

    /// <summary>What is cut out of the ground for a stairwell: the pit and the wall ringing it.</summary>
    private Obb2 PitHole(Entrance e)
    {
        var rect = PitRect(e).Expand(PitWallThickness);
        return new Obb2(rect.Center, new Vector2((rect.MaxX - rect.MinX) * 0.5f, (rect.MaxZ - rect.MinZ) * 0.5f), 0f);
    }

    /// <summary>The pit's street end: the edge of its top stair cell facing back the way the walk came.</summary>
    private (Vector2 A, Vector2 B) PitFront(Entrance e)
    {
        var face = FaceCenter(e.Step(-1), e.Cell);
        var across = new Vector2(e.Across.I, e.Across.J) * (Config.TerrainCellSize * 0.5f);
        return (face - across, face + across);
    }

    // ---- geometry --------------------------------------------------------

    /// <summary>Pits, walls, doors, frames, stairs and signs for the entrances this chunk owns.</summary>
    private void AddEntrances(List<Block> blocks, Rect2 chunk, IEnumerable<Entrance> entrances)
    {
        foreach (var e in entrances)
        {
            if (e.Kind == EntranceKind.Stairwell && chunk.Contains(Terrain.CellRect(e.Cell.I, e.Cell.J).Center)) AddStairwell(blocks, e);
        }
    }

    private void AddStairwell(List<Block> blocks, Entrance e)
    {
        float ground = e.GroundY, floor = e.FloorY;

        // The pit is cut out of the ground (see BuildGround): a floor, and a concrete wall ringing
        // it with a parapet on three sides, open at the street end where the stairs come down.
        var pit = PitRect(e);
        blocks.Add(new Block(Aabb.FromRect(pit, floor - FoundationDepth, floor), BlockKind.Ground));
        var (frontA, frontB) = PitFront(e);
        var toStreet = Vector2.Normalize((frontA + frontB) * 0.5f - pit.Center);
        AddRetainingWall(blocks, PitHole(e), PitWallThickness, ground, floor, toStreet);

        // Stairs over the first two pit cells, climbing back toward the street.
        var top = Terrain.CellRect(e.Cell.I, e.Cell.J);
        var second = Terrain.CellRect(e.Step(1).I, e.Step(1).J);
        var run = new Rect2(MathF.Min(top.MinX, second.MinX), MathF.Min(top.MinZ, second.MinZ),
            MathF.Max(top.MaxX, second.MaxX), MathF.Max(top.MaxZ, second.MaxZ));
        var climb = e.Into switch
        {
            (1, 0) => RampRise.TowardNegativeX,
            (-1, 0) => RampRise.TowardPositiveX,
            (0, 1) => RampRise.TowardNegativeZ,
            _ => RampRise.TowardPositiveZ,
        };
        AddStairs(blocks, run, floor, ground, climb, BlockKind.EntranceStairs, walls: false);

        // The sealed door at the far end of the landing, facing back up the stairs, with a sign on the wall above.
        var landing = e.Step(Entrance.PitLength - 1);
        var face = FaceCenter(landing, e.Step(Entrance.PitLength));
        AddDoorway(blocks, face, e, floor, floorDepth: 0f, maxTop: ground);
        float wallTop = Terrain.SurfaceAt(face) + WallLip + WallParapet;
        blocks.Add(Block.FromFootprint(FacePanel(face, e, 2.4f, 0.12f, -PitWallThickness * 0.5f), wallTop - 0.05f, wallTop + 0.65f, BlockKind.EntranceSign));
    }

    /// <summary>A sealed door in a frame, standing in a wall face and facing back the way <see cref="Entrance.Into"/> comes from.</summary>
    private void AddDoorway(List<Block> blocks, Vector2 face, Entrance e, float floor, float floorDepth, float maxTop)
    {
        float doorTop = MathF.Min(floor + 3.2f, maxTop - 0.5f);
        float frameTop = MathF.Min(floor + 3.8f, maxTop - 0.1f);
        float bottom = floor - floorDepth; // reaches into sloping verge so no gap shows under the door

        blocks.Add(Block.FromFootprint(FacePanel(face, e, 1.35f, 0.12f, 0.06f), bottom, doorTop, BlockKind.EntranceDoor));

        var across = new Vector2(e.Across.I, e.Across.J);
        foreach (int a in LeftThenRight)
        {
            var pillarCenter = face + across * (a * 1.65f);
            blocks.Add(Block.FromFootprint(FacePanel(pillarCenter, e, 0.3f, 0.3f, 0.3f), bottom, frameTop, BlockKind.EntranceFrame));
        }

        blocks.Add(Block.FromFootprint(FacePanel(face, e, 1.95f, 0.3f, 0.3f), doorTop, frameTop, BlockKind.EntranceFrame));
    }

    /// <summary>The midpoint of the shared edge between two neighboring cells.</summary>
    private Vector2 FaceCenter((int I, int J) a, (int I, int J) b) =>
        (Terrain.CellRect(a.I, a.J).Center + Terrain.CellRect(b.I, b.J).Center) * 0.5f;

    /// <summary>
    /// A thin rectangle lying along a wall face: <paramref name="halfWidth"/> along the face,
    /// <paramref name="halfDepth"/> through it, its center pushed <paramref name="outward"/>
    /// toward the side the entrance is approached from.
    /// </summary>
    private static Obb2 FacePanel(Vector2 face, Entrance e, float halfWidth, float halfDepth, float outward)
    {
        var into = new Vector2(e.Into.I, e.Into.J);
        var across = new Vector2(e.Across.I, e.Across.J);
        return new Obb2(face - into * outward, new Vector2(halfWidth, halfDepth), MathF.Atan2(across.Y, across.X));
    }
}
