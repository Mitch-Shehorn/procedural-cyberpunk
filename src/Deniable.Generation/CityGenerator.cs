using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>
/// Builds the city one chunk column at a time, connections first:
///   1. Infrastructure: the road network (local streets, arterials, highways) and highway pillars
///   2. Massing: lots laid out along every street frontage, one building per surviving lot
///   3. Connectors: catwalks and skybridges between nearby buildings
///   4. Module fill (not yet): swap boxes for modular-kit pieces
///   5. Dressing (not yet): props, signs, lights
///   6. Validation (not yet): pathfind street to roof to tunnel and patch dead ends
///
/// Every decision comes from the world seed plus coordinates. Where a choice depends on
/// things near a chunk border (two lots competing for the same ground), both columns
/// recompute the same candidates from the road network and apply the same rule, so they
/// agree without ever reading each other's output.
///
/// Not thread-safe because of its caches: generate from one thread, or give each worker
/// thread its own CityGenerator (they produce identical output).
/// </summary>
public sealed class CityGenerator
{
    private const int MaxCachedColumns = 512;

    /// <summary>Lots keep this far back from the ends of a street so corners stay open.</summary>
    private const float IntersectionClearance = 6f;

    /// <summary>
    /// How far around a chunk to look for streets whose lots can affect it. Lot conflicts
    /// are settled over <see cref="ConflictRounds"/> hops of overlapping neighbors (up to
    /// about 44 m between centers each), and a back lot's center can sit up to
    /// <see cref="LotReach"/> from its street: 3 × 44 + 57 = 189 m.
    /// </summary>
    private const float InfluenceRadius = 192f;

    /// <summary>Farthest a lot (front or back row) reaches from its street's centerline.</summary>
    private const float LotReach = 90f;

    private const int MaxCachedLotEdges = 20_000;

    /// <summary>
    /// Rounds of the lot-conflict rule. Must be odd: odd rounds never keep two overlapping
    /// lots. More rounds leave fewer needless gaps but widen <see cref="InfluenceRadius"/>.
    /// </summary>
    private const int ConflictRounds = 3;

    private const float RoadSurfaceTop = 0.02f;

    private readonly Dictionary<(int, int), ColumnPlan> _columnCache = new();
    private readonly Dictionary<ulong, List<LotCandidate>> _lotCache = new();

    public CityGenerator(WorldConfig config, ulong worldSeed)
    {
        Config = config;
        WorldSeed = worldSeed;
        Districts = new DistrictMap(config, worldSeed);
        Heightfield = new Heightfield(config, worldSeed);
        Roads = new RoadNetwork(config, worldSeed, Districts, Heightfield);
        Terrain = new TerrainMap(config, Heightfield, Roads);
    }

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
                // Wedges (ramps, sloped roads) are never cut; each belongs to the band holding its base.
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

    /// <summary>
    /// A point on a street, clear of buildings and pillars, in the hilliest spot within
    /// 1.5 km of the origin, so a new player starts with terraces and slopes in view.
    /// </summary>
    public Vector3 FindSpawnPoint()
    {
        var target = Vector2.Zero;
        float bestRelief = -1f;
        for (int z = -1536; z <= 1536; z += 128)
        for (int x = -1536; x <= 1536; x += 128)
        {
            float low = float.MaxValue, high = float.MinValue;
            for (int dz = -96; dz <= 96; dz += 96)
            for (int dx = -96; dx <= 96; dx += 96)
            {
                float level = Heightfield.Level(x + dx, z + dz);
                low = MathF.Min(low, level);
                high = MathF.Max(high, level);
            }

            if (high - low > bestRelief)
            {
                bestRelief = high - low;
                target = new Vector2(x, z);
            }
        }

        var area = Rect2.Around(target, target, 96f);
        var best = Roads.EdgesNear(area, RoadClass.Local)
            .Concat(Roads.EdgesNear(area, RoadClass.Arterial))
            .SelectMany(e => e.Segments)
            .OrderBy(s => Vector2.DistanceSquared(s.Midpoint, target))
            .First();
        return new Vector3(best.Midpoint.X, (best.YA + best.YB) * 0.5f + 1f, best.Midpoint.Y);
    }

