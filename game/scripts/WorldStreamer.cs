using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// Loads chunks around the target in a horizontal radius and a band range, and frees the
/// ones that fall outside it.
///
/// Generation and meshing run on worker threads, one column at a time, nearest first: each
/// worker owns its own <see cref="CityGenerator"/> (same seed, so identical output; the
/// generator's caches are not thread-safe) and turns every wanted band of its column into
/// plain mesh arrays. The main thread only creates nodes from finished columns, within a
/// small time budget per frame, and drops results for chunks no longer wanted.
/// </summary>
public partial class WorldStreamer : Node3D
{
    /// <summary>Chunks loaded in every horizontal direction (a circle of this radius).</summary>
    [Export] public int HorizontalRadius { get; set; } = 5;

    /// <summary>
    /// Bands loaded below and above the target's band. The defaults cover the whole
    /// column so towers are never cut off; shrink them once interiors make bands heavy.
    /// </summary>
    [Export] public int BandsBelow { get; set; } = 2;
    [Export] public int BandsAbove { get; set; } = 10;

    /// <summary>Generation threads. 0 picks half the CPU's threads, between 1 and 4.</summary>
    [Export] public int WorkerThreads { get; set; } = 0;

    /// <summary>Main-thread time per frame spent creating chunk nodes (at least one column is always added).</summary>
    [Export] public float NodeBudgetMs { get; set; } = 3f;

    /// <summary>Chunks built synchronously at startup so the player does not fall through the world.</summary>
    [Export] public int StartupChunks { get; set; } = 120;

    public Node3D? Target { get; set; }

    /// <summary>
    /// The main thread's generator, set before the streamer enters the tree (Main creates it
    /// from the world seed). Workers get their own copies.
    /// </summary>
    public CityGenerator Generator { get; set; } = null!;

    public int LoadedCount => _loaded.Count;

    /// <summary>Columns waiting for a worker, being built, or built and waiting for nodes.</summary>
    public int PendingCount
    {
        get
        {
            lock (_lock) return _jobs.Count + _busy.Count;
        }
    }

    public int WorkerCount => _workers.Count;

    private readonly Dictionary<ChunkCoord, Node3D> _loaded = new();
    private HashSet<ChunkCoord> _wanted = new();
    private ChunkCoord? _center;
    private bool _jobsStale = true;
    private readonly HashSet<(int X, int Z)> _failed = new(); // columns that threw; not retried

    // Shared with the workers; guarded by _lock.
    private readonly object _lock = new();
    private readonly List<ColumnJob> _jobs = new();             // nearest first
    private readonly HashSet<(int X, int Z)> _busy = new();     // taken by a worker, until its nodes are made
    private bool _stopping;

    private readonly ConcurrentQueue<ColumnResult> _results = new();
    private readonly List<Thread> _workers = new();

    /// <summary>One column to build: the bands wanted when it was queued.</summary>
    private readonly record struct ColumnJob(int X, int Z, int LowBand, int HighBand);

    private sealed record ColumnResult(int X, int Z, List<ChunkMesh> Chunks, Exception? Error);

    public override void _Ready()
    {
        _stopping = false;
        if (Target is not null)
        {
            _center = Center();
            _wanted = WantedChunks(_center.Value);
            BuildStartupChunks();
        }

        int threads = WorkerThreads > 0 ? WorkerThreads : Math.Clamp(System.Environment.ProcessorCount / 2, 1, 4);
        for (int k = 0; k < threads; k++)
        {
            var generator = new CityGenerator(Generator.Config, Generator.WorldSeed);
            var thread = new Thread(() => WorkerLoop(generator)) { IsBackground = true, Name = $"ChunkWorker{k}" };
            _workers.Add(thread);
            thread.Start();
        }
    }

    public override void _Process(double delta)
    {
        UpdateWanted();
        AddFinishedColumns();
        if (_jobsStale) QueueJobs();
    }

    public override void _ExitTree()
    {
        lock (_lock)
        {
            _stopping = true;
            _jobs.Clear();
            Monitor.PulseAll(_lock);
        }

        foreach (var thread in _workers) thread.Join();
        _workers.Clear();
    }

