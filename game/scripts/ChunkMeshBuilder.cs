using System.Collections.Generic;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// Turns one chunk band of gray-box blocks into a mesh (one surface per material)
/// plus a static trimesh collider. Placeholder art until the modular kit exists.
/// </summary>
public static class ChunkMeshBuilder
{
    private static readonly Dictionary<(BlockKind, DistrictType), StandardMaterial3D> Materials = new();

    public static Node3D Build(ChunkData data)
    {
        var root = new Node3D { Name = $"Chunk_{data.Coord.X}_{data.Coord.Y}_{data.Coord.Z}" };
        if (data.Blocks.Count == 0) return root;

        var surfaces = new Dictionary<StandardMaterial3D, SurfaceTool>();
        foreach (var block in data.Blocks)
        {
            var material = MaterialFor(block.Kind, data.District);
            if (!surfaces.TryGetValue(material, out var tool))
            {
                tool = new SurfaceTool();
                tool.Begin(Mesh.PrimitiveType.Triangles);
                tool.SetMaterial(material);
                surfaces[material] = tool;
            }

            AddPrism(tool, block);
        }

        var mesh = new ArrayMesh();
        foreach (var tool in surfaces.Values) tool.Commit(mesh);

        root.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh });

        var shape = mesh.CreateTrimeshShape();
        shape.BackfaceCollision = true;
        var body = new StaticBody3D { Name = "Collision" };
        body.AddChild(new CollisionShape3D { Shape = shape });
        root.AddChild(body);

        return root;
    }

    /// <summary>
    /// A block as a solid with four footprint corners, each with its own top and underside
    /// height: a box, a wedge (ramp) or a sloped slab (road on a grade). The heights come
    /// from the generator (<see cref="Block.TopAt"/>, <see cref="Block.BottomAt"/>).
    /// </summary>
    private static void AddPrism(SurfaceTool tool, Block block)
    {
        // Footprint corners from the generator (already turned by the block's yaw), in local
        // order: (-x,-z), (+x,-z), (+x,+z), (-x,+z). Using the generator's own math keeps
        // the rendered shape identical to the one the layout rules were checked against.
        var footprint = block.Footprint;
        var corners = footprint.Corners();
        var center = new Vector3(footprint.Center.X, 0f, footprint.Center.Y);

        Vector3 Bottom(int i) => new(corners[i].X, block.BottomAt(i), corners[i].Y);
        Vector3 Top(int i) => new(corners[i].X, block.TopAt(i), corners[i].Y);
        bool HasHeight(int i) => block.TopAt(i) - block.BottomAt(i) > 1e-4f;

        // Underside (sloped for slabs); its normal always points down.
        var bottomNormal = (Bottom(2) - Bottom(0)).Cross(Bottom(1) - Bottom(3)).Normalized();
        if (bottomNormal.Y > 0f) bottomNormal = -bottomNormal;
        AddQuad(tool, bottomNormal, Bottom(0), Bottom(1), Bottom(2), Bottom(3));

        // Top (sloped for ramps and slabs); its normal always points up.
        var topNormal = (Top(2) - Top(0)).Cross(Top(1) - Top(3)).Normalized();
        if (topNormal.Y < 0f) topNormal = -topNormal;
        AddQuad(tool, topNormal, Top(0), Top(1), Top(2), Top(3));

        // Four sides. A side with no height at either corner (a wedge's thin edge) is skipped.
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            bool tallI = HasHeight(i), tallJ = HasHeight(j);
            if (!tallI && !tallJ) continue;

            // Outward normal: from the footprint's center toward this side, flattened.
            var sideMid = (Bottom(i) + Bottom(j)) * 0.5f;
            var outward = (new Vector3(sideMid.X, 0f, sideMid.Z) - center).Normalized();

            if (tallI && tallJ)
            {
                AddQuad(tool, outward, Bottom(i), Bottom(j), Top(j), Top(i));
            }
            else
            {
                AddTriangle(tool, outward, Bottom(i), Bottom(j), tallI ? Top(i) : Top(j));
            }
        }
    }

    /// <summary>
    /// Two triangles, (a, b, c) and (a, c, d): the same split the generator assumes for draped
    /// tops, which need not be flat. Each triangle gets its own normal, facing the side
    /// <paramref name="facing"/> points to.
    /// </summary>
    private static void AddQuad(SurfaceTool tool, Vector3 facing, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        AddTriangle(tool, facing, a, b, c);
        AddTriangle(tool, facing, a, c, d);
    }

    /// <summary>Adds a triangle wound so its front face points toward <paramref name="facing"/>.</summary>
    private static void AddTriangle(SurfaceTool tool, Vector3 facing, Vector3 a, Vector3 b, Vector3 c)
    {
        var cross = (b - a).Cross(c - a);
        if (cross.LengthSquared() < 1e-10f) return; // no area: nothing to draw

        // The triangle's true normal, turned to face the requested side.
        var normal = cross.Normalized();
        if (normal.Dot(facing) < 0f) normal = -normal;

        // Godot treats clockwise triangles as front-facing. If (b - a) x (c - a) points along the
        // normal, the triangle is counterclockwise from the front, so swap two vertices.
        if (cross.Dot(normal) > 0f) (b, c) = (c, b);

        tool.SetNormal(normal);
        tool.AddVertex(a);
        tool.SetNormal(normal);
        tool.AddVertex(b);
        tool.SetNormal(normal);
        tool.AddVertex(c);
    }

    private static StandardMaterial3D MaterialFor(BlockKind kind, DistrictType district)
    {
        // Only buildings vary by district; every other kind shares one material.
        var key = (kind, kind == BlockKind.Building ? district : DistrictType.Slag);
        if (Materials.TryGetValue(key, out var existing)) return existing;

        var material = new StandardMaterial3D
        {
            AlbedoColor = ColorFor(kind, district),
            Roughness = 0.9f,
        };

        if (kind is BlockKind.Catwalk or BlockKind.Ramp)
        {
            // Connections glow faintly so routes between levels read at a glance.
            material.EmissionEnabled = true;
            material.Emission = material.AlbedoColor;
            material.EmissionEnergyMultiplier = 0.4f;
        }
        else if (kind is BlockKind.EntranceSign or BlockKind.EntranceDoor)
        {
            // Undercity entrances are marked by a neon sign and a faintly lit sealed door.
            material.EmissionEnabled = true;
            material.Emission = material.AlbedoColor;
            material.EmissionEnergyMultiplier = kind == BlockKind.EntranceSign ? 2.5f : 0.35f;
        }

        Materials[key] = material;
        return material;
    }

    private static Color ColorFor(BlockKind kind, DistrictType district) => kind switch
    {
        BlockKind.Road => new Color(0.12f, 0.12f, 0.14f),
        BlockKind.Ground => new Color(0.26f, 0.26f, 0.28f),
        BlockKind.Sidewalk => new Color(0.30f, 0.30f, 0.32f),
        BlockKind.Catwalk => new Color(0.10f, 0.80f, 0.70f),
        BlockKind.HighwayDeck => new Color(0.36f, 0.31f, 0.28f),
        BlockKind.HighwayPillar => new Color(0.30f, 0.30f, 0.30f),
        BlockKind.Earth => new Color(0.18f, 0.15f, 0.13f),
        BlockKind.TunnelFloor => new Color(0.22f, 0.22f, 0.25f),
        BlockKind.Ramp => new Color(0.90f, 0.60f, 0.15f),
        BlockKind.EntranceDoor => new Color(0.08f, 0.10f, 0.14f),
        BlockKind.EntranceFrame => new Color(0.42f, 0.42f, 0.46f),
        BlockKind.EntranceSign => new Color(0.95f, 0.15f, 0.55f),
        BlockKind.EntranceStairs => new Color(0.36f, 0.36f, 0.40f),
        BlockKind.Railing => new Color(0.55f, 0.58f, 0.62f),
        BlockKind.Building => district switch
        {
            DistrictType.Slag => new Color(0.45f, 0.38f, 0.33f),
            DistrictType.Residential => new Color(0.45f, 0.47f, 0.52f),
            DistrictType.Market => new Color(0.50f, 0.42f, 0.50f),
            DistrictType.Industrial => new Color(0.40f, 0.42f, 0.38f),
            DistrictType.CorpCore => new Color(0.55f, 0.60f, 0.70f),
            _ => new Color(0.5f, 0.5f, 0.5f),
        },
        _ => new Color(1f, 0f, 1f), // magenta: a block kind with no color yet
    };
}