    private ColumnPlan GenerateColumn(int cx, int cz)
    {
        var chunk = Config.ChunkRect(cx, cz);
        var area = chunk.Expand(InfluenceRadius);

        var streets = Roads.EdgesNear(area, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(area, RoadClass.Arterial));
        var highways = Roads.EdgesNear(area, RoadClass.Highway);

        var streetIndex = new SegmentIndex(streets.SelectMany(e => e.Segments));

        var blocks = new List<Block>();

        // 1. Infrastructure: terraced ground, then the roads cut into it
        AddTerrain(blocks, chunk);
        var ownedRoads = new List<RoadSegment>();
        AddStreets(blocks, ownedRoads, chunk, streets);
        AddHighways(blocks, ownedRoads, chunk, highways, streetIndex);

        // 2. Massing
        var buildings = PlaceBuildings(chunk, streets, out var lots);
        foreach (var building in buildings)
        {
            blocks.Add(Block.FromFootprint(building.Footprint, building.BaseLow, building.Roof, BlockKind.Building));
        }

        // 3. Connectors: catwalks between buildings, ramps between terraces
        AddCatwalks(blocks, buildings);
        AddTerraceRamps(blocks, chunk, lots);

        var center = chunk.Center;
        return new ColumnPlan
        {
            ChunkX = cx,
            ChunkZ = cz,
            District = Districts.GetDistrict(center.X, center.Y),
            Roads = ownedRoads,
            Buildings = buildings,
            Blocks = blocks,
        };
    }

    // ---- 1. Infrastructure ------------------------------------------------

    /// <summary>How deep a road's bed reaches below its surface (an embankment over low ground).</summary>
    private const float RoadBedDepth = 6f;

    private void AddTerrain(List<Block> blocks, Rect2 chunk)
    {
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int perChunk = (int)(Config.ChunkSize / Config.TerrainCellSize);

        for (int j = j0; j < j0 + perChunk; j++)
        for (int i = i0; i < i0 + perChunk; i++)
        {
            var cell = Terrain.Cell(i, j);
            blocks.Add(new Block(Aabb.FromRect(Terrain.CellRect(i, j), Config.TerrainBottom, cell.Top), BlockKind.Ground));
        }
    }

    private static void AddStreets(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> streets)
    {
        foreach (var edge in streets)
        {
            foreach (var segment in edge.Segments)
            {
                if (!chunk.Contains(segment.Midpoint)) continue;

                owned.Add(segment);
                AddSlopedSurface(blocks, segment, RoadBedDepth, BlockKind.Road, flatExtension: segment.Width * 0.5f);
            }

            // A flat pad at each end, level with the intersection, so roads at different grades meet cleanly.
            AddJunctionPad(blocks, chunk, edge.Points[0], edge.Heights[0], edge.Segments[0], edge.Width);
            AddJunctionPad(blocks, chunk, edge.Points[^1], edge.Heights[^1], edge.Segments[^1], edge.Width);
        }
    }

    /// <summary>
    /// A road or deck piece: a flat bed up to its lower end and, if it climbs, a wedge on top
    /// rising toward its higher end. The wedge is never cut by bands (see BuildChunk).
    /// </summary>
    private static void AddSlopedSurface(List<Block> blocks, RoadSegment segment, float bedDepth, BlockKind kind, float flatExtension)
    {
        float low = MathF.Min(segment.YA, segment.YB), high = MathF.Max(segment.YA, segment.YB);
        bool flat = high - low < 0.01f;
        var surface = segment.Surface(endExtension: flat ? flatExtension : 0.5f);

        blocks.Add(Block.FromFootprint(surface, low - bedDepth, low + RoadSurfaceTop, kind));
        if (flat) return;

        var rise = segment.YB > segment.YA ? RampRise.TowardPositiveX : RampRise.TowardNegativeX;
        blocks.Add(Block.FromFootprint(surface, low + RoadSurfaceTop, high + RoadSurfaceTop, kind) with { Rise = rise });
    }

    private static void AddJunctionPad(List<Block> blocks, Rect2 chunk, Vector2 point, float height, RoadSegment along, float width)
    {
        if (!chunk.Contains(point)) return;

        var pad = new Obb2(point, new Vector2(width * 0.5f), MathF.Atan2(along.B.Y - along.A.Y, along.B.X - along.A.X));
        blocks.Add(Block.FromFootprint(pad, height - RoadBedDepth, height + RoadSurfaceTop, BlockKind.Road));
    }

