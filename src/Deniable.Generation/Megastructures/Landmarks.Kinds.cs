using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

/// <summary>The landmarks' shapes. Each stands on its <see cref="Megastructure.Site"/>, local +Y its front.</summary>
public sealed partial class CityGenerator
{
    /// <summary>Red: the beacons on masts and chimneys (a <see cref="BlockKind.Sign"/> color).</summary>
    private const byte BeaconRed = 5;

    /// <summary>Highest anything may reach: the top of the highest band, less a little.</summary>
    private float Ceiling => Config.BandTop(Config.MaxBand) - 2f;

    /// <summary>Two squares of half size <paramref name="half"/> turned 45° apart: an eight-pointed star in plan.</summary>
    private static void AddStar(List<Block> blocks, Vector2 c, float half, float yaw, float bottom, float top, BlockKind kind, byte style = 0)
    {
        Add(blocks, new Obb2(c, new Vector2(half), yaw), bottom, top, kind, style);
        Add(blocks, new Obb2(c, new Vector2(half), yaw + MathF.PI / 4f), bottom, top, kind, style);
    }

    /// <summary>
    /// A ring of <paramref name="count"/> straight pieces round an ellipse (radii <paramref name="rx"/>, <paramref name="ry"/>
    /// in <paramref name="frame"/>), each <paramref name="thickness"/> thick and run on a little past its ends so the
    /// outsides of the corners close. Pieces for which <paramref name="skip"/> holds (given the angle at their middle) are
    /// left out. Returns the pieces.
    /// </summary>
    private static List<Obb2> AddRing(List<Block> blocks, Obb2 frame, float rx, float ry, int count, float thickness, float bottom, float top,
        BlockKind kind, byte style = 0, Func<float, bool>? skip = null)
    {
        var pieces = new List<Obb2>();
        float step = MathF.PI * 2f / count;
        for (int k = 0; k < count; k++)
        {
            float a0 = k * step, a1 = (k + 1) * step;
            if (skip?.Invoke((a0 + a1) * 0.5f) == true) continue;
            var p0 = frame.ToWorld(new Vector2(rx * MathF.Cos(a0), ry * MathF.Sin(a0)));
            var p1 = frame.ToWorld(new Vector2(rx * MathF.Cos(a1), ry * MathF.Sin(a1)));
            var piece = Obb2.AlongSegment(p0, p1, thickness * 0.5f, thickness * MathF.Tan(step) * 0.6f + 0.05f);
            Add(blocks, piece, bottom, top, kind, style);
            pieces.Add(piece);
        }

        return pieces;
    }

    /// <summary>A solid round slab of <paramref name="count"/> sides (pieces from the middle out, overlapping): returns the pieces,
    /// local X along each outer side, local -Y outward.</summary>
    private static List<Obb2> AddDisc(List<Block> blocks, Vector2 c, float radius, float yaw, int count, float bottom, float top, BlockKind kind, byte style = 0) =>
        AddRing(blocks, new Obb2(c, Vector2.One, yaw), radius * 0.5f, radius * 0.5f, count, radius, bottom, top, kind, style);

    /// <summary>A small red light stuck to a mast's side, or sat on top of it (<paramref name="onTop"/>).</summary>
    private static void AddBeacon(List<Block> blocks, Vector2 at, float yaw, float y, float mastHalf, bool onTop = false)
    {
        if (onTop)
        {
            Add(blocks, new Obb2(at, new Vector2(0.45f), yaw), y, y + 0.9f, BlockKind.Sign, BeaconRed);
            return;
        }

        var frame = new Obb2(at, Vector2.One, yaw);
        Add(blocks, Local(frame, mastHalf, mastHalf + 0.5f, -0.3f, 0.3f), y, y + 0.6f, BlockKind.Sign, BeaconRed);
        Add(blocks, Local(frame, -mastHalf - 0.5f, -mastHalf, -0.3f, 0.3f), y, y + 0.6f, BlockKind.Sign, BeaconRed);
    }

    // ---- the broadcast tower

