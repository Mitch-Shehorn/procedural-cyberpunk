using System.Numerics;

namespace Deniable.Generation;

/// <summary>
/// Builds the city one chunk column at a time, connections first:
///   1. Infrastructure: the ground, streets and highways (CityGenerator.Infrastructure.cs, Ground.cs)
///   2. Massing: lots along every street frontage, one building per surviving lot (CityGenerator.Lots.cs),
///      or parking: surface lots and walkable garages (CityGenerator.Parking.cs),
///      or a place to find: plazas, market halls, yards, construction sites, shrines, courtyards (CityGenerator.Places.cs)
///   3. Connectors: catwalks (CityGenerator.Connectors.cs) and undercity entrances (Entrances.cs)
///   4. Module fill (not yet): swap boxes for modular-kit pieces
///   5. Dressing (not yet): props, signs, lights
///   6. Validation (not yet): pathfind street to roof to tunnel and patch dead ends
///
/// Every decision comes from the world seed plus coordinates. Where a choice depends on
/// things near a chunk border (two lots competing for the same ground), the answer is
/// worked out from inputs that depend only on the competitors themselves and shared
/// through caches, so every column that asks gets the same answer without ever reading
/// another column's output.
///
/// Not thread-safe because of its caches: generate from one thread, or give each worker
/// thread its own CityGenerator (they produce identical output).
/// </summary>
public sealed partial class CityGenerator
{
    private const int MaxCachedColumns = 1_024;

    /// <summary>How far around a chunk to fetch roads: enough for pillars and pads near its edges.</summary>
    private const float RoadQueryMargin = 16f;

    private readonly BoundedCache<(int, int), ColumnPlan> _columnCache = new(MaxCachedColumns);

    public CityGenerator(WorldConfig config, ulong worldSeed)
    {
        Config = config;
        WorldSeed = worldSeed;
        Districts = new DistrictMap(config, worldSeed);
        Heightfield = new Heightfield(config, worldSeed);
        Roads = new RoadNetwork(config, worldSeed, Districts, Heightfield);
        Roads.LocalBlocked = LandmarkBlocksStreet;
        Terrain = new TerrainMap(config, Heightfield, Roads);
        _groundCoverSeed = DeterministicHash.Hash(worldSeed, DeterministicHash.Salt.GroundCover);
    }

    private readonly ulong _groundCoverSeed;

    // The last noise squares the ground cover used (see Noise.LatticeCache): a chunk's points share them.
    private Noise.LatticeCache _coverPatchCell, _coverDetailCell;

    public WorldConfig Config { get; }

    public ulong WorldSeed { get; }

    public DistrictMap Districts { get; }

    public RoadNetwork Roads { get; }

    public Heightfield Heightfield { get; }

    public TerrainMap Terrain { get; }

    /// <summary>One band of one chunk: the column plan clipped to the band's heights.</summary>
    public ChunkData BuildChunk(ChunkCoord coord)
    {
        var plan = PlanColumn(coord.X, coord.Z);
        float bottom = Config.BandBottom(coord.Y);
        float top = Config.BandTop(coord.Y);
        var blocks = new List<Block>();

        foreach (var block in plan.Blocks)
        {
            if (block.Rise != RampRise.None)
            {
                // Sloped shapes are never cut; each belongs to the band holding its base.
                if (block.Bounds.Min.Y >= bottom && block.Bounds.Min.Y < top) blocks.Add(block);
                continue;
            }

            if (block.Bounds.Max.Y <= bottom || block.Bounds.Min.Y >= top) continue;
            if (block.Bounds.ClipY(bottom, top) is { } clipped) blocks.Add(block with { Bounds = clipped });
        }

        return new ChunkData { Coord = coord, District = plan.District, Blocks = blocks, Ground = GroundInBand(plan.Ground, coord.Y) };
    }

    /// <summary>
    /// The ground triangles belonging to one band: each goes to the band holding its lowest point,
    /// but never below band 0, so the lowlands (just under y = 0) load with the streets on them.
    /// </summary>
    private GroundMesh GroundInBand(GroundMesh ground, int band)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var covers = new List<GroundCover>();
        for (int k = 0; k < ground.Positions.Length; k += 3)
        {
            float low = MathF.Min(ground.Positions[k].Y, MathF.Min(ground.Positions[k + 1].Y, ground.Positions[k + 2].Y));
            int home = Math.Clamp((int)MathF.Floor(MathF.Max(low, 0f) / Config.BandHeight), Math.Max(0, Config.MinBand), Config.MaxBand);
            if (home != band) continue;

            for (int v = 0; v < 3; v++)
            {
                positions.Add(ground.Positions[k + v]);
                normals.Add(ground.Normals[k + v]);
                covers.Add(ground.Covers[k + v]);
            }
        }

