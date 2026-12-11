using System.Numerics;

namespace Deniable.Generation;

// Stage 1, infrastructure: the ground, streets with sidewalks and junction pads, highways.
public sealed partial class CityGenerator
{
    /// <summary>The road surface sits this far above the height surface it is draped over.</summary>
    private const float RoadSurfaceTop = 0.02f;

    /// <summary>How thick a street slab is: deep enough that its sides never show a gap above the ground beside it.</summary>
    private const float StreetSlabThickness = 5f;

    /// <summary>The sidewalk sits a hair below the road so the two never flicker; too small to trip on.</summary>
    private const float SidewalkDrop = 0.03f;

    private const float HighwayDeckThickness = 2f;

    /// <summary>Largest side of one draped tile.</summary>
    private const float MaxDrapedTile = 8f;

    /// <summary>Draped tiles are split until their flat triangles stay this close to the surface everywhere...</summary>
    private const float DrapeTolerance = 0.004f;

    /// <summary>...or until they are this small.</summary>
    private const float MinDrapedTile = 0.5f;

    /// <summary>
    /// The column's ground: the natural surface as a smooth mesh, with every parking lot and
    /// stairwell pit that reaches into the column cut out of it, and the cells under buildings left
    /// out. Those are worked out from the lot field and the entrances, which every column agrees
    /// on, never from a neighbor's output, so the ground meets across chunk borders exactly.
    /// </summary>
    private GroundMesh BuildGround(int cx, int cz, List<Entrance> entrances, List<RoadEdge> canals)
    {
        var chunk = Config.ChunkRect(cx, cz);
        var holes = new List<Obb2>();
        var covers = new List<Obb2>();

        foreach (var lot in LotBlockAt(cx, cz).Lots)
        {
            var (use, site) = UseOf(lot);
            if (use == LotUse.Parking) holes.Add(site!.Value.Lot);
            else if (use == LotUse.Building && BuildingOn(lot).Base is { } solid) covers.Add(solid);
            else if (use == LotUse.Place && PlaceOn(lot).Base is { } floor) covers.Add(floor);
            else if (use == LotUse.Place && PlaceOn(lot).Hole is { } pit) holes.Add(pit);
        }

        foreach (var e in entrances)
        {
            var pit = PitHole(e);
            if (pit.Bounds().Overlaps(chunk)) holes.Add(pit);
        }

        foreach (var canal in canals)
        foreach (var dug in CanalGround(canal))
        {
            if (dug.Bounds().Overlaps(chunk)) holes.Add(dug);
        }

        return GroundBuilder.Build(chunk, Config.GroundGridSpacing, Terrain.SurfaceAt, GroundCoverAt, holes, covers);
    }

    /// <summary>
    /// What covers the open ground at a point: each district has its own, broken up by patches
    /// (tens of meters across) of what wears through it.
    /// </summary>
    private GroundCover GroundCoverAt(float x, float z)
    {
        float patch = Noise.Value(_groundCoverSeed, x / 23f, z / 23f, ref _coverPatchCell)
                      + 0.35f * Noise.Value(_groundCoverSeed ^ 0x9E37u, x / 7f, z / 7f, ref _coverDetailCell);
        return Districts.GetDistrict(x, z) switch
        {
            DistrictType.CorpCore => GroundCover.Concrete,
            DistrictType.Residential => patch > 0.45f ? GroundCover.Dirt : GroundCover.Grass,
            DistrictType.Market => patch > 0.2f ? GroundCover.Dirt : GroundCover.Pavers,
            DistrictType.Industrial => patch > 0.35f ? GroundCover.Dirt : GroundCover.Gravel,
            _ => patch > 0.1f ? GroundCover.Rubble : GroundCover.Dirt,
        };
    }

