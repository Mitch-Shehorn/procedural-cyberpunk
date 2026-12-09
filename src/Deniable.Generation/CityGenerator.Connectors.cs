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
    /// below a neighboring open cell sometimes gets a ramp climbing onto it, running back over
    /// the cell behind it too so the slope stays walkable (two cells of run per terrace step).
    /// </summary>
    private void AddTerraceRamps(List<Block> blocks, Rect2 chunk, HashSet<(int, int)> reserved)
    {
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int perChunk = (int)(Config.ChunkSize / Config.TerrainCellSize);

        for (int j = j0; j < j0 + perChunk; j++)
        for (int i = i0; i < i0 + perChunk; i++)
        {
            var cell = Terrain.Cell(i, j);
            if (cell.UnderRoad || reserved.Contains((i, j)) || !IsLotFree(i, j)) continue;
            if (!new Rng(Hash(WorldSeed, Salt.TerraceRamp, i, j)).Chance(0.75f)) continue;

            foreach (var (di, dj, rise) in RampDirections)
            {
                // The ramp runs over this cell and the one behind it (same level), up onto the next terrace.
                var next = Terrain.Cell(i + di, j + dj);
                var behind = Terrain.Cell(i - di, j - dj);
                if (next.UnderRoad || MathF.Abs(next.Top - (cell.Top + Config.TerraceStep)) > 0.01f) continue;
                if (behind.UnderRoad || MathF.Abs(behind.Top - cell.Top) > 0.01f) continue;
                if (!IsLotFree(i + di, j + dj) || !IsLotFree(i - di, j - dj)) continue;
                if (reserved.Contains((i + di, j + dj)) || reserved.Contains((i - di, j - dj))) continue;

                var here = Terrain.CellRect(i, j);
                var back = Terrain.CellRect(i - di, j - dj);
                var run = new Rect2(MathF.Min(here.MinX, back.MinX), MathF.Min(here.MinZ, back.MinZ),
                    MathF.Max(here.MaxX, back.MaxX), MathF.Max(here.MaxZ, back.MaxZ));
                blocks.Add(new Block(Aabb.FromRect(run, cell.Top, cell.Top + Config.TerraceStep), BlockKind.Ramp, rise));
                break;
            }
        }
    }
}
