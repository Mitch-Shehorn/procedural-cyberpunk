using System;
using System.Collections.Generic;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// One chunk band's geometry as plain arrays, ready to hand to the engine: a vertex and
/// normal array per material, plus every triangle again for collision. Built off the main
/// thread by <see cref="ChunkMeshBuilder.Prepare"/>; holds no engine objects.
/// </summary>
public sealed class ChunkMesh
{
    public required ChunkCoord Coord { get; init; }

    public required List<ChunkSurface> Surfaces { get; init; }

    /// <summary>Every triangle of every surface, three vertices each, for the collision shape.</summary>
    public required Vector3[] CollisionFaces { get; init; }
}

/// <summary>
/// The triangles of one material: <see cref="Kind"/> picks it, with <see cref="District"/> for buildings
/// and <see cref="Style"/> for kinds that come in shades or colors. The ground carries its own
/// vertex <see cref="Colors"/> (its cover), null elsewhere.
/// </summary>
/// <remarks>
/// <see cref="Uvs"/> are in meters: on walls, distance along the wall and height (negated, since
/// texture rows run downward); tops and undersides all get one point of plain wall
/// (<see cref="Facade.PlainWallUv"/>), so roofs show no windows. Materials scale them.
/// </remarks>
public readonly record struct ChunkSurface(BlockKind Kind, DistrictType District, byte Style, Vector3[] Vertices, Vector3[] Normals, Vector2[] Uvs,
    Color[]? Colors = null);

/// <summary>
/// Turns one chunk band of gray-box blocks into a mesh (one surface per material) plus a
/// static concave collider. Placeholder art until the modular kit exists.
///
/// Two halves: <see cref="Prepare"/> does all the math into plain arrays and is safe on any
/// thread; <see cref="Instantiate"/> creates the engine objects and must run on the main thread.
/// </summary>
public static class ChunkMeshBuilder
{
    private static readonly Dictionary<(BlockKind, DistrictType, byte), Material> Materials = new();

    /// <summary>Builds the chunk's triangles. Thread-safe: touches no engine objects and no shared state.</summary>
    public static ChunkMesh Prepare(ChunkData data)
    {
        var surfaces = new List<SurfaceArrays>();
        var byMaterial = new Dictionary<(BlockKind, DistrictType, byte), SurfaceArrays>();

        SurfaceArrays SurfaceFor(BlockKind kind, byte style)
        {
            var key = MaterialKey(kind, data.District, style);
            if (!byMaterial.TryGetValue(key, out var surface))
            {
                surface = new SurfaceArrays(key.Item1, key.Item2, key.Item3);
                byMaterial[key] = surface;
                surfaces.Add(surface);
            }

            return surface;
        }

        foreach (var block in data.Blocks)
        {
            var surface = SurfaceFor(block.Kind, block.Style);
            AddPrism(surface, block, !BlockKinds.RestsOnGround(block.Kind), solidSides: !IsPavingTile(block));
        }

        if (data.Ground.TriangleCount > 0) AddGround(SurfaceFor(BlockKind.Ground, GroundStyle), data.Ground);

        // Stair slopes are walked on but not drawn; the steps drawn over them are not collided with.
        int total = 0;
        foreach (var s in surfaces)
        {
            if (!IsDrawnOnly(s.Kind)) total += s.Solid.Count;
        }

        var faces = new Vector3[total];
        int at = 0;
        var result = new List<ChunkSurface>(surfaces.Count);
        foreach (var s in surfaces)
        {
            if (s.Vertices.Count == 0) continue;
            if (!IsDrawnOnly(s.Kind))
            {
                s.Solid.CopyTo(faces, at);
                at += s.Solid.Count;
            }

            if (!IsSolidOnly(s.Kind))
            {
                result.Add(new ChunkSurface(s.Kind, s.District, s.Style, s.Vertices.ToArray(), s.Normals.ToArray(), s.Uvs.ToArray(),
                    s.Colors.Count > 0 ? s.Colors.ToArray() : null));
            }
        }

        return new ChunkMesh { Coord = data.Coord, Surfaces = result, CollisionFaces = faces };
    }