    private void AddStreets(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> streets)
    {
        float setback = Config.StreetSetback;
        var junctions = new List<(Vector2 Point, float Width, BlockKind Kind)>();

        // Every paved surface is draped over the same smooth height surface, corner by corner,
        // so wherever streets, sidewalks and junctions overlap, their tops coincide.
        Func<Vector2, float> ground = Roads.StreetHeight;

        foreach (var edge in streets)
        {
            float half = edge.Width * 0.5f;
            var surface = CarriagewayKind(edge);
            foreach (var segment in edge.Segments)
            {
                // Pieces end exactly at their joints; bends get a joint piece (see Obb2.Joint)
                // instead of overlapping ends, which poked out on the inside of every curve.
                if (chunk.Contains(segment.Midpoint))
                {
                    owned.Add(segment);
                    AddDraped(blocks, Obb2.AlongSegment(segment.A, segment.B, half + setback, 0f), ground, -SidewalkDrop, BlockKind.Sidewalk);
                    AddDraped(blocks, Obb2.AlongSegment(segment.A, segment.B, half, 0f), ground, SurfaceTop(surface), surface);
                }

                if (segment.Index > 0 && chunk.Contains(segment.A))
                {
                    var before = edge.Segments[segment.Index - 1].A;
                    if (Obb2.Joint(before, segment.A, segment.B, half + setback) is { } walkJoint)
                    {
                        AddDraped(blocks, walkJoint, ground, -SidewalkDrop, BlockKind.Sidewalk);
                    }

                    if (Obb2.Joint(before, segment.A, segment.B, half) is { } roadJoint)
                    {
                        AddDraped(blocks, roadJoint, ground, SurfaceTop(surface), surface);
                    }
                }
            }

            NoteJunction(junctions, chunk, edge.Points[0], edge.Width, surface);
            NoteJunction(junctions, chunk, edge.Points[^1], edge.Width, surface);
        }

        // One round pad per intersection (or cul-de-sac), sized and paved for the widest street meeting there.
        foreach (var (point, width, kind) in junctions)
        {
            AddRoundPad(blocks, point, ground, -SidewalkDrop, width * 0.5f + setback, BlockKind.Sidewalk);
            AddRoundPad(blocks, point, ground, SurfaceTop(kind), width * 0.5f, kind);
        }

        AddMedians(blocks, chunk, streets);
    }

    /// <summary>
    /// Market lanes lie 1.5 cm under roads (and well over sidewalks): where a lane runs into a road
    /// junction, the road covers it instead of fighting it for the same plane.
    /// </summary>
    private const float LaneSurfaceTop = 0.005f;

    private static float SurfaceTop(BlockKind carriageway) => carriageway == BlockKind.Lane ? LaneSurfaceTop : RoadSurfaceTop;

    /// <summary>Market streets are lanes paved for people; every other street is a road.</summary>
    private static BlockKind CarriagewayKind(RoadEdge edge) =>
        edge.Class == RoadClass.Local && edge.District == DistrictType.Market ? BlockKind.Lane : BlockKind.Road;

    private const float MedianTop = 0.35f, MedianTile = 4f;

    /// <summary>
    /// Planted medians down arterials and corporate boulevards: raised strips along the middle,
    /// broken around every junction (including streets that end on the road in a T) so traffic
    /// and people can cross there.
    /// </summary>
    private void AddMedians(List<Block> blocks, Rect2 chunk, List<RoadEdge> streets)
    {
        // Every junction near the chunk and the widest street meeting there.
        var junctions = new List<(Vector2 Point, float Width)>();
        foreach (var edge in streets)
        {
            foreach (var p in new[] { edge.Points[0], edge.Points[^1] })
            {
                int k = junctions.FindIndex(j => j.Point == p);
                if (k < 0) junctions.Add((p, edge.Width));
                else if (edge.Width > junctions[k].Width) junctions[k] = (p, edge.Width);
            }
        }

        foreach (var edge in streets)
        {
            bool hasMedian = edge.Class == RoadClass.Arterial || edge.Class == RoadClass.Local && edge.District == DistrictType.CorpCore;
            if (!hasMedian) continue;

            float halfWidth = edge.Class == RoadClass.Arterial ? 1.2f : 0.9f;
            bool NearJunction(Vector2 at, float reach)
            {
                foreach (var (point, width) in junctions)
                {
                    if (Vector2.Distance(at, point) < width * 0.5f + Config.StreetSetback + 4f + reach) return true;
                }

                return false;
            }

            foreach (var segment in edge.Segments)
            {
                // The outside of a bend: a bevel piece, as for the road (strips end exactly at their joints).
                if (segment.Index > 0 && chunk.Contains(segment.A) && !NearJunction(segment.A, MedianTile * 0.5f)
                    && Obb2.Joint(edge.Segments[segment.Index - 1].A, segment.A, segment.B, halfWidth) is { } joint)
                {
                    blocks.Add(Block.Draped(joint, Roads.StreetHeight, MedianTop, MedianTop + 0.3f, BlockKind.Median));
                }

                if (!chunk.Contains(segment.Midpoint)) continue;

                float length = Vector2.Distance(segment.A, segment.B);
                int pieces = Math.Max(1, (int)MathF.Ceiling(length / MedianTile));
                for (int i = 0; i < pieces; i++)
                {
                    var p = Vector2.Lerp(segment.A, segment.B, i / (float)pieces);
                    var q = Vector2.Lerp(segment.A, segment.B, (i + 1) / (float)pieces);
                    if (NearJunction((p + q) * 0.5f, length / pieces * 0.5f)) continue;
                    var strip = Obb2.AlongSegment(p, q, halfWidth, 0f);
                    blocks.Add(Block.Draped(strip, Roads.StreetHeight, MedianTop, MedianTop + 0.3f, BlockKind.Median));
                }
            }
        }
    }

