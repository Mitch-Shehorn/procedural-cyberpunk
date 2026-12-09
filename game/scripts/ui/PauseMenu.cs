using System;
using Godot;

namespace Deniable;

/// <summary>Esc menu: resume, the seed to share, mouse sensitivity, controls, back to the start menu, quit.</summary>
public partial class PauseMenu : Control
{
    public string SeedText { get; init; } = "";

    public PlayerController Player { get; init; } = null!;

    public event Action? MainMenuRequested;

    public event Action? QuitRequested;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Visible = false;
        var column = Ui.Screen(this);

        column.AddChild(Ui.Text("PAUSED", 48, Ui.Accent));
        column.AddChild(Ui.Text($"Seed {SeedText}    Version {Version.Current}", 18, Ui.Muted));

        var resume = Ui.Button("Resume");
        resume.Pressed += Close;
        column.AddChild(Centered(resume));

        column.AddChild(Ui.Text("Mouse sensitivity", 16, Ui.Muted));
        var sensitivity = new HSlider
        {
            MinValue = 0.0005, MaxValue = 0.008, Step = 0.0001,
            Value = Settings.MouseSensitivity,
            CustomMinimumSize = new Vector2(360f, 24f),
        };
        sensitivity.ValueChanged += value =>
        {
            Settings.MouseSensitivity = (float)value;
            Player.MouseSensitivity = (float)value;
            Settings.Save();
        };
        column.AddChild(Centered(sensitivity));

        column.AddChild(Ui.Text(
            "WASD move    Shift sprint    Space jump    Mouse look\n" +
            "N fly (noclip): Space up, Ctrl down    F3 info    F12 report    Esc menu",
            15, Ui.Muted));

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 12);
        var menu = Ui.Button("Start menu");
        menu.Pressed += () =>
        {
            GetTree().Paused = false;
            MainMenuRequested?.Invoke();
        };
        var quit = Ui.Button("Quit");
        quit.Pressed += () => QuitRequested?.Invoke();
        buttons.AddChild(menu);
        buttons.AddChild(quit);
        column.AddChild(buttons);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!@event.IsActionPressed("pause")) return;

        if (Visible) Close();
        else Open();
        GetViewport().SetInputAsHandled();
    }

    private void Open()
    {
        Visible = true;
        GetTree().Paused = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private void Close()
    {
        Visible = false;
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    private static CenterContainer Centered(Control control)
    {
        var center = new CenterContainer();
        center.AddChild(control);
        return center;
    }
}
