using System.Collections.Generic;
using Deniable.Generation;
using Godot;
using NVector3 = System.Numerics.Vector3;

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
    /// A box whose top corners can sit at different heights: a plain box when all
    /// corners are high, a wedge (ramp) when one side is low.
    /// </summary>
    private static void AddPrism(SurfaceTool tool, Block block)
    {
        NVector3 min = block.Bounds.Min, max = block.Bounds.Max;

        // Footprint corners, counterclockwise seen from above: SW, SE, NE, NW.
        var corners = new[]
        {
            new Vector2(min.X, min.Z),
            new Vector2(max.X, min.Z),
            new Vector2(max.X, max.Z),
            new Vector2(min.X, max.Z),
        };

        var topY = new float[4];
        for (int i = 0; i < 4; i++) topY[i] = TopHeight(block, corners[i], min, max);

        Vector3 Bottom(int i) => new(corners[i].X, min.Y, corners[i].Y);
        Vector3 Top(int i) => new(corners[i].X, topY[i], corners[i].Y);

        // Bottom face.
        AddQuad(tool, Vector3.Down, Bottom(0), Bottom(1), Bottom(2), Bottom(3));

        // Top face (sloped for ramps); its normal always points up.
        var topNormal = (Top(2) - Top(0)).Cross(Top(1) - Top(3)).Normalized();
        if (topNormal.Y < 0f) topNormal = -topNormal;
        AddQuad(tool, topNormal, Top(0), Top(1), Top(2), Top(3));

        // Four sides. A side with both top corners low has no height and is skipped.
        // Outward normal of each side, in corner order: south (-Z), east (+X), north (+Z), west (-X).
        var outward = new[] { Vector3.Forward, Vector3.Right, Vector3.Back, Vector3.Left };
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            bool highI = topY[i] > min.Y, highJ = topY[j] > min.Y;
            if (!highI && !highJ) continue;

            if (highI && highJ)
            {
                AddQuad(tool, outward[i], Bottom(i), Bottom(j), Top(j), Top(i));
            }
            else
            {
                AddTriangle(tool, outward[i], Bottom(i), Bottom(j), highI ? Top(i) : Top(j));
            }
        }
    }

    private static float TopHeight(Block block, Vector2 corner, NVector3 min, NVector3 max)
    {
        bool high = block.Rise switch
        {
            RampRise.TowardNegativeZ => corner.Y == min.Z,
            RampRise.TowardPositiveZ => corner.Y == max.Z,
            RampRise.TowardNegativeX => corner.X == min.X,
            RampRise.TowardPositiveX => corner.X == max.X,
            _ => true,
        };
        return high ? max.Y : min.Y;
    }

    private static void AddQuad(SurfaceTool tool, Vector3 normal, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        AddTriangle(tool, normal, a, b, c);
        AddTriangle(tool, normal, a, c, d);
    }

    /// <summary>Adds a triangle wound so its front face points along <paramref name="normal"/>.</summary>
    private static void AddTriangle(SurfaceTool tool, Vector3 normal, Vector3 a, Vector3 b, Vector3 c)
    {
        // Godot treats clockwise triangles as front-facing. If (b - a) x (c - a) points along the
        // normal, the triangle is counterclockwise from the front, so swap two vertices.
        if ((b - a).Cross(c - a).Dot(normal) > 0f) (b, c) = (c, b);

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

        Materials[key] = material;
        return material;
    }

    private static Color ColorFor(BlockKind kind, DistrictType district) => kind switch
    {
        BlockKind.Road => new Color(0.12f, 0.12f, 0.14f),
        BlockKind.Sidewalk => new Color(0.30f, 0.30f, 0.32f),
        BlockKind.Catwalk => new Color(0.10f, 0.80f, 0.70f),
        BlockKind.HighwayDeck => new Color(0.36f, 0.31f, 0.28f),
        BlockKind.HighwayPillar => new Color(0.30f, 0.30f, 0.30f),
        BlockKind.Earth => new Color(0.18f, 0.15f, 0.13f),
        BlockKind.TunnelFloor => new Color(0.22f, 0.22f, 0.25f),
        BlockKind.Ramp => new Color(0.90f, 0.60f, 0.15f),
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
