using System.Numerics;
using static Deniable.Generation.DeterministicHash;

namespace Deniable.Generation;

// Stage 2, massing: what each building looks like. Every district builds its own forms:
//   - Corp Core: setback towers and ziggurats on concrete forecourts (Blade Runner, Dredd);
//   - Residential: brutalist slabs on pilotis and gallery blocks with balcony bands;
//   - Market: narrow shophouses with awnings and neon blade signs;
//   - Industrial: sawtooth sheds in fenced yards of containers and tanks, with chimney stacks;
//   - Slag: ruins with broken walls and rubble, shanties of shacks.
//
// PlanBuilding decides a lot's building from the lot alone (cached with its verdict), so every
// column agrees on its form and on the part solid at ground level (the ground is left out only
// there). AddBuilding turns the plan into blocks for the column owning the lot.
public sealed partial class CityGenerator
{
    private const float GalleryDepth = 1.3f, GalleryHeight = 1.1f;
    private const float AwningDepth = 2.2f, AwningClearance = 3f;

    /// <summary>The building a surviving lot gets: its form, base, heights and front.</summary>
    private BuildingMass PlanBuilding(LotCandidate lot)
    {
        var footprint = lot.Footprint.Shrink(BuildingInset);
        var district = Districts.GetDistrict(lot.Footprint.Center.X, lot.Footprint.Center.Y);
        var profile = DistrictProfile.For(district);
        bool frontage = lot.Rank != BackLotRank;

        // The height roll is the one buildings always had (same stream), so forms change shapes, not heights.
        var rng = new Rng(Hash(lot.Id, Salt.Buildings));
        rng.Chance(OpenLotChance); // the roll that left some lots open (see UseOf)
        float height = rng.Chance(profile.TowerChance)
            ? rng.Range(profile.MaxHeight, profile.TowerMaxHeight)
            : rng.Range(profile.MinHeight, profile.MaxHeight);

        var shape = new Rng(Hash(lot.Id, Salt.BuildingForm));
        float roll = shape.NextFloat();
        float width = footprint.HalfExtents.X * 2f, depth = footprint.HalfExtents.Y * 2f;
        var form = district switch
        {
            DistrictType.CorpCore => roll < 0.2f && width >= 20f && depth >= 18f ? BuildingForm.Ziggurat
                : roll < 0.75f ? BuildingForm.SetbackTower : BuildingForm.Box,
            DistrictType.Residential => roll < 0.35f && depth >= 10f && height >= 12f ? BuildingForm.SlabOnPilotis
                : roll < 0.7f && frontage ? BuildingForm.GalleryBlock
                : roll < 0.85f ? BuildingForm.SetbackTower : BuildingForm.Box,
            DistrictType.Market => roll < 0.85f ? BuildingForm.Shophouse : BuildingForm.Box,
            // A shed needs room: at least 14 m by 9 m after its side lanes and its yard.
            DistrictType.Industrial => roll < 0.85f && width >= 16.8f && depth >= 14f ? BuildingForm.Shed : BuildingForm.Box,
            _ => roll < 0.35f && width >= 8f ? BuildingForm.Ruin : roll < 0.6f && width >= 7f && depth >= 7f ? BuildingForm.Shanty : BuildingForm.Box,
        };

        // Corporate towers stand back from the street behind a concrete forecourt.
        if (district == DistrictType.CorpCore && frontage && depth > 20f)
        {
            float forecourt = MathF.Min(shape.Range(4f, 10f), depth - 16f);
            footprint = TrimFront(footprint, lot.Front, forecourt);
        }

        Obb2? solid = form switch
        {
            BuildingForm.SlabOnPilotis => PilotisCore(footprint),
            BuildingForm.Shed => ShedBody(footprint, lot.Front, shape.Range(0.6f, 0.8f)),
            BuildingForm.Ruin => RuinBody(footprint, shape.Range(0.6f, 0.85f), shape.Chance(0.5f)),
            BuildingForm.Shanty => null,
            _ => footprint,
        };

        // A slab on pilotis spans its whole lot, so it must clear the highest ground anywhere under it.
        var (baseLow, baseHigh) = Terrain.RangeUnder(form == BuildingForm.SlabOnPilotis ? footprint : solid ?? footprint);
        float headroom = MathF.Floor((Config.BandTop(Config.MaxBand) - baseHigh) / Config.FloorHeight) * Config.FloorHeight;
        height = MathF.Max(MathF.Min(Snap(height, Config.FloorHeight), headroom), Config.FloorHeight);
        float solidHeight = height;

        switch (form)
        {
            case BuildingForm.SetbackTower when height < 24f || width < 14f || depth < 14f:
            case BuildingForm.Ziggurat when height < 16f:
            case BuildingForm.GalleryBlock when height < 12f:
                form = BuildingForm.Box;
                break;
            case BuildingForm.SetbackTower:
                solidHeight = Config.FloorHeight * shape.Range(2, 5);
                break;
            case BuildingForm.Ziggurat:
                // Tiers of two or three floors, each stepping in, until the top is too small.
                int tierFloors = shape.Range(2, 4);
                float step = shape.Range(2.5f, 4f);
                int tiers = 1;
                while (tiers < 12 && MathF.Min(width, depth) * 0.5f - tiers * step >= 4f && (tiers + 1) * tierFloors * Config.FloorHeight <= headroom) tiers++;
                height = tiers * tierFloors * Config.FloorHeight;
                solidHeight = tierFloors * Config.FloorHeight;
                break;
            case BuildingForm.Shophouse:
                height = MathF.Min(height, Config.FloorHeight * 5f);
                break;
            case BuildingForm.Shed:
                // Warehouse eaves: 9 to 15 m, whatever the district's height roll said.
                height = MathF.Min(Snap(shape.Range(9f, 15f), 0.5f), headroom - SawtoothRise) + SawtoothRise;
                solidHeight = height - SawtoothRise;
                break;
            case BuildingForm.Ruin:
                solidHeight = MathF.Max(Config.FloorHeight, Snap(height * shape.Range(0.4f, 0.7f), Config.FloorHeight));
                height = MathF.Min(solidHeight + shape.Range(2f, 8f), headroom);
                break;
            case BuildingForm.Shanty:
                height = ShackHeight * 2f;
                solidHeight = 0f;
                break;
        }

        // A passage through the ground floor to a courtyard behind (a slab on pilotis is open underneath already).
        bool passage = frontage && form != BuildingForm.SlabOnPilotis && lot.Partner is not null && IsCourtyard(PartnerOf(lot));

        return new BuildingMass(footprint, height, lot.Id, baseLow - FoundationDepth, baseHigh, form, solid, solidHeight, lot.Front, frontage,
            passage);
    }

