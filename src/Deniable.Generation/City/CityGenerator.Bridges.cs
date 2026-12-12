using System.Numerics;

namespace Deniable.Generation;

/// <summary>
/// Bridges: where streets run over canal ground, a soffit under their slabs and railings along their edges and round the
/// junction pads over the water.
/// </summary>
public sealed partial class CityGenerator
{
    /// <summary>
    /// The bridges: wherever a street's slab reaches over canal ground (a canal or a pool), a concrete soffit under it and
    /// railings along the outer edges of its sidewalks, following the street piece by piece (half a meter past the canal
    /// either way). Each street is worked out alone, so a street crossing two canals or a pool gets one bridge; a piece is
    /// built by the column holding its middle. Where streets meet over a canal, their railings stop at the junction's
    /// round pad and railings run round the pad's rim over the water instead.
    /// </summary>
    private void AddBridges(List<Block> blocks, Rect2 chunk, List<RoadEdge> canals)
    {
        if (canals.Count == 0) return;
        var ground = canals.SelectMany(CanalGround).ToList();
        var bounds = ground.Select(g => g.Bounds()).ToList();
        bool OverCanal(Vector2 p) => ground.Any(g => g.Contains(p));

        // (Streets from well beyond the column: which of them a railing runs into must not depend on which column asks.)
        var near = chunk.Expand(48f);
        var streets = Roads.EdgesNear(near, RoadClass.Local);
        streets.AddRange(Roads.EdgesNear(near, RoadClass.Arterial));

        // Every junction's pad (one per street end, as wide as the widest street meeting there; see AddStreets).
        var pads = new Dictionary<Vector2, float>();
        foreach (var e in streets)
        foreach (var end in new[] { e.Points[0], e.Points[^1] })
        {
            pads[end] = MathF.Max(pads.GetValueOrDefault(end), e.Width * 0.5f + Config.StreetSetback);
        }

        // (Inside a street's pieces as laid, square-ended: a round end would take in the junction's pad, whose rim is railed.)
        static bool InPiece(Vector2 p, Vector2 a, Vector2 b, float half)
        {
            var d = b - a;
            float length = d.Length();
            if (length < 1e-4f) return false;
            d /= length;
            var r = p - a;
            float t = Vector2.Dot(r, d);
            return t > 0f && t < length && MathF.Abs(r.X * d.Y - r.Y * d.X) < half;
        }

        bool InEdge(RoadEdge e, Vector2 p, float margin) => e.Bounds.Expand(e.Width * 0.5f + Config.StreetSetback + margin).Contains(p)
            && e.Segments.Any(sg => InPiece(p, sg.A, sg.B, e.Width * 0.5f + Config.StreetSetback + margin));
        bool InStreet(Vector2 p, float margin) => streets.Any(e => InEdge(e, p, margin));
        bool InPad(Vector2 p, Vector2? except = null) => pads.Any(kv => kv.Key != except && Vector2.Distance(p, kv.Key) < kv.Value - 0.3f);

        foreach (var street in streets)
        {
            float half = street.Width * 0.5f + Config.StreetSetback;
            bool InOtherStreet(Vector2 p) => streets.Any(e => !ReferenceEquals(e, street) && InEdge(e, p, -0.3f));
            for (int k = 0; k < street.Segments.Count; k++)
            {
                var s = street.Segments[k];
                var reach = s.Bounds.Expand(half);
                if (!bounds.Any(b => b.Overlaps(reach))) continue;
                float length = Vector2.Distance(s.A, s.B);
                if (length < 0.05f) continue;
                var along = (s.B - s.A) / length;
                var across = GeometryMath.Perpendicular(along);
                bool Over(float t)
                {
                    var p = s.A + along * t;
                    return OverCanal(p) || OverCanal(p + across * half) || OverCanal(p - across * half);
                }

                foreach (var (a, b) in Runs(length, Over)) AddBridgeSoffit(blocks, chunk, s.A + along * a, s.A + along * b, half);

                // Railings along each edge of the deck wherever it is over canal ground, except where it runs into another
                // street or a junction's pad (whose rim then takes the railings over).
                foreach (float side in new[] { -1f, 1f })
                {
                    var offset = across * (side * (half - 0.2f));
                    bool Railed(float t)
                    {
                        var p = s.A + along * t + offset;
                        return OverCanal(p) && !InStreet(p, -0.3f) && !InPad(p);
                    }

                    foreach (var (a, b) in Runs(length, Railed, 0.25f)) AddBridgeRailing(blocks, chunk, s.A + along * a + offset, s.A + along * b + offset, Roads.StreetHeight);
                }

                // Where the street bends, the outside of the bend: its soffit (the road's bevel piece, see AddStreets), and
                // the railing across from one piece's edge to the next.
                if (k == 0) continue;
                var before = street.Segments[k - 1];
                var turnFrom = Vector2.Normalize(before.B - before.A);
                if (Obb2.Joint(before.A, s.A, s.B, half) is not { } joint) continue;
                if (chunk.Contains(s.A) && joint.Corners().Append(joint.Center).Any(OverCanal) && Obb2.Joint(before.A, s.A, s.B, half + 0.03f) is { } under)
                {
                    AddDraped(blocks, under, Roads.StreetHeight, SoffitLift, BlockKind.Ledge, 0.6f);
                }

                float outside = turnFrom.X * along.Y - turnFrom.Y * along.X > 0f ? -1f : 1f;
                var from = s.A + GeometryMath.Perpendicular(turnFrom) * (outside * (half - 0.2f));
                var to = s.A + across * (outside * (half - 0.2f));
                float chord = Vector2.Distance(from, to);
                if (chord < 0.05f) continue;
                var dir = (to - from) / chord;
                bool RailedAcross(float t)
                {
                    var p = from + dir * t;
                    return OverCanal(p) && !InOtherStreet(p) && !InPad(p);
                }

                foreach (var (a, b) in Runs(chord, RailedAcross, 0.1f)) AddBridgeRailing(blocks, chunk, from + dir * a, from + dir * b, Roads.StreetHeight);
            }
        }

        foreach (var (center, radius) in pads)
        {
            if (!chunk.Contains(center) || !bounds.Any(b => b.Overlaps(Rect2.Around(center, center, radius)))) continue;
            // A pad over the water gets a soffit under it like the streets', and railings round its rim.
            bool padOver = OverCanal(center) || Enumerable.Range(0, 16).Any(k => OverCanal(center + new Vector2(MathF.Cos(k * MathF.PI / 8f), MathF.Sin(k * MathF.PI / 8f)) * radius));
            if (padOver) AddRoundPad(blocks, center, Roads.StreetHeight, SoffitLift, radius + 0.03f, BlockKind.Ledge, 0.6f);
            AddPadRailings(blocks, center, radius, p => OverCanal(p) && !InStreet(p, 0.05f) && !InPad(p, center));
        }
    }

