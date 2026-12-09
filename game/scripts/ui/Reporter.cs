using System;
using System.IO;
using Godot;

namespace Deniable;

/// <summary>
/// F12 saves a screenshot for a bug report to a "Deniable Reports" folder on the desktop, named
/// with the version, seed, position and time, so a tester's report says exactly where to look.
/// </summary>
public partial class Reporter : Label
{
    private const double ToastSeconds = 4.0;

    public string SeedText { get; init; } = "";

    public PlayerController Player { get; init; } = null!;

    private double _toastLeft;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.CenterTop);
        HorizontalAlignment = HorizontalAlignment.Center;
        GrowHorizontal = GrowDirection.Both;
        Position = new Vector2(Position.X, 24f);
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeFontSizeOverride("font_size", 18);
        AddThemeColorOverride("font_color", Colors.White);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 6);
        Visible = false;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!@event.IsActionPressed("report")) return;

        GetViewport().SetInputAsHandled();
        Save();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;

        _toastLeft -= delta;
        if (_toastLeft <= 0) Visible = false;
    }

    private void Save()
    {
        // The frame as it was last drawn, before this message appears on it.
        var image = GetViewport().GetTexture().GetImage();

        var p = Player.GlobalPosition;
        string name = $"Deniable_{Version.Current}_{SeedText}_x{p.X:F0}_y{p.Y:F0}_z{p.Z:F0}_{DateTime.Now:yyyy-MM-dd_HHmmss}.png";
        string folder = ReportFolder();

        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            var error = image.SavePng(path);
            Toast(error == Error.Ok ? $"Screenshot saved: {folder}{Path.DirectorySeparatorChar}{name}" : $"Could not save the screenshot ({error})");
        }
        catch (Exception e)
        {
            Toast($"Could not save the screenshot: {e.Message}");
        }
    }

    /// <summary>"Deniable Reports" on the desktop, or in the game's data folder if there is no desktop.</summary>
    private static string ReportFolder()
    {
        string desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop)) desktop = OS.GetUserDataDir();
        return Path.Combine(desktop, "Deniable Reports");
    }

    private void Toast(string message)
    {
        Text = message;
        Visible = true;
        _toastLeft = ToastSeconds;
    }
}
