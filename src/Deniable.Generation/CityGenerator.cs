using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// Builds the city one chunk column at a time, connections first:
///   1. Infrastructure skeleton: edge roads, sidewalks, tunnels, highways, tunnel access ramps
///   2. Building massing: lots split from the block, one box per lot, height from the district
///   3. Connectors: catwalks between nearby buildings
///   4. Module fill (not yet): swap boxes for modular-kit pieces
///   5. Dressing (not yet): props, signs, lights
///   6. Validation (not yet): pathfind street to roof to tunnel and patch dead ends
///
/// Every decision comes from the world seed plus the column coordinates, so any
/// machine generates the same column with no knowledge of its neighbors.
///
/// Not thread-safe because of the column cache: generate from one thread, or give
/// each worker thread its own CityGenerator (they produce identical output).
/// </summary>
public sealed class CityGenerator
{
    private const int MaxCachedColumns = 512;

    private readonly Dictionary<(int, int), ColumnPlan> _columnCache = new();

    public CityGenerator(WorldConfig config, ulong worldSeed)
    {
        Config = config;
        WorldSeed = worldSeed;
        Districts = new DistrictMap(config, worldSeed);
    }

    public WorldConfig Config { get; }

    public ulong WorldSeed { get; }

    public DistrictMap Districts { get; }

    /// <summary>One band of one chunk: the column plan clipped to the band's heights.</summary>
    public ChunkData BuildChunk(ChunkCoord coord)
    {
        var plan = PlanColumn(coord.X, coord.Z);
        float bottom = Config.BandBottom(coord.Y);
        float top = Config.BandTop(coord.Y);
        var blocks = new List<Block>();

        foreach (var block in plan.Blocks)
        {
            if (block.Kind == BlockKind.Ramp)
            {
                // Ramps are wedges and are never cut; each belongs to the band holding its base.
                if (block.Bounds.Min.Y >= bottom && block.Bounds.Min.Y < top) blocks.Add(block);
                continue;
            }

            if (block.Bounds.ClipY(bottom, top) is { } clipped)
            {
                blocks.Add(block with { Bounds = clipped });
            }
        }

        return new ChunkData { Coord = coord, District = plan.District, Blocks = blocks };
    }

    /// <summary>The full plan for the column at chunk (cx, cz). Cached.</summary>
    public ColumnPlan PlanColumn(int cx, int cz)
    {
        if (_columnCache.TryGetValue((cx, cz), out var cached)) return cached;

        var plan = GenerateColumn(cx, cz);
        if (_columnCache.Count >= MaxCachedColumns) _columnCache.Clear();
        _columnCache[(cx, cz)] = plan;
        return plan;
    }

    private ColumnPlan GenerateColumn(int cx, int cz)
    {
        float size = Config.ChunkSize;
        float originX = cx * size;
        float originZ = cz * size;
        var district = Districts.GetDistrict(originX + size / 2f, originZ + size / 2f);
        var profile = DistrictProfile.For(district);
        var blocks = new List<Block>();

        // 1. Infrastructure skeleton
        bool tunnelAccess = new Rng(Hash(WorldSeed, Salt.TunnelAccess, cx, cz)).Chance(Config.TunnelAccessChance);
        AddStreetLevel(blocks, originX, originZ, tunnelAccess);
        AddUndercity(blocks, originX, originZ, tunnelAccess);
        AddHighways(blocks, cz, originX, originZ);

        // 2. Building massing
        var lots = SplitLots(cx, cz, originX, originZ, profile);
        var buildings = MassBuildings(cx, cz, lots, profile);
        foreach (var building in buildings)
        {
            blocks.Add(new Block(Aabb.FromRect(building.Footprint, 0f, building.Height), BlockKind.Building));
        }

        // 3. Connectors
        AddCatwalks(blocks, cx, cz, buildings);

        return new ColumnPlan
        {
            ChunkX = cx,
            ChunkZ = cz,
            District = district,
            HasTunnelAccess = tunnelAccess,
            Lots = lots,
            Buildings = buildings,
            Blocks = blocks,
        };
    }

    // ---- 1. Infrastructure ------------------------------------------------

    /// <summary>Opening in the west edge road where a ramp drops into the tunnel (local coordinates).</summary>
    private Rect2 TunnelAccessHole => new(0f, 20f, TunnelHalfWidth, 40f);

    /// <summary>Each chunk owns half of every tunnel running under its edge roads.</summary>
    private float TunnelHalfWidth => Config.EdgeRoadWidth - 2f;

    private const float SlabThickness = 0.5f;

