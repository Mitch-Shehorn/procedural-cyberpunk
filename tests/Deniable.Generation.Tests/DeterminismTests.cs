using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class DeterminismTests
{
    /// <summary>
    /// Golden value: if this changes, every existing seed produces a different city.
    /// Only update it on purpose, and treat it as a save-breaking change.
    /// </summary>
    [Test]
    public static void HashIsStableAcrossRuns()
    {
        Assert.Equal(0xE8597B73025F14D1UL, DeterministicHash.Hash(1234, 1, 2, 3), "DeterministicHash output changed");
    }

    [Test]
    public static void SameSeedGivesIdenticalColumns()
    {
        var a = new CityGenerator(WorldConfig.Default, 42);
        var b = new CityGenerator(WorldConfig.Default, 42);

        for (int cz = -3; cz <= 3; cz++)
        for (int cx = -3; cx <= 3; cx++)
        {
            var pa = a.PlanColumn(cx, cz);
            var pb = b.PlanColumn(cx, cz);
            Assert.True(pa.Blocks.SequenceEqual(pb.Blocks), $"column ({cx}, {cz}) differs between generators");
            Assert.Equal(pa.District, pb.District, $"district differs at ({cx}, {cz})");
        }
    }

    [Test]
    public static void GenerationOrderDoesNotMatter()
    {
        // Columns planned in opposite orders (so caches warm up differently) must still match.
        var forward = new CityGenerator(WorldConfig.Default, 77);
        var backward = new CityGenerator(WorldConfig.Default, 77);
        var coords = Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(z => (x, z))).ToList();

        var first = coords.ToDictionary(c => c, c => forward.PlanColumn(c.x, c.z));
        coords.Reverse();
        foreach (var c in coords)
        {
            Assert.True(first[c].Blocks.SequenceEqual(backward.PlanColumn(c.x, c.z).Blocks), $"column {c} depends on generation order");
        }
    }

    [Test]
    public static void DifferentSeedsGiveDifferentCities()
    {
        var a = new CityGenerator(WorldConfig.Default, 1);
        var b = new CityGenerator(WorldConfig.Default, 2);
        bool anyDifference = false;

        for (int cx = 0; cx < 8 && !anyDifference; cx++)
        {
            anyDifference = !a.PlanColumn(cx, 0).Blocks.SequenceEqual(b.PlanColumn(cx, 0).Blocks);
        }

        Assert.True(anyDifference, "seeds 1 and 2 generated identical columns");
    }

    [Test]
    public static void CacheDoesNotChangeResults()
    {
        // One generator plans the column cold; the other has filled its caches (columns, streets,
        // lot blocks, lot verdicts, entrance regions) elsewhere and around it first.
        var cold = new CityGenerator(WorldConfig.Default, 7).PlanColumn(5, -2).Blocks;

        var warm = new CityGenerator(WorldConfig.Default, 7);
        for (int i = 0; i < 40; i++) warm.PlanColumn(400 + i, -3);
        for (int cz = -4; cz <= 0; cz++)
        for (int cx = 3; cx <= 7; cx++)
        {
            if ((cx, cz) != (5, -2)) warm.PlanColumn(cx, cz);
        }

        Assert.True(cold.SequenceEqual(warm.PlanColumn(5, -2).Blocks), "a column differs depending on what was cached before it");
    }

    [Test]
    public static void BoundedCacheKeepsWhatWasUsedRecently()
    {
        var cache = new BoundedCache<int, int>(capacity: 8); // two generations of 4
        for (int k = 0; k < 4; k++) cache.Set(k, k * 10);

        // Touch 0 so it stays, then add enough to retire the first generation twice over.
        for (int k = 4; k < 8; k++) cache.Set(k, k * 10);
        Assert.True(cache.TryGetValue(0, out int zero) && zero == 0, "a recently used entry was dropped");
        for (int k = 8; k < 11; k++) cache.Set(k, k * 10);

        Assert.True(cache.TryGetValue(0, out _), "an entry used in the previous generation was dropped");
        Assert.True(!cache.TryGetValue(1, out _), "an entry nobody used should age out");
        Assert.True(cache.Count <= 8, $"cache holds {cache.Count} entries, more than its capacity");
    }
}
