using System.Collections.Generic;
using System.Linq;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// Loads chunks around the target in a horizontal radius and a band range, and
/// frees the ones that fall outside it. A few chunks are built each frame, nearest first.
///
/// Generation and meshing both run on the main thread for now. When chunk builds
/// start to hitch, move <see cref="CityGenerator.BuildChunk"/> to worker threads
/// (one generator per thread) and keep only node creation here.
/// </summary>
public partial class WorldStreamer : Node3D
{
    [Export] public long WorldSeed { get; set; } = 1337;

    /// <summary>Chunks loaded in every horizontal direction (a circle of this radius).</summary>
    [Export] public int HorizontalRadius { get; set; } = 5;

    /// <summary>
    /// Bands loaded below and above the target's band. The defaults cover the whole
    /// column so towers are never cut off; shrink them once interiors make bands heavy.
    /// </summary>
    [Export] public int BandsBelow { get; set; } = 2;
    [Export] public int BandsAbove { get; set; } = 8;

    [Export] public int MaxChunksPerFrame { get; set; } = 6;

    /// <summary>Chunks built synchronously at startup so the player does not fall through the world.</summary>
    [Export] public int StartupChunks { get; set; } = 120;

    public Node3D? Target { get; set; }

    public CityGenerator Generator { get; private set; } = null!;

    public int LoadedCount => _loaded.Count;

    public int PendingCount => _pending.Count;

    private readonly Dictionary<ChunkCoord, Node3D> _loaded = new();
    private readonly List<ChunkCoord> _pending = new();
    private ChunkCoord? _center;

    public override void _Ready()
    {
        Generator = new CityGenerator(WorldConfig.Default, unchecked((ulong)WorldSeed));
        UpdateStreaming();
        BuildPending(StartupChunks);
    }

    public override void _Process(double delta)
    {
        UpdateStreaming();
        BuildPending(MaxChunksPerFrame);
    }

    private void UpdateStreaming()
    {
        if (Target is null) return;

        var p = Target.GlobalPosition;
        var center = ChunkCoord.FromWorld(p.X, p.Y, p.Z, Generator.Config);
        if (center == _center) return;
        _center = center;

        var wanted = WantedChunks(center);

        foreach (var coord in _loaded.Keys.Where(c => !wanted.Contains(c)).ToList())
        {
            _loaded[coord].QueueFree();
            _loaded.Remove(coord);
        }

        _pending.Clear();
        _pending.AddRange(wanted.Where(c => !_loaded.ContainsKey(c)));
        _pending.Sort((a, b) => DistanceSquared(a, center).CompareTo(DistanceSquared(b, center)));
    }

    private HashSet<ChunkCoord> WantedChunks(ChunkCoord center)
    {
        var config = Generator.Config;
        int r = HorizontalRadius;
        int lowBand = Mathf.Max(config.MinBand, center.Y - BandsBelow);
        int highBand = Mathf.Min(config.MaxBand, center.Y + BandsAbove);
        var wanted = new HashSet<ChunkCoord>();

        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (dx * dx + dz * dz > r * r) continue;
            for (int band = lowBand; band <= highBand; band++)
            {
                wanted.Add(new ChunkCoord(center.X + dx, band, center.Z + dz));
            }
        }

        return wanted;
    }

    private void BuildPending(int budget)
    {
        int count = Mathf.Min(budget, _pending.Count);
        for (int i = 0; i < count; i++)
        {
            var coord = _pending[i];
            var node = ChunkMeshBuilder.Build(Generator.BuildChunk(coord));
            AddChild(node);
            _loaded[coord] = node;
        }

        _pending.RemoveRange(0, count);
    }

    private static int DistanceSquared(ChunkCoord a, ChunkCoord b)
    {
        int dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }
}