        return positions.Count == 0 ? GroundMesh.Empty : new GroundMesh(positions.ToArray(), normals.ToArray(), covers.ToArray());
    }

    /// <summary>The full plan for the column at chunk (cx, cz). Cached.</summary>
    public ColumnPlan PlanColumn(int cx, int cz)
    {
        if (_columnCache.TryGetValue((cx, cz), out var cached)) return cached;
        return _columnCache.Set((cx, cz), GenerateColumn(cx, cz));
    }

    /// <summary>
    /// A point on a street, clear of buildings and pillars, on level ground within 1.5 km of the
    /// origin, so a new player starts somewhere easy to find their feet: dead flat if possible,
    /// downtown if possible, and nearer the origin otherwise.
    /// </summary>
    public Vector3 FindSpawnPoint()
    {
        var target = Vector2.Zero;
        (float Relief, int District, float Distance) best = (float.MaxValue, int.MaxValue, float.MaxValue);
        for (int z = -1536; z <= 1536; z += 128)
        for (int x = -1536; x <= 1536; x += 128)
        {
            float low = float.MaxValue, high = float.MinValue;
            for (int dz = -96; dz <= 96; dz += 48)
            for (int dx = -96; dx <= 96; dx += 48)
            {
                float h = Heightfield.Height(x + dx, z + dz);
                low = MathF.Min(low, h);
                high = MathF.Max(high, h);
            }

            var score = (high - low, SpawnDistrictRank(Districts.GetDistrict(x, z)), MathF.Sqrt((float)x * x + (float)z * z));
            if (score.CompareTo(best) < 0)
            {
                best = score;
                target = new Vector2(x, z);
            }
        }

        var area = Rect2.Around(target, target, 96f);
        var segment = Roads.EdgesNear(area, RoadClass.Local)
            .Concat(Roads.EdgesNear(area, RoadClass.Arterial))
            .SelectMany(e => e.Segments)
            .OrderBy(s => Vector2.DistanceSquared(s.Midpoint, target))
            .First();
        return new Vector3(segment.Midpoint.X, (segment.YA + segment.YB) * 0.5f + 1f, segment.Midpoint.Y);
    }

    /// <summary>Where a new player would rather start: downtown first, the Slag last.</summary>
    private static int SpawnDistrictRank(DistrictType district) => district switch
    {
        DistrictType.CorpCore => 0,
        DistrictType.Market => 1,
        DistrictType.Residential => 2,
        DistrictType.Industrial => 3,
        _ => 4,
    };

    private ColumnPlan GenerateColumn(int cx, int cz)
    {
        var chunk = Config.ChunkRect(cx, cz);
        var nearby = chunk.Expand(RoadQueryMargin);

        var streets = Roads.EdgesNear(nearby, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(nearby, RoadClass.Arterial));
        var highways = Roads.EdgesNear(nearby, RoadClass.Highway);

        var blocks = new List<Block>();

        // Undercity entrances near this chunk: their pits are dug into the ground, and nothing else may use their cells.
        // (32 m out: an entrance reserves cells up to about 24 m from its anchor.)
        var entrances = EntrancesNear(chunk.Expand(32f));
        var reserved = entrances.SelectMany(e => e.ReservedCells()).ToHashSet();

        // 1. Infrastructure: the ground (with what is dug into it cut out), then the roads on it
        var canals = Roads.CanalsNear(nearby);
        var ground = BuildGround(cx, cz, entrances, canals);
        var ownedRoads = new List<RoadSegment>();
        AddStreets(blocks, ownedRoads, chunk, streets);
        ThinStreetsOverCanals(blocks, canals);
        AddHighways(blocks, ownedRoads, chunk, highways, streets, reserved);
        AddCanals(blocks, chunk, canals, streets);

        // 2. Massing
        var parking = new List<ParkingSite>();
        var places = new List<PlaceSite>();
        var buildings = PlaceBuildings(cx, cz, parking, places);
        foreach (var building in buildings) AddBuilding(blocks, building);

        AddParking(blocks, parking);
        foreach (var place in places) AddPlace(blocks, place);
        var megastructures = MegastructuresNear(chunk);
        AddMegastructures(blocks, chunk, megastructures);

        // 3. Connectors: catwalks between buildings (never through a garage, over a place or into a megastructure), undercity entrances
        AddCatwalks(blocks, buildings, parking, places, megastructures);
        AddEntrances(blocks, chunk, entrances);

        var center = chunk.Center;
        return new ColumnPlan
        {
            ChunkX = cx,
            ChunkZ = cz,
            District = Districts.GetDistrict(center.X, center.Y),
            Roads = ownedRoads,
            Buildings = buildings,
            Parking = parking,
            Places = places,
            Megastructures = megastructures,
            Entrances = entrances.Where(e => chunk.Contains(Terrain.CellRect(e.Cell.I, e.Cell.J).Center)).ToList(),
            Blocks = blocks,
            Ground = ground,
        };
    }

    private static float Snap(float value, float step) => MathF.Round(value / step) * step;
}
