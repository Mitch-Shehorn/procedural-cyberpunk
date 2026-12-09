using System;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// The first screen: a world seed (letters and digits, pre-filled with the default) and buttons
/// to roll a random one, generate the world, or quit. Everyone who types the same seed gets
/// the same city.
/// </summary>
public partial class StartMenu : Control
{
    /// <summary>Characters a random seed is made of: no 0/O or 1/I, so seeds read back easily.</summary>
    private const string SeedAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const int RandomSeedLength = 10;

    private static readonly Random Dice = new();

    private LineEdit _seed = null!;
    private Label _status = null!;
    private Button _random = null!, _generate = null!;

    /// <summary>Raised with the seed text when the player asks for a world.</summary>
    public event Action<string>? GenerateRequested;

    public event Action? QuitRequested;

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var column = Ui.Screen(this);

        column.AddChild(Ui.Text("DENIABLE", 72, Ui.Accent));
        column.AddChild(Ui.Text($"Prototype {Version.Current}", 16, Ui.Muted));
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0f, 24f) });

        column.AddChild(Ui.Text("World seed", 18, Ui.Muted));
        _seed = new LineEdit
        {
            Text = WorldSeeds.Default,
            MaxLength = WorldSeeds.MaxLength,
            PlaceholderText = WorldSeeds.Default,
            Alignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(420f, 48f),
        };
        _seed.AddThemeFontSizeOverride("font_size", 24);
        _seed.TextChanged += KeepLettersAndDigits;
        _seed.TextSubmitted += _ => Generate();
        column.AddChild(_seed);
        column.AddChild(Ui.Text("Letters and numbers. Share a seed and others get the same city.", 14, Ui.Muted));

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 12);
        _random = Ui.Button("Generate random");
        _random.Pressed += RollRandomSeed;
        _generate = Ui.Button("Generate world");
        _generate.Pressed += Generate;
        buttons.AddChild(_random);
        buttons.AddChild(_generate);
        column.AddChild(buttons);

        var quit = Ui.Button("Quit");
        quit.Pressed += () => QuitRequested?.Invoke();
        var quitRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        quitRow.AddChild(quit);
        column.AddChild(quitRow);

        _status = Ui.Text("", 18, Ui.Muted);
        column.AddChild(_status);

        _generate.GrabFocus();
    }

    private void KeepLettersAndDigits(string text)
    {
        string kept = WorldSeeds.Normalize(text);
        if (kept == text) return;

        int caret = _seed.CaretColumn;
        _seed.Text = kept;
        _seed.CaretColumn = Math.Min(caret, kept.Length);
    }

    private void RollRandomSeed()
    {
        var chars = new char[RandomSeedLength];
        for (int k = 0; k < chars.Length; k++) chars[k] = SeedAlphabet[Dice.Next(SeedAlphabet.Length)];
        _seed.Text = new string(chars);
    }

    private async void Generate()
    {
        string seed = WorldSeeds.Normalize(_seed.Text);
        if (seed.Length == 0) seed = WorldSeeds.Default;

        _seed.Editable = false;
        _random.Disabled = _generate.Disabled = true;
        _status.Text = "Generating world...";

        // Let the message show before the first chunks are built.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GenerateRequested?.Invoke(seed);
    }
}
