using System.Numerics;

namespace Deniable.Generation;

// Retaining walls: concrete rings around whatever is cut out of the ground (parking dug into a
// hillside, stairwell pits). The ground mesh stops exactly at the ring's outer face, so the wall
// is what you see between the ground outside and the deck or pit inside.
public sealed partial class CityGenerator
{
    /// <summary>A wall's top stands this far above the ground behind it, so the ground mesh (within a centimeter of the surface) never shows over it.</summary>
    private const float WallLip = 0.05f;

    /// <summary>Wall tiles are at most this long, each with its own top heights, so walls follow the ground.</summary>
    private const float MaxWallTile = 4f;

    /// <summary>The parapet along a wall where the ground on either side differs by this much or more (it grows in over the 0.6 m before).</summary>
    private const float FullParapetDrop = 0.9f;

    private const float WallParapet = 1.05f;

    /// <summary>
    /// A retaining wall ringing <paramref name="hole"/> just inside its edge, <paramref name="thickness"/>
    /// thick. Its top follows the ground outside, but never drops below <paramref name="level"/> (the
    /// deck or path inside); where the ground outside stands well above or below <paramref name="dropTo"/>
    /// (the floor inside), a parapet rises over it. The side facing <paramref name="open"/>, if any,
    /// gets no parapet: that is the way in. The wall reaches below both the ground and the floor.
    /// </summary>
    private void AddRetainingWall(List<Block> blocks, Obb2 hole, float thickness, float level, float dropTo, Vector2? open)
    {
        var c = hole.Corners();
        Span<float> tops = stackalloc float[4];
        for (int k = 0; k < 4; k++)
        {
            var a = c[k];
            var b = c[(k + 1) % 4];
            var along = Vector2.Normalize(b - a);
            var inward = GeometryMath.Perpendicular(along);
            if (Vector2.Dot(inward, hole.Center - (a + b) * 0.5f) < 0f) inward = -inward;
            bool isOpen = open is { } front && Vector2.Dot(-inward, front) > 0.7f;

            // Sides 0 and 2 run the full length; sides 1 and 3 stop short of them, so corners are built once.
            float trim = k % 2 == 1 ? thickness : 0f;
            float length = Vector2.Distance(a, b) - 2f * trim;
            int tiles = Math.Max(1, (int)MathF.Ceiling(length / MaxWallTile));
            float yaw = MathF.Atan2(along.Y, along.X);

            for (int t = 0; t < tiles; t++)
            {
                var p = a + along * (trim + length * t / tiles);
                var q = a + along * (trim + length * (t + 1) / tiles);
                var tile = new Obb2((p + q) * 0.5f + inward * (thickness * 0.5f), new Vector2(length / tiles * 0.5f, thickness * 0.5f), yaw);

                // Each corner's top follows the ground at the hole's edge beside it.
                var corners = tile.Corners();
                float bottom = MathF.Min(level, dropTo);
                for (int i = 0; i < 4; i++)
                {
                    var edgePoint = a + along * Vector2.Dot(corners[i] - a, along);
                    float ground = Terrain.SurfaceAt(edgePoint);
                    float drop = MathF.Abs(ground - dropTo);
                    float parapet = isOpen ? 0f : WallParapet * Math.Clamp((drop - (FullParapetDrop - 0.6f)) / 0.6f, 0f, 1f);
                    tops[i] = MathF.Max(ground, level) + WallLip + parapet;
                    bottom = MathF.Min(bottom, ground);
                }

                bottom -= FoundationDepth;
                float highest = MathF.Max(MathF.Max(tops[0], tops[1]), MathF.Max(tops[2], tops[3]));
                blocks.Add(Block.Draped(tile, new Vector4(tops[0], tops[1], tops[2], tops[3]), highest - bottom, BlockKind.RetainingWall));
            }
        }
    }
}
