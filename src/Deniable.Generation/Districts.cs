namespace Deniable.Generation;

public enum DistrictType
{
    /// <summary>The Slag: low, dense, tangled streets.</summary>
    Slag,
    Residential,
    Market,
    Industrial,
    /// <summary>Corporate core: rough grids and the tallest towers.</summary>
    CorpCore,
}

/// <summary>How a district shapes its streets and buildings.</summary>
public readonly record struct DistrictProfile
{
    // Buildings
    public required float MinHeight { get; init; }
    public required float MaxHeight { get; init; }
    public required float TowerChance { get; init; }
    public required float TowerMaxHeight { get; init; }

    // Streets: how far the local lattice is bent and broken here
    public required float StreetWidth { get; init; }
    /// <summary>How far intersections wander from the grid, as a fraction of the lattice cell.</summary>
    public required float NodeJitter { get; init; }
    /// <summary>Chance a street between two intersections is missing (T-junctions, dead ends, big blocks).</summary>
    public required float EdgeDropChance { get; init; }
    /// <summary>Chance a lattice cell gets a diagonal street (triangles and wedges).</summary>
    public required float DiagonalChance { get; init; }
    /// <summary>How much streets bow between intersections, as a fraction of their length.</summary>
    public required float Curvature { get; init; }

    // Lots facing the street
    public required float LotWidthMin { get; init; }
    public required float LotWidthMax { get; init; }
    public required float LotDepthMin { get; init; }
    public required float LotDepthMax { get; init; }

    // Parking
    /// <summary>Chance an arterial-frontage slot is laid out as a garage lot (a third of that on side streets, none behind).</summary>
    public required float GarageChance { get; init; }
    /// <summary>Chance any lot is a surface parking lot.</summary>
    public required float ParkingLotChance { get; init; }
    public required int GarageLevelsMin { get; init; }
    public required int GarageLevelsMax { get; init; }

    // Places to find (see CityGenerator.Places.cs)
    /// <summary>Chance an arterial-frontage slot is laid out big, for a place (two thirds of that on side streets, none behind).</summary>
    public required float PlaceChance { get; init; }
    public required float PlaceWidthMin { get; init; }
    public required float PlaceWidthMax { get; init; }
    public required float PlaceDepthMin { get; init; }
    public required float PlaceDepthMax { get; init; }

    public static DistrictProfile For(DistrictType type) => type switch
    {
        DistrictType.Slag => new()
        {
            MinHeight = 8f, MaxHeight = 40f, TowerChance = 0.03f, TowerMaxHeight = 72f,
            StreetWidth = 7f, NodeJitter = 0.32f, EdgeDropChance = 0.22f, DiagonalChance = 0.2f, Curvature = 0.3f,
            LotWidthMin = 8f, LotWidthMax = 14f, LotDepthMin = 10f, LotDepthMax = 18f,
            GarageChance = 0.02f, ParkingLotChance = 0.015f, GarageLevelsMin = 2, GarageLevelsMax = 3,
            PlaceChance = 0.05f, PlaceWidthMin = 24f, PlaceWidthMax = 32f, PlaceDepthMin = 20f, PlaceDepthMax = 26f,
        },
        DistrictType.Residential => new()
        {
            MinHeight = 16f, MaxHeight = 72f, TowerChance = 0.08f, TowerMaxHeight = 120f,
            StreetWidth = 11f, NodeJitter = 0.18f, EdgeDropChance = 0.1f, DiagonalChance = 0.08f, Curvature = 0.12f,
            LotWidthMin = 12f, LotWidthMax = 20f, LotDepthMin = 14f, LotDepthMax = 22f,
            GarageChance = 0.2f, ParkingLotChance = 0.02f, GarageLevelsMin = 3, GarageLevelsMax = 4,
            PlaceChance = 0.07f, PlaceWidthMin = 26f, PlaceWidthMax = 34f, PlaceDepthMin = 22f, PlaceDepthMax = 28f,
        },
        DistrictType.Market => new()
        {
            MinHeight = 8f, MaxHeight = 28f, TowerChance = 0.02f, TowerMaxHeight = 48f,
            StreetWidth = 6f, NodeJitter = 0.24f, EdgeDropChance = 0.15f, DiagonalChance = 0.12f, Curvature = 0.18f,
            LotWidthMin = 8f, LotWidthMax = 14f, LotDepthMin = 10f, LotDepthMax = 16f,
            GarageChance = 0.04f, ParkingLotChance = 0.03f, GarageLevelsMin = 2, GarageLevelsMax = 3,
            PlaceChance = 0.08f, PlaceWidthMin = 24f, PlaceWidthMax = 32f, PlaceDepthMin = 18f, PlaceDepthMax = 24f,
        },
        DistrictType.Industrial => new()
        {
            MinHeight = 10f, MaxHeight = 26f, TowerChance = 0.05f, TowerMaxHeight = 40f,
            // Warehouse country: big lots, deep enough to meet back to back across a block, and some superblocks.
            StreetWidth = 13f, NodeJitter = 0.12f, EdgeDropChance = 0.2f, DiagonalChance = 0.04f, Curvature = 0.06f,
            LotWidthMin = 30f, LotWidthMax = 56f, LotDepthMin = 22f, LotDepthMax = 26f,
            GarageChance = 0.15f, ParkingLotChance = 0.15f, GarageLevelsMin = 2, GarageLevelsMax = 3,
            PlaceChance = 0.15f, PlaceWidthMin = 40f, PlaceWidthMax = 56f, PlaceDepthMin = 30f, PlaceDepthMax = 38f,
        },
        DistrictType.CorpCore => new()
        {
            MinHeight = 48f, MaxHeight = 160f, TowerChance = 0.35f, TowerMaxHeight = 240f,
            StreetWidth = 14f, NodeJitter = 0.06f, EdgeDropChance = 0.05f, DiagonalChance = 0.02f, Curvature = 0.02f,
            LotWidthMin = 18f, LotWidthMax = 28f, LotDepthMin = 18f, LotDepthMax = 26f,
            GarageChance = 0.45f, ParkingLotChance = 0.02f, GarageLevelsMin = 4, GarageLevelsMax = 6,
            PlaceChance = 0.08f, PlaceWidthMin = 30f, PlaceWidthMax = 40f, PlaceDepthMin = 26f, PlaceDepthMax = 34f,
        },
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

        // Lookups come in runs from the same region (a chunk's ground points, its lots): keep the
        // 3x3 regions around the last one (their seed points and types) instead of hashing again.
        if (!_hasNeighborhood || _neighborhood != (rx, rz))
        {
            int k = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++, k++)
            {
                int cx = rx + dx, cz = rz + dz;
                var rng = new Rng(DeterministicHash.Hash(_seed, DeterministicHash.Salt.DistrictPoint, cx, cz));
                _pointX[k] = (cx + rng.NextFloat()) * size;
                _pointZ[k] = (cz + rng.NextFloat()) * size;
                _types[k] = TypeOfRegion(cx, cz);
            }

            _neighborhood = (rx, rz);
            _hasNeighborhood = true;
        }

        float bestDistance = float.MaxValue;
        int best = 4;
        for (int k = 0; k < 9; k++)
        {
            float distance = (_pointX[k] - x) * (_pointX[k] - x) + (_pointZ[k] - z) * (_pointZ[k] - z);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = k;
            }
        }

        return _types[best];
    }

    // The last 3x3 neighborhood of regions looked up (see GetDistrict). Not thread-safe, like the generator.
    private bool _hasNeighborhood;
    private (int, int) _neighborhood;
    private readonly float[] _pointX = new float[9], _pointZ = new float[9];
    private readonly DistrictType[] _types = new DistrictType[9];

    public DistrictProfile GetProfile(float x, float z) => DistrictProfile.For(GetDistrict(x, z));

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
