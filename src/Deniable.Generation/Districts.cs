namespace Deniable.Generation;

public enum DistrictType
{
    /// <summary>The Slag: low, dense, deepest undercity.</summary>
    Slag,
    Residential,
    Market,
    Industrial,
    /// <summary>Corporate core: the tallest towers.</summary>
    CorpCore,
}

/// <summary>How a district shapes its buildings.</summary>
public readonly record struct DistrictProfile(
    float MinHeight,
    float MaxHeight,
    float TowerChance,
    float TowerMaxHeight,
    float MinLotSize)
{
    public static DistrictProfile For(DistrictType type) => type switch
    {
        DistrictType.Slag => new(8f, 40f, 0.03f, 72f, 10f),
        DistrictType.Residential => new(16f, 72f, 0.08f, 120f, 12f),
        DistrictType.Market => new(8f, 28f, 0.02f, 48f, 10f),
        DistrictType.Industrial => new(10f, 26f, 0.05f, 40f, 16f),
        DistrictType.CorpCore => new(48f, 160f, 0.35f, 240f, 18f),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}

/// <summary>
/// Macro layer: districts as jittered Voronoi cells on a coarse region grid.
/// Deterministic, and queryable at any point without generating neighbors.
/// </summary>
public sealed class DistrictMap
{
    private readonly WorldConfig _config;
    private readonly ulong _seed;

    public DistrictMap(WorldConfig config, ulong seed)
    {
        _config = config;
        _seed = seed;
    }

    public DistrictType GetDistrict(float x, float z)
    {
        float size = _config.DistrictRegionSize;
        int rx = (int)MathF.Floor(x / size);
        int rz = (int)MathF.Floor(z / size);

        float bestDistance = float.MaxValue;
        (int X, int Z) best = (rx, rz);

        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = rx + dx, cz = rz + dz;
                var rng = new Rng(DeterministicHash.Hash(_seed, DeterministicHash.Salt.DistrictPoint, cx, cz));
                float px = (cx + rng.NextFloat()) * size;
                float pz = (cz + rng.NextFloat()) * size;
                float distance = (px - x) * (px - x) + (pz - z) * (pz - z);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = (cx, cz);
                }
            }
        }

        return TypeOfRegion(best.X, best.Z);
    }

    private DistrictType TypeOfRegion(int rx, int rz)
    {
        var rng = new Rng(DeterministicHash.Hash(_seed, DeterministicHash.Salt.DistrictType, rx, rz));
        float roll = rng.NextFloat();
        return roll switch
        {
            < 0.35f => DistrictType.Slag,
            < 0.60f => DistrictType.Residential,
            < 0.75f => DistrictType.Market,
            < 0.90f => DistrictType.Industrial,
            _ => DistrictType.CorpCore,
        };
    }
}
