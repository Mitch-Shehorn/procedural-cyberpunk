using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 3, connectors: catwalks between buildings and ramps between terraces. Undercity
// entrances, also connectors, live in Entrances.cs.
public sealed partial class CityGenerator
{
    private static readonly (int Di, int Dj, RampRise Rise)[] RampDirections =
    {
        (0, 1, RampRise.TowardPositiveZ), (1, 0, RampRise.TowardPositiveX),
        (0, -1, RampRise.TowardNegativeZ), (-1, 0, RampRise.TowardNegativeX),
    };

    private void AddCatwalks(List<Block> blocks, List<BuildingMass> buildings, List<ParkingSite> parking)
    {
        const float minGap = 3f, maxGap = 14f, maxCenterDistance = 48f;

        for (int i = 0; i < buildings.Count; i++)
        {
            for (int j = i + 1; j < buildings.Count; j++)
            {
                var a = buildings[i];
                var b = buildings[j];
                // The walkway must clear both buildings' ground floors and stay a floor below the lower roof.
                float floorOfBoth = MathF.Max(a.BaseHigh, b.BaseHigh);
                float lowestRoof = MathF.Min(a.Roof, b.Roof);
                if (lowestRoof - floorOfBoth < 12f) continue;

                var ca = a.Footprint.Center;
                var cb = b.Footprint.Center;
                float distance = Vector2.Distance(ca, cb);
                if (distance > maxCenterDistance) continue;

                // Where the line between the two centers leaves each building.
                float exitA = ExitFraction(a.Footprint, cb), exitB = ExitFraction(b.Footprint, ca);
                float gap = (1f - exitA - exitB) * distance;
                if (gap < minGap || gap > maxGap) continue;

                var (lowId, highId) = a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);
                var rng = new Rng(Hash(WorldSeed, Salt.Connectors, unchecked((long)lowId), unchecked((long)highId)));
                if (!rng.Chance(0.35f)) continue;

                var start = ca + (cb - ca) * exitA;
                var end = cb + (ca - cb) * exitB;
                if (Blocked(start, end, a.Id, b.Id)) continue;

                int floors = (int)((lowestRoof - floorOfBoth - 4f) / Config.FloorHeight);
                float y = floorOfBoth + Config.FloorHeight * rng.Range(2, Math.Max(3, floors + 1));

                // Skip it if a terrace between the buildings rises into the walkway.
                bool hitsGround = false;
                for (float t = 0f; t <= 1f; t += 0.25f)
                {
                    var p = Vector2.Lerp(start, end, t);
                    if (Terrain.SurfaceAt(p.X, p.Y) > y - 3f) hitsGround = true;
                }

                if (hitsGround) continue;

                var walk = Obb2.AlongSegment(start, end, halfWidth: 1f, endExtension: 0.5f);
                blocks.Add(Block.FromFootprint(walk, y - 0.3f, y, BlockKind.Catwalk));
            }
        }