    private void AddStreetLevel(List<Block> blocks, float ox, float oz, bool tunnelAccess)
    {
        float s = Config.ChunkSize;
        float r = Config.EdgeRoadWidth;
        float m = Config.LotMargin;

        var roads = new[]
        {
            new Rect2(0f, 0f, s, r),         // south
            new Rect2(0f, s - r, s, s),      // north
            new Rect2(0f, r, r, s - r),      // west
            new Rect2(s - r, r, s, s - r),   // east
        };

        foreach (var road in roads)
        {
            var pieces = tunnelAccess ? road.Subtract(TunnelAccessHole) : new[] { road };
            foreach (var piece in pieces)
            {
                blocks.Add(new Block(Aabb.FromRect(piece.Offset(ox, oz), -SlabThickness, 0f), BlockKind.Road));
            }
        }

        var sidewalks = new[]
        {
            new Rect2(r, r, s - r, m),
            new Rect2(r, s - m, s - r, s - r),
            new Rect2(r, m, m, s - m),
            new Rect2(s - m, m, s - r, s - m),
            new Rect2(m, m, s - m, s - m), // lot ground: alleys and plazas between buildings
        };

        foreach (var walk in sidewalks)
        {
            blocks.Add(new Block(Aabb.FromRect(walk.Offset(ox, oz), -SlabThickness, 0f), BlockKind.Sidewalk));
        }
    }

    private void AddUndercity(List<Block> blocks, float ox, float oz, bool tunnelAccess)
    {
        float s = Config.ChunkSize;
        float t = TunnelHalfWidth;
        float floorY = Config.TunnelFloorY;

        // Solid ground under the lots; the tunnels run in the ring around it.
        blocks.Add(new Block(
            Aabb.FromRect(new Rect2(t, t, s - t, s - t).Offset(ox, oz), floorY - 1f, -SlabThickness),
            BlockKind.Earth));

        var corridors = new[]
        {
            new Rect2(0f, 0f, s, t),
            new Rect2(0f, s - t, s, s),
            new Rect2(0f, t, t, s - t),
            new Rect2(s - t, t, s, s - t),
        };

        foreach (var corridor in corridors)
        {
            blocks.Add(new Block(Aabb.FromRect(corridor.Offset(ox, oz), floorY - 1f, floorY), BlockKind.TunnelFloor));
        }

        if (tunnelAccess)
        {
            // Wedge from street level at the hole's south end down to the tunnel floor at its north end.
            blocks.Add(new Block(
                Aabb.FromRect(TunnelAccessHole.Offset(ox, oz), floorY, 0f),
                BlockKind.Ramp,
                RampRise.TowardNegativeZ));
        }
    }

    private void AddHighways(List<Block> blocks, int cz, float ox, float oz)
    {
        float s = Config.ChunkSize;
        float r = Config.EdgeRoadWidth;
        int n = Config.HighwayEveryNChunks;
        float deck = Config.HighwayDeckHeight;

        // A highway follows the Z boundary between chunk rows; each side contributes half the deck.
        if (Mod(cz, n) == 0) AddHighwayHalf(blocks, ox, oz, 0f, r);
        if (Mod(cz + 1, n) == 0) AddHighwayHalf(blocks, ox, oz, s - r, s);

        void AddHighwayHalf(List<Block> list, float x0, float z0, float minZ, float maxZ)
        {
            list.Add(new Block(Aabb.FromRect(new Rect2(0f, minZ, s, maxZ).Offset(x0, z0), deck - 1f, deck), BlockKind.HighwayDeck));

            float pz = (minZ + maxZ) / 2f;
            var pillar = new Rect2(s / 2f - 0.75f, pz - 0.75f, s / 2f + 0.75f, pz + 0.75f);
            list.Add(new Block(Aabb.FromRect(pillar.Offset(x0, z0), 0f, deck - 1f), BlockKind.HighwayPillar));
        }
    }

    // ---- 2. Massing -------------------------------------------------------