    private void AddHighways(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> highways,
        SegmentIndex streets)
    {
        foreach (var segment in highways.SelectMany(e => e.Segments))
        {
            if (!chunk.Contains(segment.Midpoint)) continue;

            owned.Add(segment);
            AddSlopedSurface(blocks, segment, bedDepth: 1f, BlockKind.HighwayDeck, flatExtension: 0.5f);

            // A pillar under every other piece, unless it would stand in a street.
            if (segment.Index % 2 != 0) continue;

            var foot = segment.Midpoint;
            bool inStreet = streets.Near(Rect2.Around(foot, foot, 12f))
                .Any(s => GeometryMath.DistanceToSegment(foot, s.A, s.B) < s.Width * 0.5f + 2f);
            if (inStreet) continue;

            var pillar = new Obb2(foot, new Vector2(1f, 1f), MathF.Atan2(segment.B.Y - segment.A.Y, segment.B.X - segment.A.X));
            float deckUnderside = MathF.Min(segment.YA, segment.YB) - 1f;
            blocks.Add(Block.FromFootprint(pillar, Config.TerrainBottom, deckUnderside, BlockKind.HighwayPillar));
        }
    }

    // ---- 2. Massing -------------------------------------------------------

    private readonly record struct LotCandidate(Obb2 Footprint, ulong Id, int Rank);

    /// <summary>Lots on arterials beat lots on side streets, which beat back lots behind the frontage.</summary>
    private const int ArterialFrontRank = 2, StreetFrontRank = 1, BackLotRank = 0;

    /// <summary>
    /// Lays two rows of lots along both sides of every street (a frontage row and a back
    /// row filling the block interior), sized to clear the roads. Where lots overlap, a
    /// lot survives round r if no higher-ranked overlapping lot survived round r - 1
    /// (round 0 keeps everything). That converges toward "best lot wins" while depending
    /// only on nearby candidates, so neighboring columns agree near their shared border.
    /// </summary>
    private List<BuildingMass> PlaceBuildings(Rect2 chunk, List<RoadEdge> streets, out List<LotCandidate> candidates)
    {
        var lots = streets.SelectMany(LotsAlong).ToList();
        candidates = lots;

        var candidateIndex = new SpatialIndex(lots.Select(c => c.Footprint.Bounds()));
        var rivals = new List<int>?[lots.Count];
        var survives = new bool?[ConflictRounds + 1, lots.Count];

        var buildings = new List<BuildingMass>();
        var owned = Enumerable.Range(0, lots.Count)
            .Where(k => chunk.Contains(lots[k].Footprint.Center))
            .OrderBy(k => lots[k].Id);

        foreach (int k in owned)
        {
            var lot = lots[k];
            if (!Survives(k, ConflictRounds)) continue;

            var rng = new Rng(Hash(lot.Id, Salt.Buildings));
            if (rng.Chance(0.06f)) continue; // left open: a plaza, a parking lot, a gap in the wall

            var profile = Districts.GetProfile(lot.Footprint.Center.X, lot.Footprint.Center.Y);
            float height = rng.Chance(profile.TowerChance)
                ? rng.Range(profile.MaxHeight, profile.TowerMaxHeight)
                : rng.Range(profile.MinHeight, profile.MaxHeight);
            // Stand on the highest ground under the footprint; the foundation drops to the lowest,
            // so buildings on a slope show their foundations on the downhill side.
            var footprint = lot.Footprint.Shrink(0.25f);
            var (baseLow, baseHigh) = Terrain.RangeUnder(footprint);
            float headroom = MathF.Floor((Config.BandTop(Config.MaxBand) - baseHigh) / Config.FloorHeight) * Config.FloorHeight;
            height = MathF.Max(MathF.Min(Snap(height, Config.FloorHeight), headroom), Config.FloorHeight);

            buildings.Add(new BuildingMass(footprint, height, lot.Id, baseLow, baseHigh));
        }

        return buildings;

        bool Survives(int k, int round)
        {
            if (round == 0) return true;
            if (survives[round, k] is { } known) return known;

            bool result = true;
            foreach (int rival in Rivals(k))
            {
                if (Survives(rival, round - 1))
                {
                    result = false;
                    break;
                }
            }

            survives[round, k] = result;
            return result;
        }

        // Higher-ranked candidates that overlap candidate k.
        List<int> Rivals(int k)
        {
            if (rivals[k] is { } known) return known;

            var lot = lots[k];
            var list = new List<int>();
            foreach (int other in candidateIndex.Near(lot.Footprint.Bounds()))
            {
                if (other == k) continue;
                var rival = lots[other];
                bool outranks = rival.Rank > lot.Rank || (rival.Rank == lot.Rank && rival.Id > lot.Id);
                if (outranks && rival.Footprint.Overlaps(lot.Footprint)) list.Add(other);
            }

            return rivals[k] = list;
        }
    }