        bool Blocked(Vector2 start, Vector2 end, ulong idA, ulong idB)
        {
            foreach (var o in buildings)
            {
                if (o.Id != idA && o.Id != idB && o.Footprint.IntersectsSegment(start, end, 1f)) return true;
            }

            foreach (var site in parking)
            {
                if (site.Kind == ParkingKind.Garage && site.Footprint.IntersectsSegment(start, end, 1f)) return true;
            }

            return false;
        }
    }

    /// <summary>The fraction of the way from the box's center toward <paramref name="target"/> where the line exits the box.</summary>
    private static float ExitFraction(Obb2 box, Vector2 target)
    {
        var local = box.ToLocal(target);
        float tx = MathF.Abs(local.X) < 1e-6f ? float.MaxValue : box.HalfExtents.X / MathF.Abs(local.X);
        float tz = MathF.Abs(local.Y) < 1e-6f ? float.MaxValue : box.HalfExtents.Y / MathF.Abs(local.Y);
        return MathF.Min(tx, tz);
    }

    /// <summary>
    /// Ramps between terraces: in open ground (no street, no lot), a cell sitting one terrace
    /// below a neighboring open cell may get a ramp climbing onto it, running back over the cell
    /// behind it too so the slope stays walkable (two cells of run per terrace step). Only in the
    /// middle of a straight stretch of terrace wall (the cells either side face the same wall),
    /// never at a corner or around a small block; along each stretch, only the spot that scores
    /// highest within <see cref="TerraceRampSpacing"/> cells either way gets one.
    /// </summary>
    private void AddTerraceRamps(List<Block> blocks, Rect2 chunk, HashSet<(int, int)> reserved)
    {
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int perChunk = (int)(Config.ChunkSize / Config.TerrainCellSize);

        for (int j = j0; j < j0 + perChunk; j++)
        for (int i = i0; i < i0 + perChunk; i++)
        {
            foreach (var (di, dj, rise) in RampDirections)
            {
                if (RampScore(i, j, di, dj, reserved) is not { } score) continue;

                // Beaten by a better spot along the same wall nearby? (Ties go to the lower position.)
                int pi = dj, pj = di; // across the climb, along the wall
                bool beaten = false;
                for (int step = -TerraceRampSpacing; step <= TerraceRampSpacing && !beaten; step++)
                {
                    if (step == 0) continue;
                    if (RampScore(i + pi * step, j + pj * step, di, dj, reserved) is { } other)
                    {
                        beaten = other > score || (other == score && step < 0);
                    }
                }

                if (beaten) continue;

                float level = Terrain.Cell(i, j).Top;
                var here = Terrain.CellRect(i, j);
                var back = Terrain.CellRect(i - di, j - dj);
                var run = new Rect2(MathF.Min(here.MinX, back.MinX), MathF.Min(here.MinZ, back.MinZ),
                    MathF.Max(here.MaxX, back.MaxX), MathF.Max(here.MaxZ, back.MaxZ));
                AddStairs(blocks, run, level, level + Config.TerraceStep, rise, BlockKind.Ramp, walls: true);
                break;
            }
        }
    }

    private const float StairRiser = 0.2f;
    private const float StairWallThickness = 0.25f;
    private const float StairWallHeight = 1f;

    /// <summary>
    /// A staircase from <paramref name="low"/> to <paramref name="high"/> over the axis-aligned
    /// <paramref name="run"/>, climbing toward <paramref name="climb"/>: about 20 cm risers, drawn
    /// as solid steps (<see cref="BlockKind.Stairs"/>), with solid side walls if asked.
    ///
    /// People walk on a smooth slope instead (a wedge of <paramref name="slopeKind"/>, solid but
    /// not drawn), since the player cannot climb steps. It is shifted half a tread toward the
    /// foot so it runs through the middle of every riser: the steps stand at most half a riser
    /// above or below it.
    /// </summary>
    private static void AddStairs(List<Block> blocks, Rect2 run, float low, float high, RampRise climb, BlockKind slopeKind, bool walls)
    {
        bool alongX = climb is RampRise.TowardPositiveX or RampRise.TowardNegativeX;
        float sign = climb is RampRise.TowardPositiveX or RampRise.TowardPositiveZ ? 1f : -1f;
        float length = alongX ? run.MaxX - run.MinX : run.MaxZ - run.MinZ;
        float foot = alongX ? (sign > 0f ? run.MinX : run.MaxX) : (sign > 0f ? run.MinZ : run.MaxZ);
        float acrossMin = alongX ? run.MinZ : run.MinX, acrossMax = alongX ? run.MaxZ : run.MaxX;

        int steps = Math.Max(1, (int)MathF.Round((high - low) / StairRiser));
        float tread = length / steps, riser = (high - low) / steps;

        // From a to b along the climb (0 at the foot), and c to d across it.
        Rect2 Span(float a, float b, float c, float d)
        {
            float p = foot + sign * a, q = foot + sign * b;
            return alongX
                ? new Rect2(MathF.Min(p, q), c, MathF.Max(p, q), d)
                : new Rect2(c, MathF.Min(p, q), d, MathF.Max(p, q));
        }

        blocks.Add(new Block(Aabb.FromRect(Span(-tread * 0.5f, length - tread * 0.5f, acrossMin, acrossMax), low, high), slopeKind, climb));

        float inset = walls ? StairWallThickness : 0f;
        for (int k = 0; k < steps; k++)
        {
            var step = Span(k * tread, (k + 1) * tread, acrossMin + inset, acrossMax - inset);
            blocks.Add(new Block(Aabb.FromRect(step, low, low + (k + 1) * riser), BlockKind.Stairs));
        }

        if (!walls) return;

        foreach (var (c, d) in new[] { (acrossMin, acrossMin + inset), (acrossMax - inset, acrossMax) })
        {
            var strip = Span(0f, length, c, d);
            blocks.Add(new Block(Aabb.FromRect(strip, low, low + StairWallHeight), BlockKind.StairWall));
            blocks.Add(new Block(Aabb.FromRect(strip, low + StairWallHeight, high + StairWallHeight), BlockKind.StairWall, climb));
        }
    }

    /// <summary>Terrace ramps along one wall are at least this many cells apart.</summary>
    private const int TerraceRampSpacing = 5;

    /// <summary>
    /// A random score if a ramp could climb from cell (i, j) in direction (di, dj): open ground
    /// at the foot of a straight terrace wall, with the cell behind free for the rest of the run,
    /// level open ground two cells deep at both the top and the foot (so the stairs never meet
    /// another wall or a building), and no highway pillar in the way. Null if not. Depends only
    /// on the cell and its surroundings, so neighboring columns agree.
    /// </summary>
    private ulong? RampScore(int i, int j, int di, int dj, HashSet<(int, int)> reserved)
    {
        float level = Terrain.Cell(i, j).Top;
        if (!FacesWall(i, j, di, dj, level)) return null;

        int pi = dj, pj = di;
        if (!FacesWall(i + pi, j + pj, di, dj, level) || !FacesWall(i - pi, j - pj, di, dj, level)) return null;
        if (!IsLotFree(i, j) || !IsLotFree(i + di, j + dj) || !IsLotFree(i - di, j - dj)) return null;
        // (The column's reserved cells reach well past it: far enough for neighbors compared along a wall.)
        if (reserved.Contains((i, j)) || reserved.Contains((i + di, j + dj)) || reserved.Contains((i - di, j - dj))) return null;

        // Somewhere to go at both ends: the cell past the top landing, and the cell before the foot.
        if (!ClearAt(i + 2 * di, j + 2 * dj, level + Config.TerraceStep) || !ClearAt(i - 2 * di, j - 2 * dj, level)) return null;

        // No pillar on the stairs, nor on the ground you walk up to them from or step off onto.
        var approach = Terrain.CellRect(i - 2 * di, j - 2 * dj);
        var landing = Terrain.CellRect(i + 2 * di, j + 2 * dj);
        var corridor = new Rect2(MathF.Min(approach.MinX, landing.MinX), MathF.Min(approach.MinZ, landing.MinZ),
            MathF.Max(approach.MaxX, landing.MaxX), MathF.Max(approach.MaxZ, landing.MaxZ));
        if (NearHighwayPillar(corridor)) return null;

        return Hash(WorldSeed, Salt.TerraceRamp, i, j, di * 3 + dj);

        // Level with the stairs' end (a paved verge may sit a little off a terrace), and free to walk onto.
        bool ClearAt(int ci, int cj, float height) =>
            MathF.Abs(Terrain.Cell(ci, cj).Top - height) < 0.6f && IsLotFree(ci, cj) && !reserved.Contains((ci, cj));
    }

    private const int MaxCachedPillarBlocks = 2_048;

    private readonly BoundedCache<(int, int), Vector2[]> _pillarSpots = new(MaxCachedPillarBlocks);

    /// <summary>
    /// Whether a highway pillar may stand within reach of <paramref name="area"/>. Counts every spot
    /// a pillar could go (under every other highway piece), whether or not one was built there.
    /// </summary>
    private bool NearHighwayPillar(Rect2 area)
    {
        const float Reach = 1.5f; // a pillar's half-width, turned any way
        var zone = area.Expand(Reach);
        var (b0x, b0z) = BlockOf(zone.MinX, zone.MinZ);
        var (b1x, b1z) = BlockOf(zone.MaxX, zone.MaxZ);
        for (int bz = b0z; bz <= b1z; bz++)
        for (int bx = b0x; bx <= b1x; bx++)
        {
            foreach (var spot in PillarSpotsIn(bx, bz))
            {
                if (zone.Contains(spot)) return true;
            }
        }

        return false;
    }

    /// <summary>Where highway pillars may stand in the chunk-sized block (bx, bz): the midpoint of every other piece of highway. Cached.</summary>
    private Vector2[] PillarSpotsIn(int bx, int bz)
    {
        if (_pillarSpots.TryGetValue((bx, bz), out var cached)) return cached;

        var rect = Config.ChunkRect(bx, bz);
        var spots = Roads.EdgesNear(rect, RoadClass.Highway)
            .SelectMany(e => e.Segments)
            .Where(s => s.Index % 2 == 0 && rect.Contains(s.Midpoint))
            .Select(s => s.Midpoint)
            .ToArray();
        return _pillarSpots.Set((bx, bz), spots);
    }

    /// <summary>
    /// Whether cell (i, j), at <paramref name="level"/>, sits at the foot of a terrace wall in
    /// direction (di, dj): the cell beyond is one terrace up, the cell behind is level with it,
    /// and none of the three is paved.
    /// </summary>
    private bool FacesWall(int i, int j, int di, int dj, float level)
    {
        var here = Terrain.Cell(i, j);
        var next = Terrain.Cell(i + di, j + dj);
        var behind = Terrain.Cell(i - di, j - dj);
        return !here.UnderRoad && !next.UnderRoad && !behind.UnderRoad
               && MathF.Abs(here.Top - level) < 0.01f
               && MathF.Abs(next.Top - (level + Config.TerraceStep)) < 0.01f
               && MathF.Abs(behind.Top - level) < 0.01f;
    }

    private static int FloorMod(int a, int b) => ((a % b) + b) % b;
}
