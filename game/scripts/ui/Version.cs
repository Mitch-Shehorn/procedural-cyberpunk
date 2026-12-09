using Godot;

namespace Deniable;

/// <summary>
/// The build's version, from Project Settings > Application > Config > Version. The release
/// build on GitHub stamps the tag there (for example v0.1); builds run from the editor say "dev".
/// </summary>
public static class Version
{
    public static string Current
    {
        get
        {
            string version = ProjectSettings.GetSetting("application/config/version", "dev").AsString();
            return string.IsNullOrWhiteSpace(version) ? "dev" : version;
        }
    }
}