    private List<Rect2> SplitLots(int cx, int cz, float ox, float oz, DistrictProfile profile)
    {
        float m = Config.LotMargin;
        float s = Config.ChunkSize;
        var rng = new Rng(Hash(WorldSeed, Salt.Lots, cx, cz));
        var lots = new List<Rect2>();
        Split(new Rect2(m, m, s - m, s - m), 0, ref rng);
        return lots;

        void Split(Rect2 rect, int depth, ref Rng r)
        {
            float minLot = profile.MinLotSize;
            bool canSplitX = rect.Width >= minLot * 2f;
            bool canSplitZ = rect.Depth >= minLot * 2f;
            bool stopEarly = depth >= 2 && r.Chance(0.3f);

            if ((!canSplitX && !canSplitZ) || stopEarly)
            {
                lots.Add(rect.Offset(ox, oz));
                return;
            }

            bool splitAlongX = canSplitX && (!canSplitZ || rect.Width >= rect.Depth);
            float span = splitAlongX ? rect.Width : rect.Depth;
            float gap = r.Chance(0.4f) && span >= minLot * 2f + 4f ? 4f : 0f; // 4 m alley or shared wall
            float at = Snap(r.Range(minLot, span - minLot - gap), 2f);

            if (splitAlongX)
            {
                Split(new Rect2(rect.MinX, rect.MinZ, rect.MinX + at, rect.MaxZ), depth + 1, ref r);
                Split(new Rect2(rect.MinX + at + gap, rect.MinZ, rect.MaxX, rect.MaxZ), depth + 1, ref r);
            }
            else
            {
                Split(new Rect2(rect.MinX, rect.MinZ, rect.MaxX, rect.MinZ + at), depth + 1, ref r);
                Split(new Rect2(rect.MinX, rect.MinZ + at + gap, rect.MaxX, rect.MaxZ), depth + 1, ref r);
            }
        }
    }

    private List<BuildingMass> MassBuildings(int cx, int cz, List<Rect2> lots, DistrictProfile profile)
    {
        var rng = new Rng(Hash(WorldSeed, Salt.Buildings, cx, cz));
        float ceiling = Config.BandTop(Config.MaxBand);
        var buildings = new List<BuildingMass>();

        foreach (var lot in lots)
        {
            if (rng.Chance(0.08f)) continue; // open plaza or vacant lot

            float setback = rng.Chance(0.5f) ? 1f : 0f;
            var footprint = lot.Shrink(setback);
            if (footprint.IsEmpty) continue;

            float height = rng.Chance(profile.TowerChance)
                ? rng.Range(profile.MaxHeight, profile.TowerMaxHeight)
                : rng.Range(profile.MinHeight, profile.MaxHeight);

            height = MathF.Min(Snap(height, Config.FloorHeight), ceiling);
            buildings.Add(new BuildingMass(footprint, MathF.Max(height, Config.FloorHeight)));
        }

        return buildings;
    }

    // ---- 3. Connectors ----------------------------------------------------

    private void AddCatwalks(List<Block> blocks, int cx, int cz, List<BuildingMass> buildings)
    {
        const float maxGap = 8f;
        const float minOverlap = 3f;
        const float width = 2f;
        const float thickness = 0.3f;
        var rng = new Rng(Hash(WorldSeed, Salt.Connectors, cx, cz));

        for (int i = 0; i < buildings.Count; i++)
        {
            for (int j = i + 1; j < buildings.Count; j++)
            {
                var a = buildings[i];
                var b = buildings[j];
                float lowestRoof = MathF.Min(a.Height, b.Height);
                if (lowestRoof < 12f) continue;

                if (TryFacingGap(a.Footprint, b.Footprint, alongX: true, out var spanX) ||
                    TryFacingGap(a.Footprint, b.Footprint, alongX: false, out spanX))
                {
                    if (!rng.Chance(0.5f)) continue;

                    int floors = (int)((lowestRoof - 4f) / Config.FloorHeight);
                    float y = Config.FloorHeight * rng.Range(2, Math.Max(3, floors + 1));
                    blocks.Add(new Block(Aabb.FromRect(spanX, y - thickness, y), BlockKind.Catwalk));
                }
            }
        }

        bool TryFacingGap(Rect2 a, Rect2 b, bool alongX, out Rect2 span)
        {
            span = default;
            if (alongX)
            {
                var (left, right) = a.MaxX <= b.MinX ? (a, b) : (b, a);
                float gap = right.MinX - left.MaxX;
                float z0 = MathF.Max(a.MinZ, b.MinZ), z1 = MathF.Min(a.MaxZ, b.MaxZ);
                if (gap <= 0f || gap > maxGap || z1 - z0 < minOverlap) return false;
                float zc = (z0 + z1) / 2f;
                span = new Rect2(left.MaxX, zc - width / 2f, right.MinX, zc + width / 2f);
                return true;
            }
            else
            {
                var (near, far) = a.MaxZ <= b.MinZ ? (a, b) : (b, a);
                float gap = far.MinZ - near.MaxZ;
                float x0 = MathF.Max(a.MinX, b.MinX), x1 = MathF.Min(a.MaxX, b.MaxX);
                if (gap <= 0f || gap > maxGap || x1 - x0 < minOverlap) return false;
                float xc = (x0 + x1) / 2f;
                span = new Rect2(xc - width / 2f, near.MaxZ, xc + width / 2f, far.MinZ);
                return true;
            }
        }
    }

    // ---- helpers ----------------------------------------------------------

    private static float Snap(float value, float step) => MathF.Round(value / step) * step;

    private static int Mod(int value, int n) => ((value % n) + n) % n;
}