    /// <summary>
    /// Every lot candidate along both sides of a street. Cached per street: the result
    /// depends only on the street and the roads around it, never on which column asks.
    /// </summary>
    private List<LotCandidate> LotsAlong(RoadEdge edge)
    {
        if (_lotCache.TryGetValue(edge.Id, out var cached)) return cached;

        var around = edge.Bounds.Expand(LotReach);
        var nearbyStreets = Roads.EdgesNear(around, RoadClass.Local);
        nearbyStreets.AddRange(Roads.EdgesNear(around, RoadClass.Arterial));
        var streets = new SegmentIndex(nearbyStreets.SelectMany(e => e.Segments));
        var highways = new SegmentIndex(Roads.EdgesNear(around, RoadClass.Highway).SelectMany(e => e.Segments));

        var lots = new List<LotCandidate>();
        AddLots(lots, edge, side: 1, streets, highways);
        AddLots(lots, edge, side: -1, streets, highways);

        if (_lotCache.Count >= MaxCachedLotEdges) _lotCache.Clear();
        return _lotCache[edge.Id] = lots;
    }

    /// <summary>
    /// Lots along one side of a street, each turned to follow the street where it stands:
    /// a frontage lot on the sidewalk and, when there is room, a back lot behind it.
    /// Each lot gives up depth rather than touch a road.
    /// </summary>
    private void AddLots(List<LotCandidate> candidates, RoadEdge edge, int side, SegmentIndex streets, SegmentIndex highways)
    {
        var profile = DistrictProfile.For(edge.District);
        var rng = new Rng(Hash(edge.Id, Salt.LotCandidates, side));
        int frontRank = edge.Class == RoadClass.Arterial ? ArterialFrontRank : StreetFrontRank;
        float along = IntersectionClearance;

        for (int index = 0; ; index++)
        {
            float width = rng.Range(profile.LotWidthMin, profile.LotWidthMax);
            float frontDepth = rng.Range(profile.LotDepthMin, profile.LotDepthMax);
            float backDepth = rng.Range(profile.LotDepthMin, profile.LotDepthMax);
            float backGap = rng.Range(0f, 3f);                      // courtyard or back alley
            float gap = rng.Chance(0.15f) ? rng.Range(2f, 4f) : 0f; // narrow alley to the next lot

            if (along + width > edge.Length - IntersectionClearance) break;

            var (point, tangent) = edge.Sample(along + width * 0.5f);
            var normal = GeometryMath.Perpendicular(tangent) * side;
            float yaw = MathF.Atan2(tangent.Y, tangent.X);
            float frontStart = edge.Width * 0.5f + Config.StreetSetback;

            var front = FitLot(frontStart, frontDepth);
            if (front is { } frontLot)
            {
                candidates.Add(new LotCandidate(frontLot, Hash(edge.Id, side, index), frontRank));

                float backStart = frontStart + frontLot.HalfExtents.Y * 2f + backGap;
                if (FitLot(backStart, backDepth) is { } backLot)
                {
                    candidates.Add(new LotCandidate(backLot, Hash(edge.Id, side, index + 1_000_000), BackLotRank));
                }
            }

            along += width + gap;

            // The deepest of a few shrinking depths that keeps the lot clear of every road.
            Obb2? FitLot(float start, float depth)
            {
                foreach (float scale in new[] { 1f, 0.7f, 0.5f })
                {
                    float d = depth * scale;
                    if (d < 6f) break;

                    var footprint = new Obb2(point + normal * (start + d * 0.5f), new Vector2(width * 0.5f, d * 0.5f), yaw);
                    if (ClearOfRoads(footprint, streets, highways)) return footprint;
                }

                return null;
            }
        }
    }

    private static bool ClearOfRoads(Obb2 footprint, SegmentIndex streets, SegmentIndex highways)
    {
        var bounds = footprint.Bounds().Expand(5f);

        foreach (var s in streets.Near(bounds))
        {
            if (footprint.IntersectsSegment(s.A, s.B, s.Width * 0.5f + 0.5f)) return false;
        }

        // Keep clear of highways with room for the deck's shoulders.
        foreach (var s in highways.Near(bounds))
        {
            if (footprint.IntersectsSegment(s.A, s.B, s.Width * 0.5f + 4f)) return false;
        }

        return true;
    }

    // ---- 3. Connectors ----------------------------------------------------