    /// <summary>Creates the chunk's node: a mesh and a static collider. Main thread only.</summary>
    public static Node3D Instantiate(ChunkMesh chunk)
    {
        var root = new Node3D { Name = $"Chunk_{chunk.Coord.X}_{chunk.Coord.Y}_{chunk.Coord.Z}" };
        if (chunk.Surfaces.Count == 0) return root;

        var mesh = new ArrayMesh();
        foreach (var surface in chunk.Surfaces)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = surface.Vertices;
            arrays[(int)Mesh.ArrayType.Normal] = surface.Normals;
            arrays[(int)Mesh.ArrayType.TexUV] = surface.Uvs;
            if (surface.Colors is { } colors) arrays[(int)Mesh.ArrayType.Color] = colors;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, MaterialFor(surface.Kind, surface.District, surface.Style));
        }

        root.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh });

        var shape = new ConcavePolygonShape3D { BackfaceCollision = true, Data = chunk.CollisionFaces };
        var body = new StaticBody3D { Name = "Collision" };
        body.AddChild(new CollisionShape3D { Shape = shape });
        root.AddChild(body);

        return root;
    }

    /// <summary>Both halves at once, on the main thread.</summary>
    public static Node3D Build(ChunkData data) => Instantiate(Prepare(data));

    private sealed class SurfaceArrays(BlockKind kind, DistrictType district, byte style)
    {
        public BlockKind Kind { get; } = kind;

        public DistrictType District { get; } = district;

        public byte Style { get; } = style;

        public List<Color> Colors { get; } = new();

        public List<Vector3> Vertices { get; } = new();

        public List<Vector3> Normals { get; } = new();

        public List<Vector2> Uvs { get; } = new();

        /// <summary>The triangles collided with (three points each): all drawn ones but paving tiles' sides.</summary>
        public List<Vector3> Solid { get; } = new();
    }

    /// <summary>
    /// A tile of draped paving: its sides are only joints between tiles and curbs a few centimeters high, so they are drawn
    /// but not collided with. (Collidable from both sides and standing a few millimeters proud where neighboring tiles'
    /// tops differ, they could catch the player.) Its top is all the player ever stands on.
    /// </summary>
    private static bool IsPavingTile(Block block) =>
        block.IsDraped && block.Kind is BlockKind.Road or BlockKind.Sidewalk or BlockKind.Lane or BlockKind.Paving or BlockKind.HighwayDeck;

    /// <summary>
    /// A block as a solid with four footprint corners, each with its own top and underside
    /// height: a box, a wedge (ramp) or a draped slab (paving on a slope). The heights come
    /// from the generator (<see cref="Block.TopAt"/>, <see cref="Block.BottomAt"/>).
    /// </summary>
    private static void AddPrism(SurfaceArrays surface, Block block, bool underside, bool solidSides = true)
    {
        // Footprint corners from the generator (already turned by the block's yaw), in local
        // order: (-x,-z), (+x,-z), (+x,+z), (-x,+z). Using the generator's own math keeps
        // the rendered shape identical to the one the layout rules were checked against.
        var footprint = block.Footprint;
        var corners = footprint.Corners();
        var center = new Vector3(footprint.Center.X, 0f, footprint.Center.Y);

        Span<Vector3> bottom = stackalloc Vector3[4];
        Span<Vector3> top = stackalloc Vector3[4];
        Span<bool> tall = stackalloc bool[4];
        for (int i = 0; i < 4; i++)
        {
            float low = block.BottomAt(i), high = block.TopAt(i);
            bottom[i] = new Vector3(corners[i].X, low, corners[i].Y);
            top[i] = new Vector3(corners[i].X, high, corners[i].Y);
            tall[i] = high - low > 1e-4f;
        }

        // Underside (sloped for draped slabs); it always faces down.
        if (underside) AddQuad(surface, Vector3.Down, Flat, bottom[0], bottom[1], bottom[2], bottom[3]);

        // Top (sloped for ramps and draped slabs); it always faces up.
        AddQuad(surface, Vector3.Up, Flat, top[0], top[1], top[2], top[3]);

        // Four sides. A side with no height at either corner (a wedge's thin edge) is skipped.
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            if (!tall[i] && !tall[j]) continue;

            // Outward: from the footprint's center toward this side, flattened.
            var sideMid = (bottom[i] + bottom[j]) * 0.5f;
            var outward = (new Vector3(sideMid.X, 0f, sideMid.Z) - center).Normalized();
            var along = new Vector3(bottom[j].X - bottom[i].X, 0f, bottom[j].Z - bottom[i].Z).Normalized();
            var wall = new UvFrame(new Vector2(along.X, along.Z), true);

            if (tall[i] && tall[j])
            {
                AddQuad(surface, outward, wall, bottom[i], bottom[j], top[j], top[i], solidSides);
            }
            else
            {
                AddTriangle(surface, outward, wall, bottom[i], bottom[j], tall[i] ? top[i] : top[j], solidSides);
            }
        }
    }

    /// <summary>
    /// Two triangles, (a, b, c) and (a, c, d): the same split the generator assumes for draped
    /// tops, which need not be flat. Each triangle gets its own normal, facing the side
    /// <paramref name="facing"/> points to.
    /// </summary>
    /// <summary>
    /// The ground's triangles, with the smooth normals the generator worked out from the natural
    /// surface, so hills shade softly instead of facet by facet. The generator winds them
    /// counterclockwise seen from above; Godot's front faces are clockwise, so two are swapped.
    /// </summary>
    private static void AddGround(SurfaceArrays surface, GroundMesh ground)
    {
        var p = ground.Positions;
        var n = ground.Normals;
        for (int k = 0; k < p.Length; k += 3)
        {
            Add(k);
            Add(k + 2);
            Add(k + 1);
        }

        void Add(int v)
        {
            surface.Vertices.Add(new Vector3(p[v].X, p[v].Y, p[v].Z));
            surface.Solid.Add(new Vector3(p[v].X, p[v].Y, p[v].Z));
            surface.Normals.Add(new Vector3(n[v].X, n[v].Y, n[v].Z));
            surface.Uvs.Add(Facade.PlainWallUv);
            surface.Colors.Add(CoverColor(ground.Covers[v]));
        }
    }

    private static void AddQuad(SurfaceArrays surface, Vector3 facing, UvFrame uv, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool solid = true)
    {
        AddTriangle(surface, facing, uv, a, b, c, solid);
        AddTriangle(surface, facing, uv, a, c, d, solid);
    }

    /// <summary>How a face is textured: walls by distance along <see cref="Along"/> and height; flat faces (roofs) by one plain point.</summary>
    private readonly record struct UvFrame(Vector2 Along, bool Wall)
    {
        public Vector2 At(Vector3 p) => Wall ? new Vector2(p.X * Along.X + p.Z * Along.Y, -p.Y) : Facade.PlainWallUv;
    }

    private static readonly UvFrame Flat = new(Vector2.Zero, false);

    /// <summary>Adds a triangle wound so its front face points toward <paramref name="facing"/>.</summary>
    private static void AddTriangle(SurfaceArrays surface, Vector3 facing, UvFrame uv, Vector3 a, Vector3 b, Vector3 c, bool solid = true)
    {
        var cross = (b - a).Cross(c - a);
        if (cross.LengthSquared() < 1e-10f) return; // no area: nothing to draw

        // The triangle's true normal, turned to face the requested side.
        var normal = cross.Normalized();
        if (normal.Dot(facing) < 0f) normal = -normal;

        // Godot treats clockwise triangles as front-facing. If (b - a) x (c - a) points along the
        // normal, the triangle is counterclockwise from the front, so swap two vertices.
        if (cross.Dot(normal) > 0f) (b, c) = (c, b);

        surface.Vertices.Add(a);
        surface.Vertices.Add(b);
        surface.Vertices.Add(c);
        if (solid)
        {
            surface.Solid.Add(a);
            surface.Solid.Add(b);
            surface.Solid.Add(c);
        }

        surface.Normals.Add(normal);
        surface.Normals.Add(normal);
        surface.Normals.Add(normal);
        surface.Uvs.Add(uv.At(a));
        surface.Uvs.Add(uv.At(b));
        surface.Uvs.Add(uv.At(c));
    }

    /// <summary>Solid but not drawn: the smooth slopes people walk on up a staircase.</summary>
    private static bool IsSolidOnly(BlockKind kind) => kind is BlockKind.EntranceStairs;

    /// <summary>Drawn but not solid: the steps over a staircase's slope.</summary>
    private static bool IsDrawnOnly(BlockKind kind) => kind is BlockKind.Stairs or BlockKind.Water;

    /// <summary>
    /// Kinds that always lie on the ground or on paving: their undersides can never be seen or
    /// touched, so they are neither drawn nor collided with (about a sixth of all triangles).
    /// </summary>

    /// <summary>The ground's one material: its colors come from its vertices (see <see cref="CoverColor"/>).</summary>
    private const byte GroundStyle = 255;

    /// <summary>How many colors a kind's <see cref="Block.Style"/> picks between (1: it has one material).</summary>
    private static int Variants(BlockKind kind) => kind switch
    {
        BlockKind.Building => BuildingShades.Length + CorporateFinishes.Length,
        BlockKind.Sign or BlockKind.Awning or BlockKind.Shack or BlockKind.Container or BlockKind.Wreck or BlockKind.Stall or BlockKind.Machine
            or BlockKind.Paving => 6,
        BlockKind.Monument => 4,
        BlockKind.Roof => 2,
        BlockKind.Tree => 3,
        BlockKind.Crane => 2,
        _ => 1,
    };

    /// <summary>Buildings vary by district and shade; signs, awnings, shacks, containers and the like by color; every other kind has one material.</summary>
    private static (BlockKind, DistrictType, byte) MaterialKey(BlockKind kind, DistrictType district, byte style) =>
        (kind, kind == BlockKind.Building ? district : DistrictType.Slag, style == GroundStyle ? style : (byte)(style % Variants(kind)));

    private static readonly float[] BuildingShades = { 0.84f, 0.92f, 1f, 1.08f };

    /// <summary>Corporate megastructures' finishes, styles 4 and up (<see cref="CityGenerator.GlassFinish"/>): dark glass,
    /// bronze, pale stone. They keep their district's window lights.</summary>
    private static readonly Color[] CorporateFinishes = { new(0.18f, 0.2f, 0.26f), new(0.45f, 0.36f, 0.25f), new(0.85f, 0.85f, 0.88f) };

    private static Color Shade(Color c, float k) => new(c.R * k, c.G * k, c.B * k);

    private static Color BuildingColor(DistrictType district) => district switch
    {
        DistrictType.Slag => new Color(0.45f, 0.38f, 0.33f),
        DistrictType.Residential => new Color(0.5f, 0.5f, 0.52f), // raw concrete
        DistrictType.Market => new Color(0.52f, 0.42f, 0.48f),
        DistrictType.Industrial => new Color(0.4f, 0.42f, 0.38f),
        DistrictType.CorpCore => new Color(0.55f, 0.6f, 0.7f),
        _ => new Color(0.5f, 0.5f, 0.5f),
    };

    /// <summary>
    /// Canal and fountain water: nearly black, glossy, with small ripples drifting over it, so the
    /// city's lights (reflected by the environment's screen-space reflections) shimmer in it.
    /// Only the surface ripples; the sides of a water block stay as they are.
    /// </summary>
    private const string WaterShader = @"