    /// <summary>
    /// A broadcast tower some 300 m tall: eight stepped buttresses round a glass lobby, a star-shaped shaft narrowing
    /// as it rises, a pod two thirds up (a glass ring between concrete decks, a lit band round it), a shorter shaft
    /// above, then a mast to the top with red beacons all the way up. A paved plaza round it with trees and lamps.
    /// </summary>
    private void AddBroadcastTower(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Landmarks, 1));
        var f = m.Site;
        var c = f.Center;
        var h = f.HalfExtents;
        Pave(blocks, f, StonePaving);
        var foot = Local(f, -14f, 14f, -14f, 14f);
        var (low, g) = Terrain.RangeUnder(foot);
        g += PavingLift;
        float top = MathF.Min(Ceiling, g + rng.Range(280f, 300f));
        float podBottom = g + (top - g) * rng.Range(0.58f, 0.66f);
        byte band = (byte)rng.Range(0, 5);

        // Buttresses, stepping down outward.
        for (int k = 0; k < 8; k++)
        {
            var radial = new Obb2(c, Vector2.One, f.Yaw + k * MathF.PI / 4f);
            foreach (var (r1, rise) in new[] { (14f, 14f), (10.5f, 30f), (7f, 52f) })
            {
                Add(blocks, Local(radial, 3f, r1, -0.8f, 0.8f), low - FoundationDepth, g + rise, BlockKind.Monument, Concrete);
            }
        }

        AddStar(blocks, c, 6.2f, f.Yaw + MathF.PI / 8f, low - FoundationDepth, g + 7f, BlockKind.Machine, 1);

        // The shaft, in four narrowing sections.
        float y = g + 7f;
        float[] halves = { 5.6f, 5f, 4.4f, 3.8f };
        for (int i = 0; i < halves.Length; i++)
        {
            float next = i == halves.Length - 1 ? podBottom : g + 7f + (podBottom - g - 7f) * (i + 1) / halves.Length;
            AddStar(blocks, c, halves[i], f.Yaw, y - 0.1f, next, BlockKind.Monument, Concrete);
            y = next;
        }

        // The pod: decks either side of a glass ring with a lit band round it.
        float py = podBottom;
        foreach (var (half, height, glass) in new[] { (9f, 3f, false), (13.5f, 4f, false), (15f, 7f, true), (13.5f, 3.5f, false), (10f, 3f, false) })
        {
            if (glass)
            {
                foreach (var piece in AddDisc(blocks, c, half, f.Yaw, 16, py, py + height, BlockKind.Machine, 1))
                {
                    var ph = piece.HalfExtents;
                    float sideLength = 2f * half * MathF.Tan(MathF.PI / 16f);
                    Add(blocks, Local(piece, -sideLength * 0.35f, sideLength * 0.35f, -ph.Y - 0.15f, -ph.Y - 0.03f), py + 2.5f, py + 4f, BlockKind.Sign, band);
                }
            }
            else
            {
                AddDisc(blocks, c, half, f.Yaw, 16, py, py + height, BlockKind.Ledge);
            }

            py += height;
        }

        // The upper shaft and the mast.
        float shaftTop = MathF.Min(top - 30f, py + 22f);
        AddStar(blocks, c, 3f, f.Yaw, py - 0.1f, shaftTop, BlockKind.Monument, Concrete);
        float my = shaftTop;
        foreach (var (half, share) in new[] { (1.3f, 0.35f), (0.75f, 0.35f), (0.4f, 0.3f) })
        {
            float to = my + (top - shaftTop) * share;
            Add(blocks, new Obb2(c, new Vector2(half), f.Yaw), my - 0.1f, to, BlockKind.Stack);
            for (float b = my + 6f; b < to - 2f; b += 12f) AddBeacon(blocks, c, f.Yaw, b, half);
            my = to;
        }

        AddBeacon(blocks, c, f.Yaw, top, 0f, onTop: true);
        foreach (float turn in new[] { 0f, MathF.PI / 2f, MathF.PI, MathF.PI * 1.5f })
        {
            var edge = c + new Vector2(MathF.Cos(f.Yaw + turn), MathF.Sin(f.Yaw + turn)) * 9f;
            AddBeacon(blocks, edge, f.Yaw, py, 0f, onTop: true);
        }

        // The plaza: trees in planters and lamps in a ring.
        int around = 16;
        for (int k = 0; k < around; k++)
        {
            float a = f.Yaw + (k + 0.5f) * MathF.PI * 2f / around;
            float r = MathF.Min(h.X, h.Y) - 5f;
            var at = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            if (k % 2 == 0) AddPlanter(blocks, at, 1.2f, a, ref rng, 1.2f);
            else AddLamp(blocks, at, a, ColdLight, 5f);
        }
    }

    // ---- the arena

    /// <summary>
    /// An oval arena: a concrete outer wall and ten rings of stands stepping down inward to the field, cut through by
    /// four gates (a lintel over each in the wall), floodlight masts outside, a screen on the wall at one end. The field is
    /// paved as a court and lined.
    /// </summary>
    private void AddArena(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Landmarks, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        Pave(blocks, f, ConcretePaving);
        float rx = h.X - 14f, ry = h.Y - 12f;
        var (low, g) = Terrain.RangeUnder(f.Shrink(10f));
        g += PavingLift;
        const int Pieces = 28;
        float step = MathF.PI * 2f / Pieces;
        bool Gate(float a)
        {
            for (int q = 0; q < 4; q++)
            {
                float d = MathF.Abs(MathF.IEEERemainder(a - q * MathF.PI / 2f, MathF.PI * 2f));
                if (d < step * 0.75f) return true;
            }

            return false;
        }

        float wallTop = g + rng.Range(24f, 30f);
        AddRing(blocks, f, rx, ry, Pieces, 2.2f, low - FoundationDepth, wallTop, BlockKind.Ledge, 0, Gate);

        // The lintels over the gates.
        AddRing(blocks, f, rx, ry, Pieces, 2.2f, g + 7f, wallTop, BlockKind.Ledge, 0, a => !Gate(a));

        // Stands, stepping down inward from just under the wall's top to just over the field.
        const int Tiers = 10;
        float tier = 0.027f;
        for (int i = 0; i < Tiers; i++)
        {
            float s = 1f - (i + 1) * tier + 0.008f, width = rx * tier + 0.6f;
            float top = g + 1.2f + (wallTop - 2.5f - g - 1.2f) * (Tiers - 1 - i) / (Tiers - 1);
            AddRing(blocks, f, rx * s, ry * s, Pieces, width, low - FoundationDepth, top, BlockKind.Ledge, 0, Gate);
        }

        // The field.
        float fx = rx * 0.66f, fy = ry * 0.66f;
        int fieldFirst = blocks.Count;
        AddDraped(blocks, Local(f, -fx, fx, -fy, fy), Terrain.SurfaceAt, PavingLift + 0.006f, BlockKind.Paving, PavingThickness);
        for (int i = fieldFirst; i < blocks.Count; i++) blocks[i] = blocks[i] with { Style = CourtPaving };
        void Line(float x0, float x1, float y0, float y1) =>
            AddDraped(blocks, Local(f, x0, x1, y0, y1), Terrain.SurfaceAt, PavingLift + 0.018f, BlockKind.Railing, 0.01f);
        float e = 1.5f, w = 0.12f;
        Line(-fx + e, fx - e, -fy + e, -fy + e + w);
        Line(-fx + e, fx - e, fy - e - w, fy - e);
        Line(-fx + e, -fx + e + w, -fy + e + w, fy - e - w);
        Line(fx - e - w, fx - e, -fy + e + w, fy - e - w);
        Line(-w * 0.5f, w * 0.5f, -fy + e + w, fy - e - w);

        // Floodlights on the diagonals outside the wall, their banks facing the field.
        for (int q = 0; q < 4; q++)
        {
            float a = MathF.PI / 4f + q * MathF.PI / 2f;
            var at = f.ToWorld(new Vector2((rx + 4f) * MathF.Cos(a), (ry + 4f) * MathF.Sin(a)));
            var mast = new Obb2(at, new Vector2(0.6f), f.Yaw);
            float mastTop = g + rng.Range(46f, 54f);
            Add(blocks, mast, Terrain.RangeUnder(mast).Low - 0.2f, mastTop, BlockKind.Stack);
            var toward = f.Center - at;
            var bank = new Obb2(at, new Vector2(3.2f, 0.7f), MathF.Atan2(toward.Y, toward.X) + MathF.PI / 2f);
            Add(blocks, bank, mastTop, mastTop + 2.6f, BlockKind.Sign, ColdLight);
        }

        // A screen standing on the wall at one end.
        var screenAt = f.ToWorld(new Vector2(rx, 0f));
        Add(blocks, new Obb2(screenAt, new Vector2(0.4f, 9f), f.Yaw), wallTop, wallTop + 9f, BlockKind.Sign, (byte)rng.Range(0, 5));
    }

    // ---- the power station

    /// <summary>
    /// A power station behind a fence: two or three cooling towers (a ring of columns, then a shell of concrete bands
    /// narrowing to a waist and flaring again, red lights on the rim), a striped chimney with beacons, a turbine hall
    /// with a lit name, and transformers beside it.
    /// </summary>
    private void AddPowerStation(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Landmarks, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        Pave(blocks, f, ConcretePaving);
        AddFence(blocks, f.Shrink(0.5f), f.AxisZ, gate: 10f);

        // Cooling towers along the back.
        float r0 = MathF.Min(17f, h.Y * 0.42f);
        int towers = h.X * 2f - 30f >= 3f * (2f * r0 + 6f) ? 3 : 2;
        float by = -h.Y + r0 + 5f;
        for (int t = 0; t < towers; t++)
        {
            var c = f.ToWorld(new Vector2(-h.X + r0 + 5f + t * (2f * r0 + 6f), by));
            var frame = new Obb2(c, Vector2.One, f.Yaw);
            var (low, g) = Terrain.RangeUnder(new Obb2(c, new Vector2(r0), f.Yaw));
            float height = MathF.Min(Ceiling - g, rng.Range(70f, 95f));
            float throat = height * 0.78f, rt = r0 * 0.62f;
            float cc = throat / MathF.Sqrt(r0 * r0 / (rt * rt) - 1f);
            float Radius(float y) => rt * MathF.Sqrt(1f + (y - throat) * (y - throat) / (cc * cc));

            const int Pieces = 20;
            for (int k = 0; k < 16; k++)
            {
                float a = k * MathF.PI / 8f;
                var at = frame.ToWorld(new Vector2(MathF.Cos(a), MathF.Sin(a)) * (Radius(0f) - 0.7f));
                Add(blocks, new Obb2(at, new Vector2(0.45f), f.Yaw + a), low - FoundationDepth, g + 7.3f, BlockKind.Column);
            }

            float rimRadius = 0f;
            for (float y = 7f; y < height - 0.5f; y += 6f)
            {
                float to = MathF.Min(height, y + 6f);
                float r = Radius((y + to) * 0.5f);
                AddRing(blocks, frame, r, r, Pieces, 0.9f, g + y, g + to, BlockKind.Ledge);
                rimRadius = r;
            }

            for (int k = 0; k < 4; k++)
            {
                float a = k * MathF.PI / 2f + MathF.PI / Pieces;
                AddBeacon(blocks, frame.ToWorld(new Vector2(MathF.Cos(a), MathF.Sin(a)) * rimRadius * MathF.Cos(MathF.PI / Pieces)), f.Yaw, g + height, 0f, onTop: true);
            }
        }

        // The chimney, banded, beacons at its top and halfway.
        var stack = f.ToWorld(new Vector2(h.X - 9f, -h.Y + 10f));
        var (slow, sg) = Terrain.RangeUnder(new Obb2(stack, new Vector2(4f), f.Yaw));
        float stackTop = MathF.Min(Ceiling - 2f, sg + rng.Range(150f, 175f)), span = stackTop - sg;
        var sections = new[] { (3.4f, sg + span * 0.4f), (2.9f, sg + span * 0.75f), (2.4f, stackTop) };
        float sy = slow - FoundationDepth;
        foreach (var (half, to) in sections)
        {
            AddStar(blocks, stack, half, f.Yaw, sy, to, BlockKind.Stack);
            sy = to - 0.1f;
        }

        for (float b = sg + 40f; b < stackTop - 6f; b += 40f)
        {
            var (half, to) = sections.First(x => b < x.Item2);
            if (b + 3f > to - 0.2f) continue;
            AddStar(blocks, stack, half + 0.15f, f.Yaw, b, b + 3f, BlockKind.Ledge);
        }

        AddBeacon(blocks, stack, f.Yaw, stackTop, 0f, onTop: true);
        AddBeacon(blocks, stack, f.Yaw, sg + span * 0.55f, 2.9f);

        // The turbine hall in front, the name lit on its front, transformers beside it.
        var hall = Local(f, -h.X + 6f, h.X - 22f, 6f, h.Y - 12f);
        var (hlow, hg) = Terrain.RangeUnder(hall);
        float hallTop = hg + rng.Range(20f, 26f);
        Add(blocks, hall, hlow - FoundationDepth, hallTop, BlockKind.Building, (byte)rng.Range(0, 4));
        AddLogo(blocks, hall, hallTop - 5f, hallTop - 2f, (byte)rng.Range(0, 5));
        for (float x = -hall.HalfExtents.X + 5f; x < hall.HalfExtents.X - 4f; x += 9f)
        {
            Add(blocks, Local(hall, x - 1.5f, x + 1.5f, -2f, 2f), hallTop - 0.1f, hallTop + 2.2f, BlockKind.Machine, 0);
        }

        for (float y = 6f; y < h.Y - 14f; y += 5f)
        {
            var box = Local(f, h.X - 18f, h.X - 14f, y, y + 3f);
            Stand(blocks, box, 3f, BlockKind.Machine, 2);
        }
    }

    // ---- the colossus

    /// <summary>
    /// A giant robed guardian, some 50 m tall, on a stepped pedestal with a flight up its front: robe stepping in to
    /// the waist, torso, shoulders, arms hanging at its sides, a hooded head with its visor lit. Lights at the
    /// pedestal's corners, lanterns, planted trees and incense burners round the paved square.
    /// </summary>
    private void AddColossus(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Landmarks, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        Pave(blocks, f, StonePaving);
        var (low, g) = Terrain.RangeUnder(Local(f, -16f, 16f, -16f, 16f));
        g += PavingLift;
        byte stone = (byte)(rng.Range(0, 3) == 0 ? Concrete : rng.Chance(0.5f) ? Bronze : DarkRoof);

        // The pedestal, notched for the flight up its front (so no step passes over a tier's top), and the flight.
        foreach (var (half, rise) in new[] { (16f, 2.4f), (13f, 5.2f), (10.5f, 8f) })
        {
            float bottom = low - FoundationDepth, top = g + rise;
            Add(blocks, Local(f, -half, -2.65f, -half, half), bottom, top, BlockKind.Monument, Concrete);
            Add(blocks, Local(f, 2.65f, half, -half, half), bottom, top, BlockKind.Monument, Concrete);
            Add(blocks, Local(f, -2.65f, 2.65f, -half, MathF.Min(half, 10.45f)), bottom, top, BlockKind.Monument, Concrete);
        }

        float p = g + 8f;
        int steps = (int)MathF.Round((p - g) / StairRiser);
        float run = steps * StairTread;
        var flightFoot = f.ToWorld(new Vector2(0f, 10.5f + run));
        // (Its top a few centimeters into the pedestal, so no step's face lies in a tier's.)
        AddStairsIn(blocks, f, -2.6f, 2.6f, 10.45f, 10.45f + run, Terrain.SurfaceAt(flightFoot) + PavingLift, p, towardPositiveZ: false);

        // The figure, facing front.
        void Part(float x0, float x1, float y0, float y1, float bottom, float top) =>
            Add(blocks, Local(f, x0, x1, y0, y1), p + bottom, p + top, BlockKind.Monument, stone);
        Part(-6.5f, 6.5f, -4.5f, 4.5f, -0.1f, 3f);
        Part(-6f, 6f, -4f, 4f, 3f, 12f);
        Part(-5.2f, 5.2f, -3.6f, 3.6f, 12f, 22f);
        Part(-4.6f, 4.6f, -3.2f, 3.2f, 22f, 30f);
        Part(-4.8f, 4.8f, -3f, 3f, 30f, 40f);
        Part(-6.9f, 6.9f, -3.2f, 3.2f, 40f, 43f);
        foreach (float side in new[] { -1f, 1f })
        {
            Part(side * 6f - 1.3f, side * 6f + 1.3f, -1.6f, 1.6f, 18f, 42f);
            Part(side * 6f - 1.5f, side * 6f + 1.5f, -1.4f, 2.2f, 15f, 18.1f);
        }

        Part(-1.6f, 1.6f, -1.6f, 1.6f, 42.9f, 45f);
        Part(-2.6f, 2.6f, -2.4f, 2.8f, 45f, 51f);
        Part(-3.2f, 3.2f, -3.4f, 2.2f, 46f, 52.5f);
        Add(blocks, Local(f, -2.1f, 2.1f, 2.83f, 2.95f), p + 48f, p + 49.1f, BlockKind.Sign, rng.Chance(0.5f) ? ColdLight : BeaconRed);

        // Lights at the pedestal's corners, shining up.
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sy in new[] { -1f, 1f })
        {
            Add(blocks, Local(f, sx * 9.5f - 0.5f, sx * 9.5f + 0.5f, sy * 9.5f - 0.5f, sy * 9.5f + 0.5f), p, p + 0.5f, BlockKind.Sign, WarmLight);
        }

        // Round the square: lamps with warm light, trees, incense burners.
        int around = 20;
        for (int k = 0; k < around; k++)
        {
            float a = f.Yaw + (k + 0.5f) * MathF.PI * 2f / around;
            var at = f.Center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * (MathF.Min(h.X, h.Y) - 4f);
            if (k % 3 == 0) AddPlanter(blocks, at, 1.1f, a, ref rng);
            else if (k % 3 == 1) AddLamp(blocks, at, a, WarmLight, 4f);
            else Stand(blocks, new Obb2(at, new Vector2(0.5f), a), 1f, BlockKind.Monument, Bronze);
        }
    }

    // ---- the skyliner

    /// <summary>
    /// A crashed skyliner, 150 m long, broken in three and lying across its ground: each piece slices of stacked hull
    /// layers (widest at the middle, tapering to nose and tail), sunk a little and turned a little; ribs sticking out
    /// of the breaks, a tail fin and stabilizers, a nav light. Shacks built against it, neon on its flanks, rubble
    /// and wreckage round it.
    /// </summary>
    private void AddSkyliner(List<Block> blocks, Megastructure m)
    {
        var rng = new Rng(Hash(m.Id, Salt.Landmarks, 1));
        var f = m.Site;
        var h = f.HalfExtents;
        const byte Rust = 3, Dark = 1;    // hull and unlit portholes (Machine colors)
        float half = h.X - 8f;
        float[] profile = { 6f, 10f, 12.5f, 13.5f, 13f, 11.5f, 8.5f, 4.5f };
        const float Layer = 3.2f, Slice = 8f;
        float Taper(float u) => MathF.Max(0.3f, MathF.Pow(MathF.Max(0f, 1f - u * u / (half * half)), 0.45f));

        // Where the hull broke: three pieces with gaps between.
        float b1 = -half + half * 2f * rng.Range(0.28f, 0.36f), b2 = b1 + half * 2f * rng.Range(0.3f, 0.38f);
        var pieces = new[] { (-half, b1 - 3.5f), (b1 + 3.5f, b2 - 3f), (b2 + 3f, half) };
        Obb2 tailFrame = default;
        float tailTop = 0f;
        for (int pi = 0; pi < 3; pi++)
        {
            var (u0, u1) = pieces[pi];
            float mid = (u0 + u1) * 0.5f;
            var frame = new Obb2(f.ToWorld(new Vector2(mid, rng.Range(-3f, 3f))), Vector2.One, f.Yaw + rng.Range(-0.07f, 0.07f));
            float sink = rng.Range(1f, 3.5f);
            int slices = Math.Max(1, (int)MathF.Round((u1 - u0) / Slice));
            float len = (u1 - u0) / slices;
            var layerBottoms = new List<float>();
            for (int k = 0; k < slices; k++)
            {
                float x0 = u0 - mid + k * len, x1 = x0 + len;
                float t = Taper((x0 + x1) * 0.5f + mid);
                bool broken = (k == 0 && pi > 0) || (k == slices - 1 && pi < 2);
                int layers = broken ? profile.Length - rng.Range(1, 4) : profile.Length;
                var slab = Local(frame, x0, x1, -profile[3] * t, profile[3] * t);
                float bottom = Terrain.RangeUnder(slab).Low - sink - 2f;
                layerBottoms.Add(bottom);
                int top = 0;
                for (int l = 0; l < layers; l++)
                {
                    float w = profile[l] * t;
                    if (w < 1.2f) break;
                    Add(blocks, Local(frame, x0, x1, -w, w), bottom + l * Layer, bottom + (l + 1) * Layer, BlockKind.Machine, Rust);
                    top = l + 1;
                }

                // Portholes along both flanks of the fourth and sixth decks, some lit.
                foreach (int l in new[] { 3, 5 })
                {
                    if (l >= top) continue;
                    float w = profile[l] * t;
                    for (float x = x0 + 1.5f; x < x1 - 0.9f; x += 2.5f)
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float y0 = side > 0f ? w + 0.03f : -w - 0.1f;
                        bool lit = rng.Chance(0.4f);
                        Add(blocks, Local(frame, x - 0.4f, x + 0.4f, y0, y0 + 0.07f), bottom + l * Layer + 1.1f, bottom + l * Layer + 2f,
                            lit ? BlockKind.Sign : BlockKind.Machine, lit ? WarmLight : Dark);
                    }
                }

                // Neon on a flank, now and then.
                if (!broken && top > 4 && rng.Chance(0.3f))
                {
                    float sw = profile[4] * t, y0 = rng.Chance(0.5f) ? sw + 0.03f : -sw - 0.15f;
                    Add(blocks, Local(frame, x0 + 1f, x1 - 1f, y0, y0 + 0.12f), bottom + 4f * Layer + 0.6f, bottom + 4f * Layer + 2.4f, BlockKind.Sign, (byte)rng.Range(0, 5));
                }

                if (broken)
                {
                    // Ribs out of the break.
                    float face = k == 0 ? x0 : x1, dir = k == 0 ? -1f : 1f;
                    for (int l = 1; l < top; l += 2)
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float w = profile[l] * t - 0.4f;
                        float ra = face, rb = face + dir * rng.Range(2f, 4.5f);
                        Add(blocks, Local(frame, MathF.Min(ra, rb), MathF.Max(ra, rb), side * w - 0.2f, side * w + 0.2f),
                            bottom + (l + 0.5f) * Layer - 0.2f, bottom + (l + 0.5f) * Layer + 0.2f, BlockKind.Ledge);
                    }
                }

                if (pi == 2 && k == slices - 2)
                {
                    tailFrame = Local(frame, x0, x1, -1f, 1f);
                    tailTop = bottom + top * Layer;
                }
            }

            // Shacks against its flanks.
            for (float x = u0 - mid + 4f; x < u1 - mid - 4f; x += rng.Range(5f, 9f))
            {
                float side = rng.Chance(0.5f) ? 1f : -1f;
                float t = Taper(x + mid), w = profile[0] * t;
                var shack = Local(frame, x - 1.6f, x + 1.6f, side > 0f ? w : -w - 3f, side > 0f ? w + 3f : -w);
                // Its roof clear of the hull's decks overhanging it (never in the plane of one).
                var (low, high) = Terrain.RangeUnder(shack);
                float roof = high + PavingLift + 2.6f;
                foreach (float b in layerBottoms)
                for (int l = 0; l <= profile.Length; l++)
                {
                    if (MathF.Abs(roof - (b + l * Layer)) < 0.05f) roof = b + l * Layer - 0.1f;
                }

                Add(blocks, shack, low - 0.15f, roof, BlockKind.Shack, (byte)rng.Range(0, 6));
            }
        }

        // The tail fin and its light, the stabilizers.
        if (tailTop > 0f)
        {
            var fin = new Obb2(tailFrame.Center, new Vector2(3.4f, 0.4f), tailFrame.Yaw);
            Add(blocks, fin, tailTop - 0.1f, tailTop + 14f, BlockKind.Ledge);
            AddBeacon(blocks, fin.Center, fin.Yaw, tailTop + 14f, 0f, onTop: true);
            Add(blocks, new Obb2(tailFrame.Center, new Vector2(3f, profile[3] + 7f), tailFrame.Yaw), tailTop - 8f, tailTop - 7.4f, BlockKind.Ledge);
        }

        // Rubble and wreckage round it.
        int heaps = rng.Range(8, 15);
        for (int i = 0; i < heaps; i++)
        {
            var at = f.ToWorld(new Vector2(rng.Range(-h.X + 3f, h.X - 3f), rng.Chance(0.5f) ? rng.Range(-h.Y + 2f, -h.Y * 0.55f) : rng.Range(h.Y * 0.55f, h.Y - 2f)));
            var heap = new Obb2(at, new Vector2(rng.Range(1f, 2.5f), rng.Range(0.8f, 2f)), f.Yaw + rng.Range(-0.8f, 0.8f));
            float floor = Terrain.RangeUnder(heap).Low - 0.3f;
            Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.5f, 1.8f), rng.Chance(0.6f) ? BlockKind.Rubble : BlockKind.Wreck, (byte)rng.Range(0, 6));
        }
    }
}
