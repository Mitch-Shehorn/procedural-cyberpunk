using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

/// <summary>Looks up the height of a ground mesh at a point (the highest triangle over it, if any).</summary>
internal sealed class GroundProbe
{
    private readonly Vector3[] _p;
    private readonly Dictionary<(int, int), List<int>> _buckets = new();

    public GroundProbe(params GroundMesh[] meshes)
    {
        _p = meshes.SelectMany(m => m.Positions).ToArray();
        for (int k = 0; k < _p.Length; k += 3)
        {
            float minX = MathF.Min(_p[k].X, MathF.Min(_p[k + 1].X, _p[k + 2].X)), maxX = MathF.Max(_p[k].X, MathF.Max(_p[k + 1].X, _p[k + 2].X));
            float minZ = MathF.Min(_p[k].Z, MathF.Min(_p[k + 1].Z, _p[k + 2].Z)), maxZ = MathF.Max(_p[k].Z, MathF.Max(_p[k + 1].Z, _p[k + 2].Z));
            for (int z = (int)MathF.Floor(minZ / 2f); z <= (int)MathF.Floor(maxZ / 2f); z++)
            for (int x = (int)MathF.Floor(minX / 2f); x <= (int)MathF.Floor(maxX / 2f); x++)
            {
                if (!_buckets.TryGetValue((x, z), out var list)) _buckets[(x, z)] = list = new List<int>();
                list.Add(k);
            }
        }
    }

    public float? HeightAt(Vector2 q)
    {
        if (!_buckets.TryGetValue(((int)MathF.Floor(q.X / 2f), (int)MathF.Floor(q.Y / 2f)), out var list)) return null;
        float? best = null;
        foreach (int k in list)
        {
            Vector2 a = new(_p[k].X, _p[k].Z), b = new(_p[k + 1].X, _p[k + 1].Z), c = new(_p[k + 2].X, _p[k + 2].Z);
            float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (MathF.Abs(det) < 1e-9f) continue;
            float wb = ((q.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (q.Y - a.Y)) / det;
            float wc = ((b.X - a.X) * (q.Y - a.Y) - (q.X - a.X) * (b.Y - a.Y)) / det;
            float wa = 1f - wb - wc;
            if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f) continue;
            float h = wa * _p[k].Y + wb * _p[k + 1].Y + wc * _p[k + 2].Y;
            if (best is null || h > best) best = h;
        }

        return best;
    }
}

public static class EntranceTests
{
    private static readonly WorldConfig Config = WorldConfig.Default;

    private static List<(ColumnPlan Plan, Entrance Entrance)> EntrancesIn(CityGenerator gen, int cx, int cz, int radius) =>
        Enumerable.Range(cx - radius, 2 * radius + 1)
            .SelectMany(x => Enumerable.Range(cz - radius, 2 * radius + 1).Select(z => gen.PlanColumn(x, z)))
            .SelectMany(p => p.Entrances.Select(e => (p, e)))
            .ToList();

    [Test]
    public static void EntrancesShowUpAcrossTheCity()
    {
        var flat = EntrancesIn(new CityGenerator(Config, 2026), 0, 0, 10);
        Assert.True(flat.Count >= 10, $"only {flat.Count} entrances in 21x21 chunks");

        var hilly = EntrancesIn(new CityGenerator(Config, 1337), -6, 6, 10);
        Assert.True(hilly.Count >= 5, $"only {hilly.Count} entrances around the hilly spawn");
    }

    [Test]
    public static void EachEntranceGetsExactlyOneDoor()
    {
        var gen = new CityGenerator(Config, 2026);
        int doors = 0, entrances = 0;
        for (int cz = -6; cz <= 6; cz++)
        for (int cx = -6; cx <= 6; cx++)
        {
            var plan = gen.PlanColumn(cx, cz);
            doors += plan.Blocks.Count(b => b.Kind == BlockKind.EntranceDoor);
            entrances += plan.Entrances.Count;
        }

        Assert.True(entrances > 0, "no entrances in the sample");
        Assert.Equal(entrances, doors, "doors and entrances do not match one to one");
    }

