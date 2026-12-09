using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>On-screen readout for tuning the generator. F3 toggles it.</summary>
public partial class DebugOverlay : Label
{
    public WorldStreamer? Streamer { get; set; }

    public PlayerController? Player { get; set; }

    public string SeedText { get; set; } = "";

    public override void _Ready()
    {
        Position = new Vector2(12f, 12f);
        AddThemeColorOverride("font_color", Colors.White);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 4);
    }

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed("toggle_debug")) Visible = !Visible;
        if (!Visible || Streamer is null || Player is null) return;

        var p = Player.GlobalPosition;
        var config = Streamer.Generator.Config;
        var chunk = ChunkCoord.FromWorld(p.X, p.Y, p.Z, config);
        var district = Streamer.Generator.Districts.GetDistrict(p.X, p.Z);

        Text =
            $"FPS {Engine.GetFramesPerSecond()}\n" +
            $"Seed {SeedText}\n" +
            $"Position {p.X:F1}, {p.Y:F1}, {p.Z:F1}\n" +
            $"Chunk {chunk}  band {chunk.Y}\n" +
            $"District {district}\n" +
            $"Chunks loaded {Streamer.LoadedCount}, columns pending {Streamer.PendingCount} ({Streamer.WorkerCount} workers)\n" +
            $"Mode {(Player.Noclip ? "noclip" : "walk")}\n" +
            "\nWASD move  Shift sprint  Space jump/up  Ctrl down\nN noclip  F3 hide  F12 report  Esc menu";
    }
}
