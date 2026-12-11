using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Deniable.Generation;
using Godot;
using GenRect = Deniable.Generation.Rect2;
using NVector2 = System.Numerics.Vector2;

namespace Deniable;

/// <summary>
/// Draws landmarks past the chunks the streamer has loaded, so they can be seen (and steered by) from up to
/// <see cref="FarRadius"/> away: their big blocks as dark silhouettes and their high lights (beacons, lit bands,
/// a visor) in their own colors, both untouched by the fog, which would otherwise hide anything past about a
/// kilometer. Silhouettes are shrunk a little, so where the real chunks have loaded they hide inside them; a
/// landmark wholly inside the loaded radius is not drawn here at all.
/// </summary>
/// <remarks>
/// Planning which landmarks are in range and building their meshes' arrays (tens of milliseconds each) run on a
/// background task with a generator of its own (generators are not thread-safe), one task at a time; the main
/// thread only turns finished arrays into meshes and frees those gone out of range.
/// </remarks>
public partial class LandmarkLayer : Node3D
{
    [Export] public float FarRadius { get; set; } = 1500f;

    /// <summary>The main thread's generator: the layer makes its own copy from its config and seed for the background task.</summary>
    public CityGenerator Generator { get; set; } = null!;

    public Node3D? Target { get; set; }

    /// <summary>How far the streamer loads chunks round the target (its radius times the chunk size).</summary>
    public float LoadedRadius { get; set; } = 320f;

    /// <summary>Darker than the fog, so silhouettes stand out against the hazy sky.</summary>
    private static readonly Color Haze = new(0.07f, 0.055f, 0.11f);

    private const double RefreshSeconds = 1.0;

    /// <summary>Lights this far above a landmark's ground or higher are drawn from afar.</summary>
    private const float LightsFrom = 12f;

    private readonly Dictionary<ulong, Shown> _shown = new();
    private double _sinceRefresh = RefreshSeconds;
    private CityGenerator? _worker;
    private Task<Update>? _pending;
    private StandardMaterial3D? _hazeMaterial;
    private StandardMaterial3D? _lightMaterial;

    private sealed record Shown(MeshInstance3D Node, NVector2 Center, float Reach);

    /// <summary>A landmark's arrays, built off the main thread.</summary>
    private sealed record Built(ulong Id, NVector2 Center, float Reach, Surface Solid, Surface Lights);

    /// <summary>What a background refresh found: every landmark in range, and those not shown yet, built.</summary>
    private sealed record Update(HashSet<ulong> Wanted, List<Built> Built);

    public int ShownCount => _shown.Count;

    public override void _Process(double delta)
    {
        if (Target is null) return;
        var p = new NVector2(Target.GlobalPosition.X, Target.GlobalPosition.Z);
        if (_pending is { IsCompleted: true } done)
        {
            _pending = null;
            if (done.IsFaulted) GD.PushError($"Landmark layer: {done.Exception?.GetBaseException().Message}");
            else Apply(done.Result);
        }

        _sinceRefresh += delta;
        if (_pending is null && _sinceRefresh >= RefreshSeconds)
        {
            _sinceRefresh = 0;
            _worker ??= new CityGenerator(Generator.Config, Generator.WorldSeed);
            var known = new HashSet<ulong>(_shown.Keys);
            var worker = _worker;
            _pending = Task.Run(() => Plan(worker, p, known));
        }

        foreach (var shown in _shown.Values)
        {
            shown.Node.Visible = NVector2.Distance(shown.Center, p) + shown.Reach > LoadedRadius - 40f;
        }
    }

    /// <summary>Waits for the background task, if one is running (for tools and tests that drive the layer by hand).</summary>
    public void Settle()
    {
        if (_pending is null) return;
        _pending.Wait();
        _Process(0);
    }

