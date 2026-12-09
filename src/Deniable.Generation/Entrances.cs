using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

public enum EntranceKind
{
    /// <summary>A sealed door in a tall retaining wall beside a street: a tunnel mouth into the hill.</summary>
    HillsidePortal,

    /// <summary>A stair pit dug into open ground beside a sidewalk, ending at a sealed door.</summary>
    Stairwell,
}

/// <summary>
/// An undercity entrance, laid out on the terrain grid. <see cref="Cell"/> is the wall cell
/// (portals) or the top stair cell (stairwells); <see cref="Into"/> is the unit grid step
/// leading in: from the street into the wall, or down the stairs.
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

    /// <summary>Cells nothing else may use: the pit (or wall cell) and everything around it.</summary>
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

    /// <summary>A portal needs at least this much wall above the verge in front of it (door plus frame).</summary>
    private const float MinPortalWall = 3.6f;

    /// <summary>How deep a stairwell is dug: one terrace step.</summary>
    private const float StairwellDepth = 4f;

    private readonly Dictionary<(int, int), Entrance?> _entranceCache = new();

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

        var entrance = PickEntrance(r, s);
        if (_entranceCache.Count >= MaxCachedEntranceRegions) _entranceCache.Clear();
        _entranceCache[(r, s)] = entrance;
        return entrance;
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

        // Lots decide what counts as open ground (no building may sit on an entrance). Any lot that
        // could touch a cell of this region comes from a street within LotReach of it.
        var lotArea = region.Expand(LotReach + 2f * Config.TerrainCellSize);
        var lots = Roads.EdgesNear(lotArea, RoadClass.Local)
            .Concat(Roads.EdgesNear(lotArea, RoadClass.Arterial))
            .SelectMany(LotsAlong)
            .ToList();
        var lotIndex = new SpatialIndex(lots.Select(l => l.Footprint.Bounds()));

        Entrance? best = null;
        ulong bestTie = 0;
        foreach (var edge in streets)
        {
            foreach (var segment in edge.Segments)
            {
                foreach (int side in new[] { 1, -1 })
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

        bool IsOpen((int I, int J) cell)
        {
            var rect = Terrain.CellRect(cell.I, cell.J);
            var box = new Obb2(rect.Center, new Vector2(Config.TerrainCellSize * 0.5f), 0f);
            return lotIndex.Near(rect).All(k => !lots[k].Footprint.Overlaps(box, tolerance: 0f));
        }

        // Walk out from the sidewalk's edge, cell by cell. The first tall wall reachable on the
        // level makes a portal; failing that, the first open cell past the verge may make a stairwell.
        Entrance? Candidate(RoadEdge edge, RoadSegment segment, int side)
        {
            var direction = Vector2.Normalize(segment.B - segment.A);
            var normal = GeometryMath.Perpendicular(direction) * side;
            var start = segment.Midpoint + normal * (segment.Width * 0.5f + Config.StreetSetback);
            float arterialBonus = edge.Class == RoadClass.Arterial ? 4f : 0f;

            var walk = new List<(int I, int J)>();
            for (float t = 0.5f; t <= 20f; t += 1f)
            {
                var p = start + normal * t;
                var cell = Terrain.CellAt(p.X, p.Y);
                if (walk.Count == 0 || walk[^1] != cell) walk.Add(cell);
            }

            float? level = null;          // walking surface so far (verge or flat open ground)
            Entrance? stairwell = null;   // first open cell past the verge, if it suits a stairwell
            for (int k = 0; k + 1 < walk.Count; k++)
            {
                var (a, b) = (walk[k], walk[k + 1]);
                var into = (I: b.I - a.I, J: b.J - a.J);
                if (Math.Abs(into.I) + Math.Abs(into.J) != 1) break; // only straight across a cell edge

                var cellA = Terrain.Cell(a.I, a.J);
                var cellB = Terrain.Cell(b.I, b.J);
                float floor = cellA.UnderRoad ? Roads.StreetHeight(FaceCenter(a, b)) - TerrainMap.VergeDrop : cellA.Top;
                if (!cellA.UnderRoad && (!IsOpen(a) || (level is { } l && MathF.Abs(floor - l) > 0.6f))) break;
                level ??= floor;

                if (cellB.UnderRoad) continue;

                var probe = new Entrance(EntranceKind.HillsidePortal, b, into, floor, cellB.Top, 0f);
                if (PortalScore(probe, floor) is { } wall) return probe with { Score = wall + arterialBonus + 2f };

                // A stairwell starts at the first open cell past the verge, dug in level with it.
                if (cellA.UnderRoad && stairwell is null && StairwellScore(probe, floor) is { } stairs)
                {
                    stairwell = probe with
                    {
                        Kind = EntranceKind.Stairwell,
                        FloorY = cellB.Top - StairwellDepth,
                        Score = stairs + arterialBonus,
                    };
                }

                if (MathF.Abs(cellB.Top - floor) > 0.6f) break; // a step we cannot walk past
            }

            return stairwell;
        }

        // A wall face tall enough for the doorway (the frame fits inside one cell's face), with open
        // ground above it so no building hides it. Taller walls and walls with tall flanks score higher.
        float? PortalScore(Entrance e, float floor)
        {
            float wall = e.GroundY - floor;
            if (wall < MinPortalWall || !IsOpen(e.Cell)) return null;

            float flanks = 0f;
            var across = e.Across;
            foreach (int a in new[] { -1, 1 })
            {
                var flankCell = Terrain.Cell(e.Cell.I + across.I * a, e.Cell.J + across.J * a);
                if (!flankCell.UnderRoad && flankCell.Top >= floor + MinPortalWall - 0.5f) flanks += 1.5f;
            }

            return MathF.Min(wall, 16f) + flanks;
        }

        // Flat, open ground level with the verge, room for the pit, and solid ground around it.
        float? StairwellScore(Entrance e, float vergeY)
        {
            float level = e.GroundY;
            if (MathF.Abs(level - vergeY) > 0.6f) return null;

            for (int k = 0; k < Entrance.PitLength; k++)
            {
                var cell = Terrain.Cell(e.Step(k).I, e.Step(k).J);
                if (cell.UnderRoad || MathF.Abs(cell.Top - level) > 0.01f || !IsOpen(e.Step(k))) return null;
            }

            var back = Terrain.Cell(e.Step(Entrance.PitLength).I, e.Step(Entrance.PitLength).J);
            if (back.UnderRoad || back.Top < level - 0.01f) return null;

            var across = e.Across;
            for (int k = 0; k < Entrance.PitLength; k++)
            foreach (int a in new[] { -1, 1 })
            {
                var (i, j) = e.Step(k);
                var wall = Terrain.Cell(i + across.I * a, j + across.J * a);
                if (wall.UnderRoad || wall.Top < level - 0.01f) return null;
            }

            return 6f + (level < Config.TerraceStep ? 3f : 0f);
        }
    }

    // ---- geometry --------------------------------------------------------

    /// <summary>Doors, frames, stairs, railings and signs for the entrances this chunk owns.</summary>
    private void AddEntrances(List<Block> blocks, Rect2 chunk, IEnumerable<Entrance> entrances)
    {
        foreach (var e in entrances)
        {
            if (!chunk.Contains(Terrain.CellRect(e.Cell.I, e.Cell.J).Center)) continue;

            if (e.Kind == EntranceKind.HillsidePortal) AddPortal(blocks, e);
            else AddStairwell(blocks, e);
        }
    }

    private void AddPortal(List<Block> blocks, Entrance e)
    {
        // The door sits in the wall face between the verge and the wall cell, facing the street.
        var face = FaceCenter(e.Step(-1), e.Cell);
        float floor = e.FloorY;
        float wallTop = e.GroundY;
        AddDoorway(blocks, face, e, floor, floorDepth: 1.5f, maxTop: wallTop);

        // A glowing sign above the doorway if the wall has room, otherwise standing on top of the wall.
        if (wallTop - floor >= 5.6f)
        {
            blocks.Add(Block.FromFootprint(FacePanel(face, e, 2.4f, 0.15f, 0.12f), floor + 4.5f, floor + 5.2f, BlockKind.EntranceSign));
        }
        else
        {
            blocks.Add(Block.FromFootprint(FacePanel(face, e, 1.8f, 0.1f, -0.3f), wallTop + 0.3f, wallTop + 1.0f, BlockKind.EntranceSign));
        }
    }

    private void AddStairwell(List<Block> blocks, Entrance e)
    {
        float ground = e.GroundY, floor = e.FloorY;
        var across = e.Across;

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
        blocks.Add(new Block(Aabb.FromRect(run, floor, ground), BlockKind.EntranceStairs, climb));

        // The sealed door at the far end of the landing, facing back up the stairs.
        var landing = e.Step(Entrance.PitLength - 1);
        var face = FaceCenter(landing, e.Step(Entrance.PitLength));
        AddDoorway(blocks, face, e, floor, floorDepth: 0f, maxTop: ground);

        // Railings along both sides of the pit and across its far end, with a sign on the far one.
        float cell = Config.TerrainCellSize;
        var pitStart = Terrain.CellRect(e.Cell.I, e.Cell.J).Center - new Vector2(e.Into.I, e.Into.J) * (cell * 0.5f);
        var along = new Vector2(e.Into.I, e.Into.J);
        var side = new Vector2(across.I, across.J);
        float length = cell * Entrance.PitLength;
        foreach (int a in new[] { -1, 1 })
        {
            var center = pitStart + along * (length * 0.5f) + side * (a * (cell * 0.5f + 0.06f));
            var rail = new Obb2(center, new Vector2(length * 0.5f, 0.06f), MathF.Atan2(along.Y, along.X));
            blocks.Add(Block.FromFootprint(rail, ground, ground + 1.05f, BlockKind.Railing));
        }

        var backRail = FacePanel(face, e, cell * 0.5f, 0.06f, -0.06f);
        blocks.Add(Block.FromFootprint(backRail, ground, ground + 1.05f, BlockKind.Railing));
        blocks.Add(Block.FromFootprint(FacePanel(face, e, 2.4f, 0.15f, -0.3f), ground + 1.1f, ground + 1.8f, BlockKind.EntranceSign));
    }

    /// <summary>A sealed door in a frame, standing in a wall face and facing back the way <see cref="Entrance.Into"/> comes from.</summary>
    private void AddDoorway(List<Block> blocks, Vector2 face, Entrance e, float floor, float floorDepth, float maxTop)
    {
        float doorTop = MathF.Min(floor + 3.2f, maxTop - 0.5f);
        float frameTop = MathF.Min(floor + 3.8f, maxTop - 0.1f);
        float bottom = floor - floorDepth; // reaches into sloping verge so no gap shows under the door

        blocks.Add(Block.FromFootprint(FacePanel(face, e, 1.35f, 0.12f, 0.06f), bottom, doorTop, BlockKind.EntranceDoor));

        var across = new Vector2(e.Across.I, e.Across.J);
        foreach (int a in new[] { -1, 1 })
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
