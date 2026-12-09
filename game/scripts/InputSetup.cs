using Godot;

namespace Deniable;

/// <summary>
/// Registers input actions at startup so the prototype runs without editing the
/// Input Map by hand. Move these into Project Settings > Input Map once controls settle.
/// </summary>
public static class InputSetup
{
    public static void EnsureActions()
    {
        AddKey("move_forward", Key.W);
        AddKey("move_back", Key.S);
        AddKey("move_left", Key.A);
        AddKey("move_right", Key.D);
        AddKey("jump", Key.Space);
        AddKey("sprint", Key.Shift);
        AddKey("descend", Key.Ctrl);
        AddKey("toggle_noclip", Key.N);
        AddKey("pause", Key.Escape);
        AddKey("toggle_debug", Key.F3);
        AddKey("report", Key.F12);
    }

    private static void AddKey(string action, Key key)
    {
        if (InputMap.HasAction(action)) return;

        InputMap.AddAction(action);
        InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
    }
}