    private const float SawtoothRise = 2.5f, ShackHeight = 2.8f;

    /// <summary>A box cut back from the side facing <paramref name="front"/> by <paramref name="amount"/>.</summary>
    private static Obb2 TrimFront(Obb2 box, Vector2 front, float amount)
    {
        float f = FrontSign(box, front);
        var h = box.HalfExtents;
        return Local(box, -h.X, h.X, f > 0f ? -h.Y : -h.Y + amount, f > 0f ? h.Y - amount : h.Y);
    }

    /// <summary>The stair core at one end of a slab on pilotis: its only solid ground floor.</summary>
    private static Obb2 PilotisCore(Obb2 footprint)
    {
        var h = footprint.HalfExtents;
        return Local(footprint, h.X - MathF.Min(5f, h.X), h.X, -h.Y, h.Y);
    }

    /// <summary>A shed filling the back of its yard, a share of the depth deep, with a lane down each side wide enough to walk.</summary>
    private static Obb2 ShedBody(Obb2 footprint, Vector2 front, float share)
    {
        float f = FrontSign(footprint, front);
        var h = footprint.HalfExtents;
        float d = h.Y * 2f * share;
        // 0.3 m in from the back edge too, so its back wall never shares a plane with the fence's ends.
        return f > 0f ? Local(footprint, -h.X + 1.4f, h.X - 1.4f, -h.Y + 0.3f, -h.Y + d) : Local(footprint, -h.X + 1.4f, h.X - 1.4f, h.Y - d, h.Y - 0.3f);
    }

