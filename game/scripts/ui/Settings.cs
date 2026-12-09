using Godot;

namespace Deniable;

/// <summary>Player settings kept between sessions, in the user data folder (user://settings.cfg).</summary>
public static class Settings
{
    private const string FilePath = "user://settings.cfg";

    public const float DefaultMouseSensitivity = 0.0025f;

    public static float MouseSensitivity { get; set; } = DefaultMouseSensitivity;

    public static void Load()
    {
        var file = new ConfigFile();
        if (file.Load(FilePath) != Error.Ok) return;

        MouseSensitivity = file.GetValue("input", "mouse_sensitivity", DefaultMouseSensitivity).AsSingle();
    }

    public static void Save()
    {
        var file = new ConfigFile();
        file.SetValue("input", "mouse_sensitivity", MouseSensitivity);
        file.Save(FilePath);
    }
}
