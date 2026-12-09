using Godot;

namespace Deniable;

/// <summary>Small helpers so the menus, built in code, look alike.</summary>
public static class Ui
{
    public static readonly Color Background = new(0.05f, 0.04f, 0.09f, 0.92f);
    public static readonly Color Accent = new(1f, 0.35f, 0.75f);
    public static readonly Color Muted = new(0.7f, 0.68f, 0.8f);

    public static Label Text(string text, int size = 18, Color? color = null)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? Colors.White);
        return label;
    }

    public static Button Button(string text)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(200f, 44f) };
        button.AddThemeFontSizeOverride("font_size", 18);
        return button;
    }

    /// <summary>A full-screen dimmed backdrop with a centered column to put things in.</summary>
    public static VBoxContainer Screen(Control parent)
    {
        parent.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        var backdrop = new ColorRect { Color = Background };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        parent.AddChild(backdrop);

        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        parent.AddChild(center);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        center.AddChild(column);
        return column;
    }
}
