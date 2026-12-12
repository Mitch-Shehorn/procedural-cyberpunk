using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Places to find: courtyards behind the street, reached through a passage under the building in front.
public sealed partial class CityGenerator
{
    /// <summary>
    /// A yard behind the street, reached through the passage under the building in front: a tree in a
    /// planter, a small altar, a basketball hoop on a painted court or a noodle stand with stools; benches along
    /// the sides, vending machines, washing or lanterns hung across. The way in from the passage stays clear.
    /// </summary>
    private void AddCourtyard(List<Block> blocks, PlaceSite p, Obb2 frame, ref Rng rng, DistrictType district)
    {
        var h = frame.HalfExtents;
        float entry = frame.ToLocal(p.Entry).X;
        float cx = Math.Clamp(entry > 0f ? entry - 3.6f : entry + 3.6f, -h.X + 3f, h.X - 3f);
        if (MathF.Abs(cx - entry) < 3f) cx = entry; // too narrow to step aside: the feature stands at the back, in line
        float cy = MathF.Abs(cx - entry) < 3f ? -h.Y + 3f : -h.Y * 0.25f;

        switch (p.Variant)
        {
            case AltarCourtyard:
            {
                // A small altar against the back.
                float back = -h.Y + 0.9f;
                var platform = Local(frame, cx - 1.2f, cx + 1.2f, back - 0.5f, back + 0.5f);
                var (low, high) = Terrain.RangeUnder(platform);
                float hp = high + 0.4f;
                Add(blocks, platform, low - 0.2f, hp, BlockKind.Monument, Concrete);
                Add(blocks, Local(frame, cx - 0.7f, cx + 0.7f, back - 0.35f, back + 0.15f), hp, hp + 1f, BlockKind.Monument, Lacquer);
                Add(blocks, Local(frame, cx - 0.5f, cx + 0.5f, back + 0.2f, back + 0.4f), hp, hp + 0.25f, BlockKind.Sign, WarmLight);
                Add(blocks, Local(frame, cx - 0.85f, cx + 0.85f, back - 0.45f, back + 0.3f), hp + 1f, hp + 1.18f, BlockKind.Monument, DarkRoof);
                cy = back;
                break;
            }
            case HoopCourtyard:
            {
                // A hoop against the back over a painted patch of court.
                float courtTop = MathF.Min(-h.Y + 6.4f, h.Y - 1f);
                Pave(blocks, Local(frame, cx - 3f, cx + 3f, -h.Y + 0.4f, courtTop), CourtPaving);
                AddHoop(blocks, frame.ToWorld(new Vector2(cx, -h.Y + 0.5f)), frame.AxisZ);
                cy = -h.Y + 1f;
                break;
            }
            case NoodleCourtyard:
            {
                // A noodle stand at the back, stools in front of it, lanterns strung over.
                cy = -h.Y + 2.2f;
                AddStall(blocks, frame, cx, -h.Y + 1.6f, 1f, ref rng);
                byte stools = (byte)rng.Range(0, 6);
                foreach (float x in new[] { cx - 0.8f, cx, cx + 0.8f })
                {
                    var stool = Local(frame, x - 0.17f, x + 0.17f, -h.Y + 2.83f, -h.Y + 3.17f);
                    var (low, high) = Terrain.RangeUnder(stool);
                    Add(blocks, stool, low - 0.1f, high + PavingLift + 0.45f, BlockKind.Stall, stools);
                }

                AddLanternString(blocks, frame, -h.Y + 3.8f, h.X - 0.15f, ref rng);
                break;
            }
            default:
                Pave(blocks, Local(frame, cx - 2.2f, cx + 2.2f, cy - 2.2f, cy + 2.2f), BrickPaving);
                AddPlanter(blocks, frame.ToWorld(new Vector2(cx, cy)), 1.2f, frame.Yaw, ref rng, 1.15f);
                break;
        }

        // Vending machines against the side away from the way in, faces lit.
        float away = entry > 0f ? -1f : 1f;
        bool machines = h.X >= 3.5f && h.Y >= 5.5f && rng.Chance(0.45f);
        if (machines)
        {
            float yv = h.Y - 4.2f;
            foreach (float dy in new[] { -0.47f, 0.47f })
            {
                var box = Between(frame, away * (h.X - 0.1f), away * (h.X - 0.9f), yv + dy - 0.45f, yv + dy + 0.45f);
                var (low, high) = Terrain.RangeUnder(box);
                Add(blocks, box, low - 0.1f, high + 1.9f, BlockKind.Machine, (byte)rng.Range(0, 6));
                Add(blocks, Between(frame, away * (h.X - 0.92f), away * (h.X - 0.96f), yv + dy - 0.35f, yv + dy + 0.35f), high + 0.7f, high + 1.7f,
                    BlockKind.Sign, (byte)rng.Range(0, 6));
            }
        }

        // Benches along the sides, facing in.
        foreach (float sx in new[] { -1f, 1f })
        {
            if (!rng.Chance(0.7f) || h.X < 3.5f || (machines && sx == away)) continue;
            float y = rng.Range(-h.Y + 3f, MathF.Max(-h.Y + 3.05f, h.Y - 3.5f));
            AddBench(blocks, frame.ToWorld(new Vector2(sx * (h.X - 0.6f), y)), frame.Yaw + (sx > 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f));
        }

        // Washing lines (or lanterns) across the yard, above head height, clear of what stands in it.
        int lines = rng.Range(1, 4);
        for (int i = 0; i < lines; i++)
        {
            float y = rng.Range(-h.Y + 3.5f, MathF.Max(-h.Y + 3.55f, h.Y - 1.2f));
            if (MathF.Abs(y - cy) < 3f) continue;
            float reach = h.X - 0.15f;
            if (rng.Chance(0.35f))
            {
                AddLanternString(blocks, frame, y, reach, ref rng);
                continue;
            }

            var strip = Local(frame, -reach, reach, y - 0.3f, y + 0.3f);
            var (low, high) = Terrain.RangeUnder(strip);
            float line = high + 2.62f;
            foreach (float sx in new[] { -reach, reach })
            {
                Add(blocks, Local(frame, sx - 0.06f, sx + 0.06f, y - 0.06f, y + 0.06f), low - 0.1f, line + 0.2f, BlockKind.Column);
            }

            Add(blocks, Local(frame, -reach, reach, y - 0.015f, y + 0.015f), line, line + 0.04f, BlockKind.Railing);
            for (float x = -reach + 0.5f; x < reach - 0.6f; x += rng.Range(0.9f, 1.6f))
            {
                // Each piece stops short of the far post (never flush with it).
                float w = MathF.Min(rng.Range(0.25f, 0.45f), (reach - 0.12f - x) * 0.5f);
                Add(blocks, Local(frame, x, x + w * 2f, y - 0.02f, y + 0.02f), line - rng.Range(0.35f, 0.6f), line + 0.03f, BlockKind.Awning, (byte)rng.Range(0, 6));
                x += w * 2f;
            }
        }

        // A market courtyard keeps a stall in a corner.
        if (district == DistrictType.Market && h.X >= 4.5f && h.Y >= 5f && p.Variant != NoodleCourtyard)
        {
            float sx = entry > 0f ? -h.X + 1.6f : h.X - 1.6f;
            AddStall(blocks, frame, sx, h.Y - 1.6f, -1f, ref rng);
        }
    }
}