    [Test]
    public static void StairwellPitsAreDugByEveryChunkTheyReach()
    {
        // Every column the pit reaches leaves its ground out there; the owner lays the pit floor.
        var gen = new CityGenerator(Config, 2026);
        int pits = 0;
        foreach (var (plan, e) in EntrancesIn(gen, 0, 0, 8))
        {
            pits++;
            foreach (var (i, j) in e.PitCells())
            {
                var rect = gen.Terrain.CellRect(i, j);
                foreach (var p in new[] { rect.Center, new Vector2(rect.MinX + 0.2f, rect.MinZ + 0.2f), new Vector2(rect.MaxX - 0.2f, rect.MaxZ - 0.2f) })
                {
                    var owner = ChunkCoord.FromWorld(p.X, 0f, p.Y, Config);
                    Assert.True(new GroundProbe(gen.PlanColumn(owner.X, owner.Z).Ground).HeightAt(p) is null,
                        $"ground left in the pit at {p}");
                }

                var floor = plan.Blocks.Where(b => b.Kind == BlockKind.Ground && b.Footprint.Contains(rect.Center)).ToList();
                Assert.Equal(1, floor.Count, $"pit cell ({i}, {j}) has {floor.Count} floors");
                Assert.True(MathF.Abs(floor[0].Bounds.Max.Y - e.FloorY) < 1e-3f, $"pit cell ({i}, {j}) floor is at {floor[0].Bounds.Max.Y}, not {e.FloorY}");
            }
        }

        Assert.True(pits > 0, "no stairwells in the sample");
    }

    [Test]
    public static void NothingIsBuiltInsideAnEntrance()
    {
        var gen = new CityGenerator(Config, 2026);
        var entrances = EntrancesIn(gen, 0, 0, 8).Select(p => p.Entrance).ToList();
        var blockers = new List<Block>();
        for (int cz = -9; cz <= 9; cz++)
        for (int cx = -9; cx <= 9; cx++)
        {
            // (A pit's own wall rings it outside its cells, so any wall inside them is someone else's.)
            blockers.AddRange(gen.PlanColumn(cx, cz).Blocks.Where(b => b.Kind is BlockKind.Building or BlockKind.HighwayPillar
                or BlockKind.GarageDeck or BlockKind.ParkingLot or BlockKind.RetainingWall));
        }

        foreach (var e in entrances)
        {
            foreach (var (i, j) in e.PitCells())
            {
                var box = new Obb2(gen.Terrain.CellRect(i, j).Center, new Vector2(Config.TerrainCellSize * 0.5f - 0.1f), 0f);
                var hit = blockers.FirstOrDefault(b => b.Footprint.Overlaps(box));
                Assert.True(hit == default, $"a {hit.Kind} stands in the {e.Kind} at cell ({i}, {j})");
            }
        }
    }

    [Test]
    public static void StairsRunFromStreetLevelDownToTheDoor()
    {
        var gen = new CityGenerator(Config, 2026);
        int checkedStairs = 0;
        foreach (var (plan, e) in EntrancesIn(gen, 0, 0, 8))
        {
            var top = gen.Terrain.CellRect(e.Cell.I, e.Cell.J).Center;
            var stairs = plan.Blocks.Single(b => b.Kind == BlockKind.EntranceStairs && b.Footprint.Contains(top));
            Assert.True(MathF.Abs(stairs.Bounds.Max.Y - e.GroundY) < 1e-3f && MathF.Abs(stairs.Bounds.Min.Y - e.FloorY) < 1e-3f,
                "stairs do not run from the ground to the pit floor");

            // The stairs open onto the street side, level with the ground there.
            var before = e.Step(-1);
            Assert.True(gen.Terrain.IsPaved(before.I, before.J), "stairwell does not open toward a street");
            var face = (gen.Terrain.CellRect(before.I, before.J).Center + gen.Terrain.CellRect(e.Cell.I, e.Cell.J).Center) * 0.5f;
            float groundThere = gen.Terrain.SurfaceAt(face);
            Assert.True(e.GroundY >= groundThere - 1e-3f && e.GroundY - groundThere < 0.2f, $"stairs start {e.GroundY - groundThere:F2} m off the ground beside them");
            checkedStairs++;
        }

        Assert.True(checkedStairs > 0, "no stairwells in the sample");
    }

}