    /// <summary>Off the main thread: the landmarks in range, and the arrays of those not shown yet.</summary>
    private Update Plan(CityGenerator generator, NVector2 p, HashSet<ulong> known)
    {
        var area = new GenRect(p.X - FarRadius, p.Y - FarRadius, p.X + FarRadius, p.Y + FarRadius);
        var wanted = new HashSet<ulong>();
        var built = new List<Built>();
        foreach (var m in generator.LandmarksNear(area))
        {
            float reach = m.Site.HalfExtents.Length();
            if (NVector2.Distance(m.Site.Center, p) - reach > FarRadius) continue;
            wanted.Add(m.Id);
            if (known.Contains(m.Id)) continue;

            var solid = new Surface();
            var lights = new Surface();
            foreach (var b in generator.MegastructureBlocks(m))
            {
                if (b.Rise != RampRise.None) continue;
                var h = b.Footprint.HalfExtents;
                if (b.Kind == BlockKind.Sign)
                {
                    if (b.Bounds.Min.Y >= m.Level + LightsFrom) lights.AddBox(b, 0.02f, ChunkMeshBuilder.SignColor(b.Style));
                    continue;
                }

                if (b.Kind is BlockKind.Paving or BlockKind.Railing or BlockKind.Stairs) continue;
                if (b.Bounds.Max.Y - b.Bounds.Min.Y < 6f) continue;
                solid.AddBox(b, MathF.Min(0.25f, 0.4f * MathF.Min(h.X, h.Y)), Haze);
            }

            built.Add(new Built(m.Id, m.Site.Center, reach, solid, lights));
        }

        return new Update(wanted, built);
    }

    /// <summary>On the main thread: frees the landmarks gone out of range and makes meshes for the new ones.</summary>
    private void Apply(Update update)
    {
        foreach (var id in _shown.Keys.Where(id => !update.Wanted.Contains(id)).ToList())
        {
            _shown[id].Node.QueueFree();
            _shown.Remove(id);
        }

        foreach (var built in update.Built)
        {
            if (_shown.ContainsKey(built.Id)) continue;
            var node = Build(built);
            AddChild(node);
            _shown[built.Id] = new Shown(node, built.Center, built.Reach);
        }
    }

    private MeshInstance3D Build(Built built)
    {
        _hazeMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = Haze,
            DisableFog = true,
        };
        _lightMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            DisableFog = true,
        };

        var mesh = new ArrayMesh();
        foreach (var (surface, material) in new[] { (built.Solid, _hazeMaterial), (built.Lights, _lightMaterial) })
        {
            if (surface.Vertices.Count == 0) continue;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = surface.Vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = surface.Normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = surface.Colors.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }

        return new MeshInstance3D { Name = $"Landmark{built.Id:X}", Mesh = mesh };
    }

    /// <summary>Plain boxes as triangles: every face but the underside (nothing far away is seen from below).</summary>
    private sealed class Surface
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Color> Colors = new();

        public void AddBox(Block b, float shrink, Color color)
        {
            var c = b.Footprint.Shrink(shrink).Corners();
            float bottom = b.Bounds.Min.Y, top = b.Bounds.Max.Y - shrink;
            var low = new Vector3[4];
            var high = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                low[i] = new Vector3(c[i].X, bottom, c[i].Y);
                high[i] = new Vector3(c[i].X, top, c[i].Y);
            }

            Quad(Vector3.Up, high[0], high[1], high[2], high[3], color);
            var middle = new Vector3(b.Footprint.Center.X, 0f, b.Footprint.Center.Y);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                var outward = (low[i] + low[j]) * 0.5f - middle;
                outward.Y = 0f;
                Quad(outward, low[i], low[j], high[j], high[i], color);
            }
        }

        private void Quad(Vector3 facing, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            Triangle(facing, a, b, c, color);
            Triangle(facing, a, c, d, color);
        }

        /// <summary>A triangle wound so its front points toward <paramref name="facing"/> (Godot draws clockwise faces), as the chunk builder does.</summary>
        private void Triangle(Vector3 facing, Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            var cross = (b - a).Cross(c - a);
            if (cross.LengthSquared() < 1e-10f) return;
            var normal = cross.Normalized();
            if (normal.Dot(facing) < 0f) normal = -normal;
            if (cross.Dot(normal) > 0f)
            {
                var swap = b;
                b = c;
                c = swap;
            }

            foreach (var v in new[] { a, b, c })
            {
                Vertices.Add(v);
                Normals.Add(normal);
                Colors.Add(color);
            }
        }
    }
}
