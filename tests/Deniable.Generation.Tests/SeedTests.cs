using System.Numerics;
using Deniable.Generation;

namespace Deniable.Generation.Tests;

public static class SeedTests
{
    [Test]
    public static void TextSeedsAreStableAndForgiving()
    {
        // Golden value: if this changes, every typed seed now makes a different city.
        Assert.True(WorldSeeds.FromText("RAINCITY") == WorldSeeds.FromText("raincity"), "seeds should ignore case");
        Assert.True(WorldSeeds.FromText("RAINCITY") == WorldSeeds.FromText(" rain-city! "), "seeds should ignore anything but letters and digits");
        Assert.True(WorldSeeds.FromText("RAINCITY") != WorldSeeds.FromText("RAINCITY2"), "different seeds should differ");
        Assert.True(WorldSeeds.Normalize("abcdefghijklmnopqrstuvwxyz") == "ABCDEFGHIJKLMNOP", "seeds are cut to 16 characters");
        Assert.True(WorldSeeds.FromText("") == DeterministicHash.Mix(0xCBF29CE484222325UL), "empty text hashes to the FNV offset basis, mixed");
    }

    [Test]
    public static void NewPlayersStartOnLevelGround()
    {
        foreach (string text in new[] { WorldSeeds.Default, "SPRAWL", "A1B2C3D4" })
        {
            var gen = new CityGenerator(WorldConfig.Default, WorldSeeds.FromText(text));
            var spawn = gen.FindSpawnPoint();
            float low = float.MaxValue, high = float.MinValue;
            for (int dz = -32; dz <= 32; dz += 8)
            for (int dx = -32; dx <= 32; dx += 8)
            {
                float h = gen.Heightfield.Height(spawn.X + dx, spawn.Z + dz);
                low = MathF.Min(low, h);
                high = MathF.Max(high, h);
            }

            Assert.True(high - low < 1f, $"seed {text}: the ground around the start rises {high - low:F1} m");
        }
    }
}