    /// <summary>The standing part of a ruin: a share of the width at one end.</summary>
    private static Obb2 RuinBody(Obb2 footprint, float share, bool leftEnd)
    {
        var h = footprint.HalfExtents;
        float w = h.X * 2f * share;
        return leftEnd ? Local(footprint, -h.X, -h.X + w, -h.Y, h.Y) : Local(footprint, h.X - w, h.X, -h.Y, h.Y);
    }

    // ---- geometry

    private void AddBuilding(List<Block> blocks, BuildingMass b)
    {
        int first = blocks.Count;
        AddBuildingForm(blocks, b);
        if (b.Passage) CutPassage(blocks, first, b);
    }

    private void AddBuildingForm(List<Block> blocks, BuildingMass b)
    {
        var rng = new Rng(Hash(b.Id, Salt.BuildingForm, 1));
        byte shade = (byte)rng.Range(0, 4);
        switch (b.Form)
        {
            case BuildingForm.SetbackTower: AddSetbackTower(blocks, b, ref rng, shade); break;
            case BuildingForm.Ziggurat: AddZiggurat(blocks, b, ref rng, shade); break;
            case BuildingForm.SlabOnPilotis: AddSlabOnPilotis(blocks, b, shade); break;
            case BuildingForm.GalleryBlock:
                Add(blocks, b.Footprint, b.BaseLow, b.Roof, BlockKind.Building, shade);
                if (b.Frontage) AddGalleries(blocks, b, b.Footprint, b.BaseHigh + 2f * Config.FloorHeight);
                break;
            case BuildingForm.Shophouse: AddShophouse(blocks, b, ref rng, shade); break;
            case BuildingForm.Shed: AddShedYard(blocks, b, ref rng); break;
            case BuildingForm.Ruin: AddRuin(blocks, b, ref rng, shade); break;
            case BuildingForm.Shanty: AddShanty(blocks, b, ref rng); break;
            default:
                Add(blocks, b.Footprint, b.BaseLow, b.Roof, BlockKind.Building, shade);
                if (b.Frontage && Districts.GetDistrict(b.Footprint.Center.X, b.Footprint.Center.Y) == DistrictType.Slag && rng.Chance(0.3f))
                {
                    AddBladeSign(blocks, b, b.Footprint, ref rng, b.BaseHigh + Config.FloorHeight * 1.2f);
                }

                break;
        }
    }

