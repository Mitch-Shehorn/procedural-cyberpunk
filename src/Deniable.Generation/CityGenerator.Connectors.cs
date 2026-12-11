using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 3, connectors: catwalks between buildings, and the stairs other connectors use.
// Undercity entrances, also connectors, live in Entrances.cs.
public sealed partial class CityGenerator
{
    private void AddCatwalks(List<Block> blocks, List<BuildingMass> buildings, List<ParkingSite> parking, List<PlaceSite> places,
        List<Megastructure> megastructures)
    {
        const float minGap = 3f, maxGap = 14f, maxCenterDistance = 48f;

        for (int i = 0; i < buildings.Count; i++)
        {
            for (int j = i + 1; j < buildings.Count; j++)
            {
                var a = buildings[i];
                var b = buildings[j];
                // The walkway must clear both buildings' ground floors and stay a floor below the lower
                // of the parts standing on their whole bases (podiums, not the setback shafts above).
                float floorOfBoth = MathF.Max(a.BaseHigh, b.BaseHigh);
                float lowestRoof = MathF.Min(a.SolidTop, b.SolidTop);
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
                if (Blocked(start, end, a.Id, b.Id)) continue;

                // Not out of a street face hung with galleries, awnings or signs.
                var toB = Vector2.Normalize(cb - ca);
                if (HasStreetFace(a) && Vector2.Dot(toB, a.Front) > 0.5f || HasStreetFace(b) && Vector2.Dot(-toB, b.Front) > 0.5f) continue;

                int floors = (int)((lowestRoof - floorOfBoth - 4f) / Config.FloorHeight);
                float y = floorOfBoth + Config.FloorHeight * rng.Range(2, Math.Max(3, floors + 1));

                // Skip it if the ground between the buildings rises into the walkway.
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

        bool Blocked(Vector2 start, Vector2 end, ulong idA, ulong idB)
        {
            foreach (var o in buildings)
            {
                if (o.Id != idA && o.Id != idB && o.Footprint.IntersectsSegment(start, end, 1f)) return true;
            }

            foreach (var site in parking)
            {
                if (site.Kind == ParkingKind.Garage && site.Footprint.IntersectsSegment(start, end, 1f)) return true;
            }

            foreach (var m in megastructures)
            foreach (var zone in m.Zones)
            {
                if (zone.IntersectsSegment(start, end, 1f)) return true;
            }

            // Monuments, cranes and frames rise over places; courtyards and shrines stay low.
            foreach (var place in places)
            {
                if (place.Kind is not (PlaceKind.Courtyard or PlaceKind.Shrine) && place.Lot.IntersectsSegment(start, end, 1f)) return true;
            }

            return false;
        }
    }

    private static bool HasStreetFace(BuildingMass b) => b.Frontage && b.Form is BuildingForm.GalleryBlock or BuildingForm.SlabOnPilotis
        or BuildingForm.Shophouse or BuildingForm.SetbackTower or BuildingForm.Box;

    /// <summary>The fraction of the way from the box's center toward <paramref name="target"/> where the line exits the box.</summary>
    private static float ExitFraction(Obb2 box, Vector2 target)
    {
        var local = box.ToLocal(target);
        float tx = MathF.Abs(local.X) < 1e-6f ? float.MaxValue : box.HalfExtents.X / MathF.Abs(local.X);
        float tz = MathF.Abs(local.Y) < 1e-6f ? float.MaxValue : box.HalfExtents.Y / MathF.Abs(local.Y);
        return MathF.Min(tx, tz);
    }

    private const float StairRiser = 0.2f;
    private const float StairWallThickness = 0.25f;
    private const float StairWallHeight = 1f;

    /// <summary>
    /// A staircase from <paramref name="low"/> to <paramref name="high"/> over the axis-aligned
    /// <paramref name="run"/>, climbing toward <paramref name="climb"/>: about 20 cm risers, drawn
    /// as solid steps (<see cref="BlockKind.Stairs"/>), with solid side walls if asked.
    ///
    /// People walk on a smooth slope instead (a wedge of <paramref name="slopeKind"/>, solid but
    /// not drawn), since the player cannot climb steps. It is shifted half a tread toward the
    /// foot so it runs through the middle of every riser: the steps stand at most half a riser
    /// above or below it.
    /// </summary>
    private static void AddStairs(List<Block> blocks, Rect2 run, float low, float high, RampRise climb, BlockKind slopeKind, bool walls)
    {
        bool alongX = climb is RampRise.TowardPositiveX or RampRise.TowardNegativeX;
        float sign = climb is RampRise.TowardPositiveX or RampRise.TowardPositiveZ ? 1f : -1f;
        float length = alongX ? run.MaxX - run.MinX : run.MaxZ - run.MinZ;
        float foot = alongX ? (sign > 0f ? run.MinX : run.MaxX) : (sign > 0f ? run.MinZ : run.MaxZ);
        float acrossMin = alongX ? run.MinZ : run.MinX, acrossMax = alongX ? run.MaxZ : run.MaxX;

        int steps = Math.Max(1, (int)MathF.Round((high - low) / StairRiser));
        float tread = length / steps, riser = (high - low) / steps;

        // From a to b along the climb (0 at the foot), and c to d across it.
        Rect2 Span(float a, float b, float c, float d)
        {
            float p = foot + sign * a, q = foot + sign * b;
            return alongX
                ? new Rect2(MathF.Min(p, q), c, MathF.Max(p, q), d)
                : new Rect2(c, MathF.Min(p, q), d, MathF.Max(p, q));
        }

        blocks.Add(new Block(Aabb.FromRect(Span(-tread * 0.5f, length - tread * 0.5f, acrossMin, acrossMax), low, high), slopeKind, climb));

        float inset = walls ? StairWallThickness : 0f;
        for (int k = 0; k < steps; k++)
        {
            var step = Span(k * tread, (k + 1) * tread, acrossMin + inset, acrossMax - inset);
            blocks.Add(new Block(Aabb.FromRect(step, low, low + (k + 1) * riser), BlockKind.Stairs));
        }

        if (!walls) return;

        foreach (var (c, d) in new[] { (acrossMin, acrossMin + inset), (acrossMax - inset, acrossMax) })
        {
            var strip = Span(0f, length, c, d);
            blocks.Add(new Block(Aabb.FromRect(strip, low, low + StairWallHeight), BlockKind.StairWall));
            blocks.Add(new Block(Aabb.FromRect(strip, low + StairWallHeight, high + StairWallHeight), BlockKind.StairWall, climb));
        }
    }
}