    /// <summary>The stretches of a segment <paramref name="length"/> long, sampled every <paramref name="step"/>, where
    /// <paramref name="over"/> holds, each a step longer either way (within the segment).</summary>
    private static IEnumerable<(float From, float To)> Runs(float length, Func<float, bool> over, float step = 0.5f)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(length / step));
        float? first = null;
        float last = 0f;
        for (int k = 0; k <= steps; k++)
        {
            float t = length * k / steps;
            bool on = over(t);
            if (on)
            {
                first ??= t;
                last = t;
            }

            if ((!on || k == steps) && first is { } from)
            {
                yield return (MathF.Max(0f, from - step), MathF.Min(length, last + step));
                first = null;
            }
        }
    }

    /// <summary>Railings round a junction pad, 20 cm in from its rim, wherever <paramref name="railed"/> holds (over canal
    /// ground, not where a street leaves the junction).</summary>
    private void AddPadRailings(List<Block> blocks, Vector2 center, float radius, Func<Vector2, bool> railed)
    {
        const int Sides = 16;
        float r = radius - 0.2f, halfSide = r * MathF.Tan(MathF.PI / Sides);
        for (int k = 0; k < Sides; k++)
        {
            float angle = k * 2f * MathF.PI / Sides;
            var normal = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var tangent = GeometryMath.Perpendicular(normal);
            var start = center + normal * r - tangent * halfSide;
            foreach (var (a, b) in Runs(halfSide * 2f, t => railed(start + tangent * t), 0.25f))
            {
                AddRailing(blocks, start + tangent * a, start + tangent * b, Roads.StreetHeight);
            }
        }
    }

    /// <summary>One piece of a bridge's soffit along a street from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private void AddBridgeSoffit(List<Block> blocks, Rect2 chunk, Vector2 a, Vector2 b, float half)
    {
        if (Vector2.Distance(a, b) < 0.3f || !chunk.Contains((a + b) * 0.5f)) return;
        // (3 cm wider and longer than the slab, so the slab's sides stand inside it rather than in the plane of its own.)
        AddDraped(blocks, Obb2.AlongSegment(a, b, half + 0.03f, 0.03f), Roads.StreetHeight, SoffitLift, BlockKind.Ledge, 0.6f);
    }

    /// <summary>One piece of a bridge's railings, owned by the column holding its middle.</summary>
    private void AddBridgeRailing(List<Block> blocks, Rect2 chunk, Vector2 a, Vector2 b, Func<Vector2, float> height)
    {
        if (chunk.Contains((a + b) * 0.5f)) AddRailing(blocks, a, b, height);
    }

    /// <summary>A railing 10 cm thick from <paramref name="a"/> to <paramref name="b"/>, draped over a height surface.</summary>
    private void AddRailing(List<Block> blocks, Vector2 a, Vector2 b, Func<Vector2, float> height)
    {
        if (Vector2.Distance(a, b) < 0.3f) return;
        AddDraped(blocks, Obb2.AlongSegment(a, b, 0.05f, 0f), height, 1.02f, BlockKind.Railing, 1.05f);
    }
}