    private void AddHighways(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> highways,
        List<RoadEdge> streets, HashSet<(int, int)> reserved)
    {
        // Decks are draped over the highway height surface like streets over theirs, so decks
        // meeting at a junction overlap flush.
        Func<Vector2, float> deckHeight = Roads.HighwayHeight;
        var junctions = new List<(Vector2 Point, float Width, BlockKind Kind)>();

        foreach (var edge in highways)
        {
            foreach (var segment in edge.Segments)
            {
                if (segment.Index > 0 && chunk.Contains(segment.A)
                    && Obb2.Joint(edge.Segments[segment.Index - 1].A, segment.A, segment.B, edge.Width * 0.5f) is { } joint)
                {
                    AddDraped(blocks, joint, deckHeight, 0f, BlockKind.HighwayDeck, HighwayDeckThickness);
                }

                if (!chunk.Contains(segment.Midpoint)) continue;

                owned.Add(segment);
                var deck = Obb2.AlongSegment(segment.A, segment.B, segment.Width * 0.5f, 0f);
                AddDraped(blocks, deck, deckHeight, 0f, BlockKind.HighwayDeck, HighwayDeckThickness);

                // A pillar under every other piece, unless it would stand in a street or an entrance.
                if (segment.Index % 2 != 0) continue;

                var foot = segment.Midpoint;
                if (InStreet(foot) || reserved.Contains(Terrain.CellAt(foot.X, foot.Y)) || OnCanal(new Obb2(foot, new Vector2(2f), 0f))) continue;

                var pillar = new Obb2(foot, new Vector2(1f, 1f), MathF.Atan2(segment.B.Y - segment.A.Y, segment.B.X - segment.A.X));
                float underside = deckHeight(foot) - HighwayDeckThickness;
                blocks.Add(Block.FromFootprint(pillar, Config.TerrainBottom, underside, BlockKind.HighwayPillar));
            }

            NoteJunction(junctions, chunk, edge.Points[0], edge.Width, BlockKind.HighwayDeck);
            NoteJunction(junctions, chunk, edge.Points[^1], edge.Width, BlockKind.HighwayDeck);
        }

        foreach (var (point, width, _) in junctions)
        {
            AddRoundPad(blocks, point, deckHeight, 0f, width * 0.5f, BlockKind.HighwayDeck, HighwayDeckThickness);
        }

        bool InStreet(Vector2 foot)
        {
            foreach (var edge in streets)
            foreach (var s in edge.Segments)
            {
                if (GeometryMath.DistanceToSegment(foot, s.A, s.B) < s.Width * 0.5f + 2f) return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Records a road end inside the chunk as a junction, keeping the widest road meeting
    /// there. Roads meeting at a junction computed its point from the same lattice node, so
    /// the points match exactly.
    /// </summary>
    private static void NoteJunction(List<(Vector2 Point, float Width, BlockKind Kind)> junctions, Rect2 chunk, Vector2 point, float width, BlockKind kind)
    {
        if (!chunk.Contains(point)) return;

        int k = junctions.FindIndex(j => j.Point == point);
        if (k < 0) junctions.Add((point, width, kind));
        else if (width > junctions[k].Width) junctions[k] = (point, width, kind);
    }

    /// <summary>
    /// A slab draped over a height surface, split into tiles of at most <see cref="MaxDrapedTile"/>,
    /// and smaller where the surface curves, until every tile's top (two flat triangles) stays
    /// within <see cref="DrapeTolerance"/> of the surface. Overlapping paving (crossing streets,
    /// junction pads, sidewalks under roads) is then always within a centimeter of the same
    /// height, so the few centimeters between layers (road over sidewalk over ground) keep each
    /// one hidden under the next.
    /// </summary>
    private static void AddDraped(List<Block> blocks, Obb2 footprint, Func<Vector2, float> ground, float lift, BlockKind kind,
        float thickness = StreetSlabThickness)
    {
        var half = footprint.HalfExtents;
        int nx = Math.Max(1, (int)MathF.Ceiling(half.X * 2f / MaxDrapedTile));
        int nz = Math.Max(1, (int)MathF.Ceiling(half.Y * 2f / MaxDrapedTile));
        var tileHalf = new Vector2(half.X / nx, half.Y / nz);

        for (int z = 0; z < nz; z++)
        for (int x = 0; x < nx; x++)
        {
            var local = new Vector2(-half.X + tileHalf.X * (2 * x + 1), -half.Y + tileHalf.Y * (2 * z + 1));
            AddDrapedTile(blocks, new Obb2(footprint.ToWorld(local), tileHalf, footprint.Yaw), ground, lift, kind, thickness);
        }
    }

    private static void AddDrapedTile(List<Block> blocks, Obb2 tile, Func<Vector2, float> ground, float lift, BlockKind kind,
        float thickness)
    {
        var half = tile.HalfExtents;
        var c = tile.Corners();
        float h0 = ground(c[0]), h1 = ground(c[1]), h2 = ground(c[2]), h3 = ground(c[3]);
        bool canSplitX = half.X * 2f >= MinDrapedTile * 2f, canSplitZ = half.Y * 2f >= MinDrapedTile * 2f;
        if ((canSplitX || canSplitZ) && DrapeError(c, h0, h1, h2, h3, ground) > DrapeTolerance)
        {
            // Halve the long side (both, if the tile is about square).
            bool splitX = canSplitX && half.X >= half.Y * 0.7f;
            bool splitZ = canSplitZ && half.Y >= half.X * 0.7f;
            int nx = splitX ? 2 : 1, nz = splitZ ? 2 : 1;
            var subHalf = new Vector2(half.X / nx, half.Y / nz);
            for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                var local = new Vector2(-half.X + subHalf.X * (2 * x + 1), -half.Y + subHalf.Y * (2 * z + 1));
                AddDrapedTile(blocks, new Obb2(tile.ToWorld(local), subHalf, tile.Yaw), ground, lift, kind, thickness);
            }

            return;
        }

        blocks.Add(Block.Draped(tile, new Vector4(h0 + lift, h1 + lift, h2 + lift, h3 + lift), thickness, kind));
    }

    /// <summary>
    /// How far the tile's top, two flat triangles (0, 1, 2) and (0, 2, 3) through its corners,
    /// strays from the surface: checked at the middle of each side and at the center.
    /// </summary>
    private static float DrapeError(Vector2[] c, float h0, float h1, float h2, float h3, Func<Vector2, float> ground)
    {
        float error = MathF.Abs(ground((c[0] + c[2]) * 0.5f) - (h0 + h2) * 0.5f);
        error = MathF.Max(error, MathF.Abs(ground((c[0] + c[1]) * 0.5f) - (h0 + h1) * 0.5f));
        error = MathF.Max(error, MathF.Abs(ground((c[1] + c[2]) * 0.5f) - (h1 + h2) * 0.5f));
        error = MathF.Max(error, MathF.Abs(ground((c[2] + c[3]) * 0.5f) - (h2 + h3) * 0.5f));
        return MathF.Max(error, MathF.Abs(ground((c[3] + c[0]) * 0.5f) - (h3 + h0) * 0.5f));
    }

    /// <summary>
    /// A 16-sided pad (within 2% of a circle) with <paramref name="radius"/> as its inner
    /// radius, draped over a height surface. Eight strips turned in 22.5° steps, each as
    /// long as the inner radius and as wide as one side, cover exactly that polygon.
    /// </summary>
    private static void AddRoundPad(List<Block> blocks, Vector2 center, Func<Vector2, float> ground, float lift, float radius,
        BlockKind kind, float thickness = StreetSlabThickness)
    {
        const int Sides = 16;
        float halfSide = radius * MathF.Tan(MathF.PI / Sides);
        for (int k = 0; k < Sides / 2; k++)
        {
            var strip = new Obb2(center, new Vector2(radius, halfSide), k * 2f * MathF.PI / Sides);
            AddDraped(blocks, strip, ground, lift, kind, thickness);
        }
    }
}