shader_type spatial;
render_mode cull_back;

uniform vec3 deep : source_color = vec3(0.015, 0.03, 0.04);

void wave(vec2 p, vec2 dir, float k, float speed, float t, out vec2 slope)
{
    float phase = dot(p, dir) * k + t * speed;
    slope = dir * k * cos(phase);
}

void fragment()
{
    vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 worldNormal = (INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz;
    ALBEDO = deep;
    METALLIC = 0.0;
    SPECULAR = 0.7;
    ROUGHNESS = 0.04;
    if (worldNormal.y > 0.9)
    {
        vec2 p = world.xz;
        float t = TIME;
        vec2 s1; vec2 s2; vec2 s3; vec2 s4;
        wave(p, normalize(vec2(1.0, 0.3)), 1.1, 1.3, t, s1);
        wave(p, normalize(vec2(-0.4, 1.0)), 1.7, 1.7, t, s2);
        wave(p, normalize(vec2(0.8, -0.7)), 3.1, 2.4, t, s3);
        wave(p, normalize(vec2(-1.0, -0.2)), 5.3, 3.1, t, s4);
        vec2 slope = s1 * 0.018 + s2 * 0.012 + s3 * 0.006 + s4 * 0.003;
        vec3 n = normalize(vec3(-slope.x, 1.0, -slope.y));
        NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
    }
}
";

    private static Material MaterialFor(BlockKind kind, DistrictType district, byte style)
    {
        var key = MaterialKey(kind, district, style);
        if (Materials.TryGetValue(key, out var existing)) return existing;

        if (kind == BlockKind.Water)
        {
            var water = new ShaderMaterial { Shader = new Shader { Code = WaterShader } };
            Materials[key] = water;
            return water;
        }

        var material = new StandardMaterial3D
        {
            AlbedoColor = ColorFor(kind, district, key.Item3),
            Roughness = 0.9f,
        };

        if (kind == BlockKind.Building) Facade.Apply(material, district);

        if (style == GroundStyle)
        {
            material.AlbedoColor = Colors.White;
            material.VertexColorUseAsAlbedo = true;
        }

        if (kind is BlockKind.Sign)
        {
            // Neon: the color glows on its own.
            material.EmissionEnabled = true;
            material.Emission = material.AlbedoColor;
            material.EmissionEnergyMultiplier = 2.2f;
        }
        else if (kind is BlockKind.Awning)
        {
            // Awnings are lit from the shops beneath them.
            material.EmissionEnabled = true;
            material.Emission = material.AlbedoColor;
            material.EmissionEnergyMultiplier = 0.25f;
        }

        if (kind is BlockKind.Catwalk)
        {
            // Catwalks glow faintly so routes between buildings read at a glance.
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

    /// <summary>The color of each ground cover, blended between the ground's points.</summary>
    private static Color CoverColor(GroundCover cover) => cover switch
    {
        GroundCover.Concrete => new Color(0.40f, 0.40f, 0.43f),
        GroundCover.Grass => new Color(0.19f, 0.26f, 0.17f),
        GroundCover.Dirt => new Color(0.27f, 0.23f, 0.19f),
        GroundCover.Gravel => new Color(0.29f, 0.29f, 0.29f),
        GroundCover.Rubble => new Color(0.33f, 0.30f, 0.28f),
        GroundCover.Pavers => new Color(0.36f, 0.31f, 0.29f),
        _ => new Color(1f, 0f, 1f),
    };

    /// <summary>A sign's color (its style picks one of the neon colors).</summary>
    public static Color SignColor(byte style) => NeonColors[style % NeonColors.Length];

    private static readonly Color[] NeonColors =
    {
        new(1f, 0.2f, 0.6f), new(0.2f, 0.9f, 1f), new(1f, 0.75f, 0.2f), new(0.4f, 1f, 0.45f), new(0.75f, 0.35f, 1f), new(1f, 0.3f, 0.2f),
    };

    private static readonly Color[] AwningColors =
    {
        new(0.55f, 0.16f, 0.18f), new(0.16f, 0.36f, 0.42f), new(0.62f, 0.48f, 0.18f), new(0.22f, 0.4f, 0.24f), new(0.42f, 0.24f, 0.46f), new(0.5f, 0.5f, 0.52f),
    };

    private static readonly Color[] ShackColors =
    {
        new(0.42f, 0.28f, 0.2f), new(0.3f, 0.34f, 0.36f), new(0.2f, 0.32f, 0.42f), new(0.45f, 0.42f, 0.3f), new(0.36f, 0.3f, 0.28f), new(0.28f, 0.36f, 0.28f),
    };

    private static readonly Color[] ContainerColors =
    {
        new(0.55f, 0.2f, 0.14f), new(0.16f, 0.3f, 0.5f), new(0.24f, 0.42f, 0.3f), new(0.7f, 0.42f, 0.12f), new(0.45f, 0.46f, 0.48f), new(0.15f, 0.45f, 0.48f),
    };

    private static readonly Color[] WreckColors =
    {
        new(0.36f, 0.2f, 0.16f), new(0.26f, 0.3f, 0.34f), new(0.4f, 0.36f, 0.26f), new(0.2f, 0.26f, 0.22f), new(0.44f, 0.42f, 0.4f), new(0.16f, 0.15f, 0.15f),
    };

    private static readonly Color[] StallColors =
    {
        new(0.45f, 0.32f, 0.2f), new(0.3f, 0.42f, 0.46f), new(0.52f, 0.2f, 0.2f), new(0.3f, 0.4f, 0.24f), new(0.5f, 0.44f, 0.3f), new(0.36f, 0.28f, 0.4f),
    };

    private static readonly Color[] PavingColors =
    {
        new(0.44f, 0.44f, 0.46f), new(0.4f, 0.38f, 0.35f), new(0.38f, 0.36f, 0.38f), new(0.42f, 0.28f, 0.24f), new(0.3f, 0.24f, 0.18f),
        new(0.22f, 0.32f, 0.36f),
    };

    private static readonly Color[] MachineColors =
    {
        new(0.25f, 0.35f, 0.3f), new(0.2f, 0.2f, 0.22f), new(0.7f, 0.7f, 0.68f), new(0.55f, 0.15f, 0.12f), new(0.2f, 0.3f, 0.5f), new(0.8f, 0.62f, 0.12f),
    };

    private static readonly Color[] MonumentColors =
    {
        new(0.56f, 0.55f, 0.53f), new(0.3f, 0.25f, 0.18f), new(0.62f, 0.13f, 0.1f), new(0.17f, 0.16f, 0.16f),
    };

    private static readonly Color[] TreeColors = { new(0.3f, 0.22f, 0.16f), new(0.18f, 0.32f, 0.16f), new(0.12f, 0.22f, 0.13f) };

    private static readonly Color[] CraneColors = { new(0.85f, 0.64f, 0.1f), new(0.78f, 0.34f, 0.1f) };

    private static Color ColorFor(BlockKind kind, DistrictType district, byte style) => kind switch
    {
        BlockKind.Wreck => WreckColors[style % WreckColors.Length],
        BlockKind.Stall => StallColors[style % StallColors.Length],
        BlockKind.Paving => PavingColors[style % PavingColors.Length],
        BlockKind.Monument => MonumentColors[style % MonumentColors.Length],
        BlockKind.Tree => TreeColors[style % TreeColors.Length],
        BlockKind.Crane => CraneColors[style % CraneColors.Length],
        BlockKind.Skeleton => new Color(0.52f, 0.51f, 0.49f),
        BlockKind.Machine => MachineColors[style % MachineColors.Length],
        BlockKind.Roof => style == 0 ? new Color(0.3f, 0.32f, 0.34f) : new Color(0.36f, 0.24f, 0.18f),
        BlockKind.Sign => NeonColors[style % NeonColors.Length],
        BlockKind.Water => new Color(0.015f, 0.03f, 0.04f),
        BlockKind.Awning => AwningColors[style % AwningColors.Length],
        BlockKind.Shack => ShackColors[style % ShackColors.Length],
        BlockKind.Container => ContainerColors[style % ContainerColors.Length],
        BlockKind.Median => new Color(0.2f, 0.28f, 0.2f),
        BlockKind.Lane => new Color(0.34f, 0.3f, 0.28f),
        BlockKind.Column => new Color(0.48f, 0.48f, 0.5f),
        BlockKind.Ledge => new Color(0.5f, 0.5f, 0.52f),
        BlockKind.Shed => new Color(0.38f, 0.4f, 0.42f),
        BlockKind.Stack => new Color(0.42f, 0.33f, 0.3f),
        BlockKind.Tank => new Color(0.55f, 0.56f, 0.58f),
        BlockKind.Fence => new Color(0.3f, 0.32f, 0.33f),
        BlockKind.Rubble => new Color(0.34f, 0.31f, 0.29f),
        BlockKind.Road => new Color(0.12f, 0.12f, 0.14f),
        BlockKind.Ground => new Color(0.26f, 0.26f, 0.28f),
        BlockKind.Sidewalk => new Color(0.30f, 0.30f, 0.32f),
        BlockKind.Catwalk => new Color(0.10f, 0.80f, 0.70f),
        BlockKind.HighwayDeck => new Color(0.36f, 0.31f, 0.28f),
        BlockKind.HighwayPillar => new Color(0.30f, 0.30f, 0.30f),
        BlockKind.EntranceDoor => new Color(0.08f, 0.10f, 0.14f),
        BlockKind.EntranceFrame => new Color(0.42f, 0.42f, 0.46f),
        BlockKind.EntranceSign => new Color(0.95f, 0.15f, 0.55f),
        BlockKind.EntranceStairs => new Color(0.36f, 0.36f, 0.40f),
        BlockKind.Railing => new Color(0.55f, 0.58f, 0.62f),
        BlockKind.GarageDeck => new Color(0.40f, 0.40f, 0.42f),
        BlockKind.GarageRamp => new Color(0.42f, 0.42f, 0.44f),
        BlockKind.Stairs => new Color(0.46f, 0.46f, 0.49f),
        BlockKind.StairWall => new Color(0.36f, 0.36f, 0.39f),
        BlockKind.RetainingWall => new Color(0.42f, 0.42f, 0.45f), // board-marked concrete, one day
        BlockKind.GaragePillar => new Color(0.33f, 0.33f, 0.35f),
        BlockKind.GarageWall => new Color(0.46f, 0.46f, 0.48f),
        BlockKind.ParkingLot => new Color(0.17f, 0.17f, 0.19f),
        BlockKind.ParkingMarking => new Color(0.85f, 0.83f, 0.70f),
        BlockKind.Building => style >= BuildingShades.Length
            ? CorporateFinishes[(style - BuildingShades.Length) % CorporateFinishes.Length]
            : Shade(BuildingColor(district), BuildingShades[style]),
        _ => new Color(1f, 0f, 1f), // magenta: a block kind with no color yet
    };
}
