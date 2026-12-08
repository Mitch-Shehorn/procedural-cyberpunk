using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// Entry point. Builds the prototype scene in code so the .tscn stays trivial
/// and merge-friendly while the project structure is still moving.
/// </summary>
public partial class Main : Node3D
{
    /// <summary>The world seed. Select the Main node in the editor to change it.</summary>
    [Export] public long WorldSeed { get; set; } = 1337;

    public override void _Ready()
    {
        InputSetup.EnsureActions();

        var generator = new CityGenerator(WorldConfig.Default, unchecked((ulong)WorldSeed));
        var spawn = generator.FindSpawnPoint();

        AddChild(BuildEnvironment());
        AddChild(new DirectionalLight3D
        {
            Name = "Moonlight",
            RotationDegrees = new Vector3(-55f, -35f, 0f),
            LightColor = new Color(0.75f, 0.8f, 1f),
            LightEnergy = 0.6f,
            ShadowEnabled = true,
        });

        // The player goes in first so the streamer can load the spawn area synchronously in its _Ready.
        var player = new PlayerController { Name = "Player", Position = new Vector3(spawn.X, spawn.Y, spawn.Z) };
        AddChild(player);

        var world = new WorldStreamer { Name = "World", Generator = generator, Target = player };
        AddChild(world);

        var hud = new CanvasLayer { Name = "Hud" };
        hud.AddChild(new DebugOverlay { Name = "DebugOverlay", Streamer = world, Player = player });
        AddChild(hud);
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
        };

        return new WorldEnvironment { Name = "Environment", Environment = environment };
    }
}