    private void AddCatwalks(List<Block> blocks, List<BuildingMass> buildings)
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
                bool blocked = buildings.Any(o => o.Id != a.Id && o.Id != b.Id && o.Footprint.IntersectsSegment(start, end, 1f));
                if (blocked) continue;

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
    }

    /// <summary>
    /// Ramps between terraces: in open ground (no street, no lot), a cell sitting one terrace
    /// below a neighboring open cell sometimes gets a ramp climbing onto it. Lot candidates,
    /// not surviving buildings, decide what is open, so neighboring columns agree.
    /// </summary>
    private void AddTerraceRamps(List<Block> blocks, Rect2 chunk, List<LotCandidate> lots)
    {
        var lotIndex = new SpatialIndex(lots.Select(l => l.Footprint.Bounds()));
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int perChunk = (int)(Config.ChunkSize / Config.TerrainCellSize);
        var neighbors = new (int Di, int Dj, RampRise Rise)[]
        {
            (0, 1, RampRise.TowardPositiveZ), (1, 0, RampRise.TowardPositiveX),
            (0, -1, RampRise.TowardNegativeZ), (-1, 0, RampRise.TowardNegativeX),
        };

        for (int j = j0; j < j0 + perChunk; j++)
        for (int i = i0; i < i0 + perChunk; i++)
        {
            var cell = Terrain.Cell(i, j);
            if (cell.UnderRoad || !IsOpen(i, j)) continue;
            if (!new Rng(Hash(WorldSeed, Salt.TerraceRamp, i, j)).Chance(0.75f)) continue;

            foreach (var (di, dj, rise) in neighbors)
            {
                var next = Terrain.Cell(i + di, j + dj);
                if (next.UnderRoad || MathF.Abs(next.Top - (cell.Top + Config.TerraceStep)) > 0.01f) continue;
                if (!IsOpen(i + di, j + dj)) continue;

                var rect = Terrain.CellRect(i, j);
                blocks.Add(new Block(Aabb.FromRect(rect, cell.Top, cell.Top + Config.TerraceStep), BlockKind.Ramp, rise));
                break;
            }
        }

        bool IsOpen(int i, int j)
        {
            var rect = Terrain.CellRect(i, j);
            var box = new Obb2(rect.Center, new Vector2(Config.TerrainCellSize * 0.5f), 0f);
            return lotIndex.Near(rect).All(k => !lots[k].Footprint.Overlaps(box, tolerance: 0f));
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

    // ---- helpers ----------------------------------------------------------

    private static float Snap(float value, float step) => MathF.Round(value / step) * step;

    /// <summary>
    /// Bucket grid over rectangles, for "what is near here" queries. Results come back in
    /// no particular order; callers only ever ask "is there any", so order cannot leak
    /// into the world.
    /// </summary>
    private class SpatialIndex
    {
        private const float Cell = 32f;
        private readonly Dictionary<(int, int), List<int>> _cells = new();
        private readonly List<Rect2> _bounds;
        private readonly int[] _seenStamp;
        private int _stamp;

        public SpatialIndex(IEnumerable<Rect2> bounds)
        {
            _bounds = bounds.ToList();
            _seenStamp = new int[_bounds.Count];
            for (int k = 0; k < _bounds.Count; k++)
            {
                foreach (var cell in CellsOf(_bounds[k]))
                {
                    if (!_cells.TryGetValue(cell, out var list)) _cells[cell] = list = new List<int>();
                    list.Add(k);
                }
            }
        }

        /// <summary>Indices of entries whose bounds overlap <paramref name="area"/>, each once.</summary>
        public List<int> Near(Rect2 area)
        {
            _stamp++;
            var found = new List<int>();
            foreach (var cell in CellsOf(area))
            {
                if (!_cells.TryGetValue(cell, out var list)) continue;
                foreach (int k in list)
                {
                    if (_seenStamp[k] == _stamp) continue;
                    _seenStamp[k] = _stamp;
                    if (_bounds[k].Overlaps(area)) found.Add(k);
                }
            }

            return found;
        }

        private static IEnumerable<(int, int)> CellsOf(Rect2 r)
        {
            int x0 = (int)MathF.Floor(r.MinX / Cell), x1 = (int)MathF.Floor(r.MaxX / Cell);
            int z0 = (int)MathF.Floor(r.MinZ / Cell), z1 = (int)MathF.Floor(r.MaxZ / Cell);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                yield return (x, z);
        }
    }

    private sealed class SegmentIndex : SpatialIndex
    {
        private readonly List<RoadSegment> _segments;

        public SegmentIndex(IEnumerable<RoadSegment> segments) : this(segments.ToList())
        {
        }

        private SegmentIndex(List<RoadSegment> segments) : base(segments.Select(s => s.Bounds)) => _segments = segments;

        public new IEnumerable<RoadSegment> Near(Rect2 area) => base.Near(area).Select(k => _segments[k]);
    }
}