    private ChunkCoord Center()
    {
        var p = Target!.GlobalPosition;
        return ChunkCoord.FromWorld(p.X, p.Y, p.Z, Generator.Config);
    }

    private void UpdateWanted()
    {
        if (Target is null) return;

        var center = Center();
        if (center == _center) return;
        _center = center;
        _wanted = WantedChunks(center);

        foreach (var coord in _loaded.Keys.Where(c => !_wanted.Contains(c)).ToList())
        {
            _loaded[coord].QueueFree();
            _loaded.Remove(coord);
        }

        _jobsStale = true;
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

    /// <summary>The nearest missing chunks, built here and now so there is ground under the player on the first frame.</summary>
    private void BuildStartupChunks()
    {
        var center = _center!.Value;
        var nearest = _wanted
            .OrderBy(c => DistanceSquared(c, center))
            .ThenBy(c => (c.X, c.Y, c.Z))
            .Take(StartupChunks);
        foreach (var coord in nearest)
        {
            var node = ChunkMeshBuilder.Build(Generator.BuildChunk(coord));
            AddChild(node);
            _loaded[coord] = node;
        }
    }

    /// <summary>Replaces the job list with every column that still misses a wanted chunk and is not already being built.</summary>
    private void QueueJobs()
    {
        _jobsStale = false;
        if (_center is not { } center) return;

        var missing = new Dictionary<(int X, int Z), (int Low, int High)>();
        foreach (var coord in _wanted)
        {
            if (_loaded.ContainsKey(coord)) continue;

            var column = (coord.X, coord.Z);
            missing[column] = missing.TryGetValue(column, out var range)
                ? (Math.Min(range.Low, coord.Y), Math.Max(range.High, coord.Y))
                : (coord.Y, coord.Y);
        }

        lock (_lock)
        {
            _jobs.Clear();
            foreach (var (column, range) in missing)
            {
                if (_busy.Contains(column) || _failed.Contains(column)) continue;
                _jobs.Add(new ColumnJob(column.X, column.Z, range.Low, range.High));
            }

            _jobs.Sort((a, b) => ColumnDistance(a, center).CompareTo(ColumnDistance(b, center)));
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>Creates nodes for finished columns until the frame's budget runs out.</summary>
    private void AddFinishedColumns()
    {
        var clock = Stopwatch.StartNew();
        while (_results.TryDequeue(out var result))
        {
            if (result.Error is not null)
            {
                GD.PushError($"Chunk column ({result.X}, {result.Z}) failed to generate: {result.Error}");
                _failed.Add((result.X, result.Z));
            }

            foreach (var chunk in result.Chunks)
            {
                // The player may have moved on while this column was being built.
                if (!_wanted.Contains(chunk.Coord) || _loaded.ContainsKey(chunk.Coord)) continue;

                var node = ChunkMeshBuilder.Instantiate(chunk);
                AddChild(node);
                _loaded[chunk.Coord] = node;
            }

            lock (_lock) _busy.Remove((result.X, result.Z));
            _jobsStale = true; // the player may have changed bands while it was built
            if (clock.Elapsed.TotalMilliseconds > NodeBudgetMs) break;
        }
    }

    private void WorkerLoop(CityGenerator generator)
    {
        while (true)
        {
            ColumnJob job;
            lock (_lock)
            {
                while (!_stopping && _jobs.Count == 0) Monitor.Wait(_lock);
                if (_stopping) return;

                job = _jobs[0];
                _jobs.RemoveAt(0);
                _busy.Add((job.X, job.Z));
            }

            var chunks = new List<ChunkMesh>();
            Exception? error = null;
            try
            {
                for (int band = job.LowBand; band <= job.HighBand; band++)
                {
                    chunks.Add(ChunkMeshBuilder.Prepare(generator.BuildChunk(new ChunkCoord(job.X, band, job.Z))));
                }
            }
            catch (Exception e)
            {
                error = e;
            }

            _results.Enqueue(new ColumnResult(job.X, job.Z, chunks, error));
        }
    }

    private static int ColumnDistance(ColumnJob job, ChunkCoord center)
    {
        int dx = job.X - center.X, dz = job.Z - center.Z;
        return dx * dx + dz * dz;
    }

    private static int DistanceSquared(ChunkCoord a, ChunkCoord b)
    {
        int dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }
}
