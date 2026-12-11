using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// Entry point. Shows the start menu, then builds a play session (player, world streamer, HUD,
/// pause menu, report key) for the chosen seed, and tears it down again on the way back.
/// Built in code so the .tscn stays trivial and merge-friendly.
/// </summary>
public partial class Main : Node3D
{
    /// <summary>For development: a seed here skips the start menu when running from the editor.</summary>
    [Export] public string SkipMenuWithSeed { get; set; } = "";

    private CanvasLayer _menuLayer = null!;
    private Node3D? _session;

    public override void _Ready()
    {
        InputSetup.EnsureActions();
        Settings.Load();
        DisplayServer.WindowSetTitle($"Deniable {Version.Current}");

        AddChild(BuildEnvironment());
        AddChild(new DirectionalLight3D
        {
            Name = "Moonlight",
            RotationDegrees = new Vector3(-55f, -35f, 0f),
            LightColor = new Color(0.75f, 0.8f, 1f),
            LightEnergy = 0.6f,
            ShadowEnabled = true,
        });

        _menuLayer = new CanvasLayer { Name = "Menus", Layer = 10 };
        AddChild(_menuLayer);

        string skip = WorldSeeds.Normalize(SkipMenuWithSeed);
        if (skip.Length > 0) StartWorld(skip);
        else ShowStartMenu();
    }

    private void ShowStartMenu()
    {
        GetTree().Paused = false;
        _session?.QueueFree();
        _session = null;

        var menu = new StartMenu { Name = "StartMenu" };
        menu.GenerateRequested += seed =>
        {
            menu.QueueFree();
            StartWorld(seed);
        };
        menu.QuitRequested += () => GetTree().Quit();
        _menuLayer.AddChild(menu);
    }

    private void StartWorld(string seedText)
    {
        var generator = new CityGenerator(WorldConfig.Default, WorldSeeds.FromText(seedText));
        var spawn = generator.FindSpawnPoint();
        _session = new Node3D { Name = "Session" };

        // The player goes in first so the streamer can load the spawn area synchronously in its _Ready.
        var player = new PlayerController
        {
            Name = "Player",
            Position = new Vector3(spawn.X, spawn.Y, spawn.Z),
            MouseSensitivity = Settings.MouseSensitivity,
        };
        _session.AddChild(player);

        var world = new WorldStreamer { Name = "World", Generator = generator, Target = player };
        _session.AddChild(world);
        _session.AddChild(new LandmarkLayer
        {
            Name = "Landmarks",
            Generator = generator,
            Target = player,
            LoadedRadius = world.HorizontalRadius * WorldConfig.Default.ChunkSize,
        });

        var hud = new CanvasLayer { Name = "Hud" };
        hud.AddChild(new DebugOverlay { Name = "DebugOverlay", Streamer = world, Player = player, SeedText = seedText });
        hud.AddChild(VersionTag(seedText));
        hud.AddChild(new Reporter { Name = "Reporter", SeedText = seedText, Player = player });

        var pause = new PauseMenu { Name = "PauseMenu", SeedText = seedText, Player = player };
        pause.MainMenuRequested += () => Callable.From(ShowStartMenu).CallDeferred();
        pause.QuitRequested += () => GetTree().Quit();
        hud.AddChild(pause);

        _session.AddChild(hud);
        AddChild(_session);
    }

    /// <summary>Always on screen, bottom right, so every screenshot says which build and city it shows.</summary>
    private static Label VersionTag(string seedText)
    {
        var label = new Label
        {
            Text = $"Deniable {Version.Current}   seed {seedText}",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        label.OffsetRight = -12f;
        label.OffsetBottom = -8f;
        label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.7f));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 4);
        return label;
    }

    private static WorldEnvironment BuildEnvironment()
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.05f, 0.04f, 0.09f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.35f, 0.3f, 0.45f),
            AmbientLightEnergy = 0.6f,
            FogEnabled = true,
            FogLightColor = new Color(0.12f, 0.08f, 0.18f),
            FogDensity = 0.004f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            // Screen-space reflections: the canals mirror the lights along them.
            SsrEnabled = true,
            SsrMaxSteps = 64,
            SsrFadeIn = 0.15f,
            SsrFadeOut = 2f,
            SsrDepthTolerance = 0.2f,
            // A little bloom, so neon and its reflections glow.
            GlowEnabled = true,
            GlowIntensity = 0.6f,
            GlowBloom = 0.05f,
            GlowHdrThreshold = 1.1f,
        };

        return new WorldEnvironment { Name = "Environment", Environment = environment };
    }
}
