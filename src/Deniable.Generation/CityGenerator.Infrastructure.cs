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

    private const float HighwayDeckThickness = 2f;

    /// <summary>Largest side of one draped tile.</summary>
    private const float MaxDrapedTile = 8f;

    /// <summary>Draped tiles are split until their flat triangles stay this close to the surface everywhere...</summary>
    private const float DrapeTolerance = 0.004f;

    /// <summary>...or until they are this small.</summary>
    private const float MinDrapedTile = 0.5f;

    /// <summary>
    /// The chunk's ground: flat cells as boxes down to the terrain bottom, neighbors at the same
    /// height merged into larger boxes (the same surface, far fewer faces); paved verges beside
    /// streets, draped; nothing for verges wholly hidden under a street.
    /// </summary>
    private void AddTerrain(List<Block> blocks, Rect2 chunk, Dictionary<(int, int), float> pits)
    {
        var (i0, j0) = Terrain.CellAt(chunk.MinX, chunk.MinZ);
        int n = (int)(Config.ChunkSize / Config.TerrainCellSize);
        var flatTop = new float?[n * n];

        for (int dj = 0; dj < n; dj++)
        for (int di = 0; di < n; di++)
        {
            int i = i0 + di, j = j0 + dj;
            var cell = Terrain.Cell(i, j);
            if (pits.TryGetValue((i, j), out float pitFloor))
            {
                flatTop[dj * n + di] = pitFloor; // dug out for a stairwell
                continue;
            }

            if (!cell.UnderRoad)
            {
                flatTop[dj * n + di] = cell.Top;
                continue;
            }

            if (cell.Hidden) continue;

            // Beside a street the ground is a paved verge that slopes with the street (just under
            // the sidewalk), instead of a flat cell that would step like a staircase along a grade.
            var rect = Terrain.CellRect(i, j);
            var square = new Obb2(rect.Center, new Vector2(Config.TerrainCellSize * 0.5f), 0f);
            AddDraped(blocks, square, Roads.StreetHeight, -TerrainMap.VergeDrop, BlockKind.Sidewalk, cell.Top - Config.TerrainBottom);
        }

        // Merge flat cells into rectangles of one height: grow each along X, then along Z.
        for (int dj = 0; dj < n; dj++)
        for (int di = 0; di < n; di++)
        {
            if (flatTop[dj * n + di] is not { } top) continue;

            int width = 1;
            while (di + width < n && flatTop[dj * n + di + width] == top) width++;

            int depth = 1;
            while (dj + depth < n && RowMatches(dj + depth)) depth++;

            for (int z = dj; z < dj + depth; z++)
            for (int x = di; x < di + width; x++)
            {
                flatTop[z * n + x] = null;
            }

            var min = Terrain.CellRect(i0 + di, j0 + dj);
            var max = Terrain.CellRect(i0 + di + width - 1, j0 + dj + depth - 1);
            var rect = new Rect2(min.MinX, min.MinZ, max.MaxX, max.MaxZ);
            blocks.Add(new Block(Aabb.FromRect(rect, Config.TerrainBottom, top), BlockKind.Ground));

            bool RowMatches(int row)
            {
                for (int x = di; x < di + width; x++)
                {
                    if (flatTop[row * n + x] != top) return false;
                }

                return true;
            }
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
            float half = edge.Width * 0.5f;
            foreach (var segment in edge.Segments)
            {
                // Pieces end exactly at their joints; bends get a joint piece (see Obb2.Joint)
                // instead of overlapping ends, which poked out on the inside of every curve.
                if (chunk.Contains(segment.Midpoint))
                {
                    owned.Add(segment);
                    AddDraped(blocks, Obb2.AlongSegment(segment.A, segment.B, half + setback, 0f), ground, -SidewalkDrop, BlockKind.Sidewalk);
                    AddDraped(blocks, Obb2.AlongSegment(segment.A, segment.B, half, 0f), ground, RoadSurfaceTop, BlockKind.Road);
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
                        AddDraped(blocks, roadJoint, ground, RoadSurfaceTop, BlockKind.Road);
                    }
                }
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
    /// A slab draped over a height surface, split into tiles of at most <see cref="MaxDrapedTile"/>,
    /// and smaller where the surface curves, until every tile's top (two flat triangles) stays
    /// within <see cref="DrapeTolerance"/> of the surface. Overlapping paving (crossing streets,
    /// junction pads, sidewalks under roads) is then always within a centimeter of the same
    /// height, so the few centimeters between layers (road over sidewalk over verge) keep each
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
