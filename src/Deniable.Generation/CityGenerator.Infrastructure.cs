using System.Numerics;

namespace Deniable.Generation;

// Stage 1, infrastructure: terraced ground, streets with sidewalks and junction pads, highways.
public sealed partial class CityGenerator
{
    /// <summary>The road surface sits this far above the height surface it is draped over.</summary>
    private const float RoadSurfaceTop = 0.02f;

    /// <summary>
    /// How thick a street slab is. It reaches down past the ground under any part of the
    /// street (terrain cells meet the street's lowest point within them), so no gap shows.
    /// </summary>
    private const float StreetSlabThickness = 5f;

    /// <summary>The sidewalk sits a hair below the road so the two never flicker; too small to trip on.</summary>
    private const float SidewalkDrop = 0.03f;

    private const float HighwayDeckThickness = 1f;

    /// <summary>Largest side of one draped tile. Smaller tiles follow the curve of the hills more closely.</summary>
    private const float MaxDrapedTile = 8f;

    private void AddTerrain(List<Block> blocks, Rect2 chunk, Dictionary<(int, int), float> pits)
    {
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int perChunk = (int)(Config.ChunkSize / Config.TerrainCellSize);

        for (int j = j0; j < j0 + perChunk; j++)
        for (int i = i0; i < i0 + perChunk; i++)
        {
            var cell = Terrain.Cell(i, j);
            var rect = Terrain.CellRect(i, j);
            if (pits.TryGetValue((i, j), out float pitFloor))
            {
                // Dug out for a stairwell.
                blocks.Add(new Block(Aabb.FromRect(rect, Config.TerrainBottom, pitFloor), BlockKind.Ground));
                continue;
            }

            if (!cell.UnderRoad)
            {
                blocks.Add(new Block(Aabb.FromRect(rect, Config.TerrainBottom, cell.Top), BlockKind.Ground));
                continue;
            }

            // Beside a street the ground is a paved verge that slopes with the street (just under
            // the sidewalk), instead of a flat cell that would step like a staircase along a grade.
            var square = new Obb2(rect.Center, new Vector2(Config.TerrainCellSize * 0.5f), 0f);
            blocks.Add(Block.Draped(square, Roads.StreetHeight, -TerrainMap.VergeDrop, cell.Top - Config.TerrainBottom, BlockKind.Sidewalk));
        }
    }

    private void AddStreets(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> streets)
    {
        float setback = Config.StreetSetback;
        var junctions = new List<(Vector2 Point, float Width)>();

        // Every paved surface is draped over the same smooth height surface, corner by corner,
        // so wherever streets, sidewalks and junctions overlap, their tops coincide.
        Func<Vector2, float> ground = Roads.StreetHeight;

        foreach (var edge in streets)
        {
            foreach (var segment in edge.Segments)
            {
                if (!chunk.Contains(segment.Midpoint)) continue;

                owned.Add(segment);
                float half = segment.Width * 0.5f;
                var sidewalk = Obb2.AlongSegment(segment.A, segment.B, half + setback, 0.5f);
                var road = Obb2.AlongSegment(segment.A, segment.B, half, 0.5f);
                AddDraped(blocks, sidewalk, ground, -SidewalkDrop, BlockKind.Sidewalk);
                AddDraped(blocks, road, ground, RoadSurfaceTop, BlockKind.Road);
            }

            NoteJunction(junctions, chunk, edge.Points[0], edge.Width);
            NoteJunction(junctions, chunk, edge.Points[^1], edge.Width);
        }

        // One round pad per intersection (or cul-de-sac), sized for the widest street meeting there.
        foreach (var (point, width) in junctions)
        {
            AddRoundPad(blocks, point, ground, -SidewalkDrop, width * 0.5f + setback, BlockKind.Sidewalk);
            AddRoundPad(blocks, point, ground, RoadSurfaceTop, width * 0.5f, BlockKind.Road);
        }
    }

    private void AddHighways(List<Block> blocks, List<RoadSegment> owned, Rect2 chunk, List<RoadEdge> highways,
        List<RoadEdge> streets, HashSet<(int, int)> reserved)
    {
        // Decks are draped over the highway height surface like streets over theirs, so decks
        // meeting at a junction overlap flush.
        Func<Vector2, float> deckHeight = Roads.HighwayHeight;
        var junctions = new List<(Vector2 Point, float Width)>();

        foreach (var edge in highways)
        {
            foreach (var segment in edge.Segments)
            {
                if (!chunk.Contains(segment.Midpoint)) continue;

                owned.Add(segment);
                var deck = Obb2.AlongSegment(segment.A, segment.B, segment.Width * 0.5f, 0.5f);
                AddDraped(blocks, deck, deckHeight, 0f, BlockKind.HighwayDeck, HighwayDeckThickness);

                // A pillar under every other piece, unless it would stand in a street or an entrance.
                if (segment.Index % 2 != 0) continue;

                var foot = segment.Midpoint;
                if (InStreet(foot) || reserved.Contains(Terrain.CellAt(foot.X, foot.Y))) continue;

                var pillar = new Obb2(foot, new Vector2(1f, 1f), MathF.Atan2(segment.B.Y - segment.A.Y, segment.B.X - segment.A.X));
                float underside = deckHeight(foot) - HighwayDeckThickness;
                blocks.Add(Block.FromFootprint(pillar, Config.TerrainBottom, underside, BlockKind.HighwayPillar));
            }

            NoteJunction(junctions, chunk, edge.Points[0], edge.Width);
            NoteJunction(junctions, chunk, edge.Points[^1], edge.Width);
        }

        foreach (var (point, width) in junctions)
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
    private static void NoteJunction(List<(Vector2 Point, float Width)> junctions, Rect2 chunk, Vector2 point, float width)
    {
        if (!chunk.Contains(point)) return;

        int k = junctions.FindIndex(j => j.Point == point);
        if (k < 0) junctions.Add((point, width));
        else if (width > junctions[k].Width) junctions[k] = junctions[k] with { Width = width };
    }

    /// <summary>
    /// A slab draped over a height surface, split into tiles of at most
    /// <see cref="MaxDrapedTile"/> so its top tracks the surface closely; neighboring tiles,
    /// and other slabs overlapping them, then meet flush.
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
            var tile = new Obb2(footprint.ToWorld(local), tileHalf, footprint.Yaw);
            blocks.Add(Block.Draped(tile, ground, lift, thickness, kind));
        }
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