    /// <summary>A podium, a shaft stepping in once or twice, and a crown, sometimes with a mast or a billboard.</summary>
    private void AddSetbackTower(List<Block> blocks, BuildingMass b, ref Rng rng, byte shade)
    {
        var h = b.Footprint.HalfExtents;
        float podiumTop = b.SolidTop;
        Add(blocks, b.Footprint, b.BaseLow, podiumTop, BlockKind.Building, shade);

        float crown = Config.FloorHeight * rng.Range(1, 3);
        float shaftTop = b.Roof - crown;
        float ix = MathF.Max(2f, h.X * rng.Range(0.15f, 0.3f)), iy = MathF.Max(2f, h.Y * rng.Range(0.15f, 0.3f));
        var shaft = Local(b.Footprint, -h.X + ix, h.X - ix, -h.Y + iy, h.Y - iy);

        // A second setback two thirds of the way up, if the tower is tall enough to show it.
        float split = Snap(podiumTop + (shaftTop - podiumTop) * rng.Range(0.55f, 0.75f), Config.FloorHeight);
        if (shaftTop - podiumTop >= 32f && split > podiumTop && split < shaftTop)
        {
            Add(blocks, shaft, podiumTop, split, BlockKind.Building, shade);
            var sh = shaft.HalfExtents;
            shaft = Local(shaft, -sh.X * 0.82f, sh.X * 0.82f, -sh.Y * 0.82f, sh.Y * 0.82f);
            Add(blocks, shaft, split, shaftTop, BlockKind.Building, shade);
        }
        else
        {
            Add(blocks, shaft, podiumTop, shaftTop, BlockKind.Building, shade);
        }

        var s = shaft.HalfExtents;
        var crownBox = Local(shaft, -s.X * 0.6f, s.X * 0.6f, -s.Y * 0.6f, s.Y * 0.6f);
        Add(blocks, crownBox, shaftTop, b.Roof, BlockKind.Building, shade);

        float mast = rng.Range(8f, 22f);
        if (rng.Chance(0.4f) && b.Roof + mast <= Config.BandTop(Config.MaxBand))
        {
            Add(blocks, Local(crownBox, -0.35f, 0.35f, -0.35f, 0.35f), b.Roof, b.Roof + mast, BlockKind.Stack);
        }

        // A billboard on the shaft's street face, above the podium.
        if (b.Frontage && rng.Chance(0.3f) && shaftTop - podiumTop > 16f)
        {
            float f = FrontSign(shaft, b.Front);
            float halfWidth = MathF.Min(s.X * 0.7f, rng.Range(3f, 5f));
            float bottom = podiumTop + rng.Range(4f, MathF.Max(4.5f, shaftTop - podiumTop - 14f));
            float y = f * (s.Y + 0.2f);
            Add(blocks, Local(shaft, -halfWidth, halfWidth, y - 0.2f, y + 0.2f), bottom, MathF.Min(bottom + rng.Range(8f, 14f), shaftTop - 1f),
                BlockKind.Sign, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>Tiers stepping in toward the top: the corporate pyramid.</summary>
    private void AddZiggurat(List<Block> blocks, BuildingMass b, ref Rng rng, byte shade)
    {
        float tier = b.SolidHeight;
        int tiers = (int)MathF.Round(b.Height / tier);
        var h = b.Footprint.HalfExtents;
        float step = MathF.Min(h.X, h.Y) * 0.5f / (tiers + 1);
        for (int t = 0; t < tiers; t++)
        {
            float inset = t * step;
            var box = Local(b.Footprint, -h.X + inset, h.X - inset, -h.Y + inset, h.Y - inset);
            Add(blocks, box, t == 0 ? b.BaseLow : b.BaseHigh + t * tier, b.BaseHigh + (t + 1) * tier, BlockKind.Building, shade);
        }

        float top = MathF.Min(h.X, h.Y) - tiers * step;
        if (rng.Chance(0.5f) && b.Roof + 12f <= Config.BandTop(Config.MaxBand))
        {
            Add(blocks, Local(b.Footprint, -top * 0.3f, top * 0.3f, -top * 0.3f, top * 0.3f), b.Roof, b.Roof + 12f, BlockKind.Stack);
        }
    }

    /// <summary>A slab raised one floor on columns, a stair core at one end, galleries along its front.</summary>
    private void AddSlabOnPilotis(List<Block> blocks, BuildingMass b, byte shade)
    {
        var h = b.Footprint.HalfExtents;
        float slabBottom = b.BaseHigh + Config.FloorHeight;
        Add(blocks, b.Base!.Value, b.BaseLow, slabBottom, BlockKind.Building, shade);
        Add(blocks, b.Footprint, slabBottom, b.Roof, BlockKind.Building, shade);

        // Columns about every 6 m along both long faces, clear of the core.
        float coreStart = h.X - MathF.Min(5f, h.X);
        int count = Math.Max(2, (int)MathF.Round((coreStart + h.X) / 6f) + 1);
        for (int i = 0; i < count; i++)
        {
            float x = -h.X + 0.45f + (coreStart - 0.9f - (-h.X + 0.45f)) * i / (count - 1);
            foreach (float y in new[] { -h.Y + 0.45f, h.Y - 0.45f })
            {
                Add(blocks, Local(b.Footprint, x - 0.4f, x + 0.4f, y - 0.4f, y + 0.4f), b.BaseLow, slabBottom, BlockKind.Column);
            }
        }

        if (b.Frontage) AddGalleries(blocks, b, b.Footprint, slabBottom + Config.FloorHeight);
    }

    /// <summary>Solid balcony bands along the street face, one per floor from <paramref name="from"/> up.</summary>
    private void AddGalleries(List<Block> blocks, BuildingMass b, Obb2 face, float from)
    {
        float f = FrontSign(face, b.Front);
        var h = face.HalfExtents;
        float y0 = f * h.Y, y1 = f * (h.Y + GalleryDepth);
        for (float floor = from; floor + Config.FloorHeight <= b.Roof + 0.01f; floor += Config.FloorHeight)
        {
            Add(blocks, Local(face, -h.X, h.X, MathF.Min(y0, y1), MathF.Max(y0, y1)), floor - 0.1f, floor - 0.1f + GalleryHeight, BlockKind.Ledge);
        }
    }

    /// <summary>A narrow shop: an awning over the sidewalk, a lit fascia, blade signs, sometimes a shack on the roof.</summary>
    private void AddShophouse(List<Block> blocks, BuildingMass b, ref Rng rng, byte shade)
    {
        Add(blocks, b.Footprint, b.BaseLow, b.Roof, BlockKind.Building, shade);
        var h = b.Footprint.HalfExtents;
        if (b.Frontage)
        {
            float f = FrontSign(b.Footprint, b.Front);
            float y0 = f * h.Y, y1 = f * (h.Y + AwningDepth);
            var cover = Local(b.Footprint, -h.X + 0.3f, h.X - 0.3f, MathF.Min(y0, y1), MathF.Max(y0, y1));

            // Head room over the highest point of the sidewalk under it (streets climb along shop fronts).
            float sidewalk = float.MinValue;
            var c = cover.Corners();
            for (int k = 0; k < 4; k++)
            for (float t = 0f; t < 1f; t += 0.25f)
            {
                sidewalk = MathF.Max(sidewalk, Roads.StreetHeight(Vector2.Lerp(c[k], c[(k + 1) % 4], t)) - SidewalkDrop);
            }

            float awning = MathF.Max(sidewalk + AwningClearance, b.BaseHigh + 2.8f);
            Add(blocks, cover, awning, awning + 0.18f, BlockKind.Awning, (byte)rng.Range(0, 6));

            // The lit fascia above the awning, then blade signs up the front.
            float fy = f * (h.Y + 0.12f);
            Add(blocks, Local(b.Footprint, -h.X * 0.75f, h.X * 0.75f, fy - 0.12f, fy + 0.12f), awning + 0.35f, awning + 1.15f, BlockKind.Sign, (byte)rng.Range(0, 6));
            int signs = rng.Range(1, 3);
            for (int i = 0; i < signs; i++) AddBladeSign(blocks, b, b.Footprint, ref rng, awning + 1.5f, i, signs);
        }

        if (rng.Chance(0.4f) && h.X > 3f && h.Y > 3f)
        {
            float sx = MathF.Min(h.X - 0.8f, rng.Range(1.5f, 2.5f)), sy = MathF.Min(h.Y - 0.8f, rng.Range(1.5f, 2f));
            float cx = rng.Range(-h.X + 0.8f + sx, h.X - 0.8f - sx), cy = rng.Range(-h.Y + 0.8f + sy, h.Y - 0.8f - sy);
            Add(blocks, Local(b.Footprint, cx - sx, cx + sx, cy - sy, cy + sy), b.Roof, b.Roof + ShackHeight, BlockKind.Shack, (byte)rng.Range(0, 6));
        }
    }

    /// <summary>A vertical neon sign sticking out from the street face, starting at <paramref name="lowest"/>.</summary>
    /// <summary>A lit blade sign standing out from the front, somewhere up it.</summary>
    /// <remarks>With several signs up one front, each keeps to its own share of it (<paramref name="slot"/> of
    /// <paramref name="slots"/>), so no two overlap.</remarks>
    private void AddBladeSign(List<Block> blocks, BuildingMass b, Obb2 face, ref Rng rng, float lowest, int slot = 0, int slots = 1)
    {
        var h = face.HalfExtents;
        float tall = rng.Range(2.5f, 5f);
        float bottom = lowest + rng.Range(0f, 3f);
        float top = MathF.Min(bottom + tall, b.Roof - 0.5f);
        if (top - bottom < 1.5f || h.X < 1.5f) return;

        float f = FrontSign(face, b.Front);
        float share = (h.X * 2f - 1.6f) / slots, from = -h.X + 0.8f + share * slot;
        float x = slots == 1 ? rng.Range(from, from + share) : rng.Range(from + 0.25f, from + share - 0.25f);
        float y0 = f * h.Y, y1 = f * (h.Y + 1.4f);
        Add(blocks, Local(face, x - 0.15f, x + 0.15f, MathF.Min(y0, y1), MathF.Max(y0, y1)), bottom, top, BlockKind.Sign, (byte)rng.Range(0, 6));
    }

    /// <summary>A sawtooth shed at the back of a fenced yard, with containers or tanks, sometimes a chimney.</summary>
    private void AddShedYard(List<Block> blocks, BuildingMass b, ref Rng rng)
    {
        var shed = b.Base!.Value;
        float eaves = b.BaseHigh + b.SolidHeight;
        Add(blocks, shed, b.BaseLow, eaves, BlockKind.Shed);

        // Sawtooth roof: teeth across the shed, each rising to a glazed vertical face.
        var s = shed.HalfExtents;
        int teeth = Math.Max(1, (int)MathF.Round(s.X * 2f / 6f));
        for (int t = 0; t < teeth; t++)
        {
            float x0 = -s.X + s.X * 2f * t / teeth, x1 = -s.X + s.X * 2f * (t + 1) / teeth;
            var tooth = Local(shed, x0, x1, -s.Y, s.Y);
            // Corners (-x,-y), (+x,-y), (+x,+y), (-x,+y): low on the -x side, high on the +x side.
            blocks.Add(Block.Draped(tooth, new Vector4(eaves, eaves + SawtoothRise, eaves + SawtoothRise, eaves), SawtoothRise + 0.2f, BlockKind.Shed));
        }

        if (rng.Chance(0.35f) && b.Roof + 14f <= Config.BandTop(Config.MaxBand))
        {
            float x = rng.Chance(0.5f) ? -s.X + 1.6f : s.X - 1.6f;
            Add(blocks, Local(shed, x - 1f, x + 1f, -s.Y + 0.6f, -s.Y + 2.6f), b.BaseLow, b.Roof + rng.Range(10f, 24f), BlockKind.Stack);
        }

        // The yard: the rest of the lot, fenced, with a gate in the middle of the front.
        var h = b.Footprint.HalfExtents;
        float f = FrontSign(b.Footprint, b.Front);
        float yardNear = f * h.Y, yardFar = shed.ToLocalY(b.Footprint, f);
        AddFence(blocks, b.Footprint, b.Front, gate: 6f);

        float yardLow = MathF.Min(yardNear, yardFar), yardHigh = MathF.Max(yardNear, yardFar);
        if (yardHigh - yardLow < 5f) return;

        if (rng.Chance(0.4f))
        {
            // One to three tanks along one side of the yard.
            float radius = MathF.Min(rng.Range(2.5f, 4f), (yardHigh - yardLow) * 0.5f - 1f);
            if (radius < 1.5f) return;
            int count = rng.Range(1, 4);
            float side = rng.Chance(0.5f) ? -1f : 1f;
            for (int i = 0; i < count; i++)
            {
                float x = side * (h.X - 1f - radius - i * (radius * 2f + 1f));
                if (MathF.Abs(x) < 4f + radius) break; // keep the lane from the gate clear
                var center = b.Footprint.ToWorld(new Vector2(x, (yardLow + yardHigh) * 0.5f));
                AddTank(blocks, center, radius, rng.Range(6f, 12f), b.Footprint.Yaw);
            }
        }
        else
        {
            // Container stacks along one side, clear of the lane from the gate.
            float side = rng.Chance(0.5f) ? -1f : 1f;
            float lane = 4f;
            float length = h.X - 1f - lane >= 12.4f ? 12.2f : 6.1f;
            if (h.X - 1f - lane < length) return;
            int rows = Math.Min(3, (int)((yardHigh - yardLow - 1f) / 2.8f));
            for (int r = 0; r < rows; r++)
            {
                float y = yardLow + 0.8f + r * 2.8f + 1.22f;
                float x = side * (h.X - 1f - length * 0.5f);
                var box = Local(b.Footprint, x - length * 0.5f, x + length * 0.5f, y - 1.22f, y + 1.22f);
                float floor = Terrain.RangeUnder(box).Low - 0.05f;
                int high = rng.Range(1, 4);
                for (int k = 0; k < high; k++)
                {
                    Add(blocks, box, floor + k * 2.6f, floor + (k + 1) * 2.6f, BlockKind.Container, (byte)rng.Range(0, 6));
                }
            }
        }
    }

    /// <summary>A storage tank: two square boxes turned 45° apart make an octagon.</summary>
    private void AddTank(List<Block> blocks, Vector2 center, float radius, float height, float yaw)
    {
        var square = new Obb2(center, new Vector2(radius * 0.924f), yaw);
        float floor = Terrain.RangeUnder(square).Low - 0.2f;
        Add(blocks, square, floor, floor + 0.2f + height, BlockKind.Tank);
        Add(blocks, new Obb2(center, new Vector2(radius * 0.924f), yaw + MathF.PI / 4f), floor, floor + 0.2f + height, BlockKind.Tank);
    }

    /// <summary>A fence around a lot just inside its edge, following the ground, with a gate in the middle of the front.</summary>
    /// <param name="top">Where given, every tile reaches up to it from below the ground (a fence round a level floor);
    /// otherwise tiles follow the ground, <paramref name="height"/> above it.</param>
    private void AddFence(List<Block> blocks, Obb2 lot, Vector2 front, float gate, float height = 2.4f, float? top = null)
    {
        const float Thickness = 0.12f;
        float Height = height;
        var c = lot.Corners();
        for (int k = 0; k < 4; k++)
        {
            var a = c[k];
            var b = c[(k + 1) % 4];
            var mid = (a + b) * 0.5f;
            bool isFront = Vector2.Dot(Vector2.Normalize(mid - lot.Center), front) > 0.7f;
            float length = Vector2.Distance(a, b);
            var along = (b - a) / length;
            int tiles = Math.Max(1, (int)MathF.Ceiling(length / MaxWallTile));
            for (int t = 0; t < tiles; t++)
            {
                float s0 = length * t / tiles, s1 = length * (t + 1) / tiles;
                if (isFront)
                {
                    // Leave the gate open: cut the tile where it reaches into the gap.
                    float g0 = length * 0.5f - gate * 0.5f, g1 = length * 0.5f + gate * 0.5f;
                    if (s1 > g0 && s0 < g1)
                    {
                        if (s0 < g0) AddFenceTile(a + along * s0, a + along * g0);
                        if (s1 > g1) AddFenceTile(a + along * g1, a + along * s1);
                        continue;
                    }
                }

                AddFenceTile(a + along * s0, a + along * s1);
            }
        }

        void AddFenceTile(Vector2 p, Vector2 q)
        {
            if (Vector2.Distance(p, q) < 0.2f) return;
            var inward = Vector2.Normalize(lot.Center - (p + q) * 0.5f);
            var piece = Obb2.AlongSegment(p + inward * (Thickness * 0.5f + 0.05f), q + inward * (Thickness * 0.5f + 0.05f), Thickness * 0.5f, 0f);
            if (top is { } level) blocks.Add(Block.FromFootprint(piece, Terrain.RangeUnder(piece).Low - 0.4f, level, BlockKind.Fence));
            else blocks.Add(Block.Draped(piece, Terrain.SurfaceAt, Height, Height + 0.4f, BlockKind.Fence));
        }
    }

    /// <summary>The standing part of a ruin, broken walls rising above it, rubble across the rest of the lot.</summary>
    private void AddRuin(List<Block> blocks, BuildingMass b, ref Rng rng, byte shade)
    {
        var body = b.Base!.Value;
        float top = b.SolidTop;
        Add(blocks, body, b.BaseLow, top, BlockKind.Building, shade);

        // Two or three stubs of wall along the body's edges, still standing above the collapse.
        var s = body.HalfExtents;
        int stubs = rng.Range(2, 4);
        for (int i = 0; i < stubs; i++)
        {
            float rise = MathF.Min(rng.Range(2f, 8f), b.Roof - top);
            if (rise < 0.5f) break;
            if (rng.Chance(0.5f))
            {
                float length = MathF.Min(s.X * 2f, rng.Range(3f, 7f));
                float x = rng.Range(-s.X + length * 0.5f, s.X - length * 0.5f);
                float y = rng.Chance(0.5f) ? s.Y - 0.25f : -s.Y + 0.25f;
                Add(blocks, Local(body, x - length * 0.5f, x + length * 0.5f, y - 0.25f, y + 0.25f), top - 0.1f, top + rise, BlockKind.Building, shade);
            }
            else
            {
                float length = MathF.Min(s.Y * 2f, rng.Range(3f, 7f));
                float y = rng.Range(-s.Y + length * 0.5f, s.Y - length * 0.5f);
                float x = rng.Chance(0.5f) ? s.X - 0.25f : -s.X + 0.25f;
                Add(blocks, Local(body, x - 0.25f, x + 0.25f, y - length * 0.5f, y + length * 0.5f), top - 0.1f, top + rise, BlockKind.Building, shade);
            }
        }

        // Rubble heaps across the open part of the lot.
        var h = b.Footprint.HalfExtents;
        var bodyCenter = b.Footprint.ToLocal(body.Center);
        float openFrom = bodyCenter.X < 0f ? bodyCenter.X + s.X + 0.4f : -h.X + 0.4f;
        float openTo = bodyCenter.X < 0f ? h.X - 0.4f : bodyCenter.X - s.X - 0.4f;
        if (openTo - openFrom < 2f) return;

        int heaps = rng.Range(3, 7);
        for (int i = 0; i < heaps; i++)
        {
            float hx = rng.Range(0.6f, 1.8f), hy = rng.Range(0.5f, 1.4f);
            float x = rng.Range(openFrom + hx, MathF.Max(openFrom + hx, openTo - hx));
            float y = rng.Range(-h.Y + hy + 0.3f, h.Y - hy - 0.3f);
            var heap = new Obb2(b.Footprint.ToWorld(new Vector2(x, y)), new Vector2(hx, hy), b.Footprint.Yaw + rng.Range(-0.6f, 0.6f));
            float floor = Terrain.RangeUnder(heap).Low - 0.3f;
            Add(blocks, heap, floor, floor + 0.3f + rng.Range(0.4f, 1.6f), BlockKind.Rubble);
        }
    }

    /// <summary>Shacks on a rough grid with lanes between, some stacked two high, all inside the lot even when turned a little.</summary>
    private void AddShanty(List<Block> blocks, BuildingMass b, ref Rng rng)
    {
        var h = b.Footprint.HalfExtents - new Vector2(0.4f);
        int nx = Math.Max(1, (int)MathF.Round(h.X * 2f / 4.5f)), ny = Math.Max(1, (int)MathF.Round(h.Y * 2f / 4.5f));
        float cw = h.X * 2f / nx, cd = h.Y * 2f / ny;
        for (int j = 0; j < ny; j++)
        for (int i = 0; i < nx; i++)
        {
            if (!rng.Chance(0.7f)) continue; // a gap: lanes and yards between the shacks

            float sx = cw * rng.Range(0.3f, 0.42f), sy = cd * rng.Range(0.3f, 0.42f);
            float x = -h.X + cw * (i + 0.5f) + rng.Range(-(cw * 0.5f - sx), cw * 0.5f - sx);
            float y = -h.Y + cd * (j + 0.5f) + rng.Range(-(cd * 0.5f - sy), cd * 0.5f - sy);
            var shack = new Obb2(b.Footprint.ToWorld(new Vector2(x, y)), new Vector2(sx, sy), b.Footprint.Yaw + rng.Range(-0.12f, 0.12f));
            float floor = Terrain.RangeUnder(shack).Low - 0.1f;
            float tall = rng.Range(2.4f, ShackHeight + 0.4f);
            Add(blocks, shack, floor, floor + tall, BlockKind.Shack, (byte)rng.Range(0, 6));
            if (rng.Chance(0.25f))
            {
                var upper = new Obb2(shack.Center, shack.HalfExtents * 0.8f, shack.Yaw + rng.Range(-0.1f, 0.1f));
                Add(blocks, upper, floor + tall, floor + tall + rng.Range(2.2f, 2.6f), BlockKind.Shack, (byte)rng.Range(0, 6));
            }
        }
    }
}

internal static class BuildingGeometryExtensions
{
    /// <summary>The local Y (in <paramref name="frame"/>) of this box's side facing <paramref name="side"/> (±1 along the frame's Y).</summary>
    public static float ToLocalY(this Obb2 box, Obb2 frame, float side)
    {
        var c = frame.ToLocal(box.Center);
        float extent = MathF.Abs(Vector2.Dot(frame.AxisZ, box.AxisZ)) * box.HalfExtents.Y + MathF.Abs(Vector2.Dot(frame.AxisZ, box.AxisX)) * box.HalfExtents.X;
        return c.Y + side * extent;
    }
}
