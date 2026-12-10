using System;
using System.Collections.Generic;
using Deniable.Generation;
using Godot;

namespace Deniable;

/// <summary>
/// A placeholder facade for gray-box buildings: a floor slab line every floor and a window in
/// every 3 m bay, some of them lit. Plain boxes give the eye nothing to measure by; a grid of
/// person-sized windows does, so buildings read at their true size.
///
/// The texture covers 4 bays by 4 floors (12 m by 16 m), so lit windows repeat only that often.
/// Mesh UVs are in meters (see <see cref="ChunkSurface"/>); the material scales them to the tile.
/// Roofs and undersides sample a plain stretch of wall.
/// </summary>
public static class Facade
{
    /// <summary>Width of one window bay. Floors are the generator's floor height (4 m).</summary>
    public const float BayWidth = 3f;

    public const float FloorHeight = 4f;

    private const int Bays = 4, Floors = 4, CellPixels = 64;

    /// <summary>Where flat faces (roofs, undersides) sample the texture, in meters: plain wall between two bays.</summary>
    public static readonly Vector2 PlainWallUv = new(BayWidth, -FloorHeight * 0.5f);

    private static ImageTexture? _albedo;
    private static readonly Dictionary<DistrictType, ImageTexture> Emission = new();

    public static void Apply(StandardMaterial3D material, DistrictType district)
    {
        if (_albedo is null) Build();

        material.AlbedoTexture = _albedo;
        material.Uv1Scale = new Vector3(1f / (Bays * BayWidth), 1f / (Floors * FloorHeight), 1f);
        material.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        material.EmissionEnabled = true;
        material.Emission = Colors.White;
        material.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
        material.EmissionTexture = Emission[district];
        material.EmissionEnergyMultiplier = 1.2f;
    }

    private static void Build()
    {
        const int size = CellPixels * Bays; // square: 4 bays wide, 4 floors tall
        var albedo = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var emission = new Dictionary<DistrictType, Image>();
        foreach (var district in Enum.GetValues<DistrictType>()) emission[district] = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int bay = x / CellPixels, floor = y / CellPixels;
            float u = (x % CellPixels + 0.5f) / CellPixels;
            float v = (y % CellPixels + 0.5f) / CellPixels; // 0 at the top of a floor, 1 at its floor line

            bool slab = v > 0.93f;                                     // the floor slab, 0.28 m
            bool window = u > 0.12f && u < 0.88f && v > 0.22f && v < 0.78f; // sill at 0.9 m, head at 3.1 m

            float shade = slab ? 0.72f : window ? 0.22f : 1f;
            albedo.SetPixel(x, y, new Color(shade, shade, shade));
            foreach (var (district, image) in emission) image.SetPixel(x, y, window ? WindowLight(district, bay, floor) : Colors.Black);
        }

        albedo.GenerateMipmaps();
        _albedo = ImageTexture.CreateFromImage(albedo);
        foreach (var (district, image) in emission)
        {
            image.GenerateMipmaps();
            Emission[district] = ImageTexture.CreateFromImage(image);
        }
    }

    /// <summary>
    /// Which windows of the tile are lit in each district, row by row from the top floor down:
    /// W warm, C cool, N pink neon, G green neon, S sodium, D dim, . dark. Scattered so the repeat
    /// is hard to spot. Corporate towers burn cold and bright all night; markets glow warm and
    /// neon; housing is warm and half asleep; industry shows a few sodium lights; the Slag is
    /// mostly dark.
    /// </summary>
    private static string[] LitWindows(DistrictType district) => district switch
    {
        DistrictType.CorpCore => new[] { "CC.C", "C.CC", ".CCC", "CC.C" },
        DistrictType.Market => new[] { "W.N.", ".WGW", "N.W.", "W.GN" },
        DistrictType.Industrial => new[] { "S...", "...S", ".S..", "...." },
        DistrictType.Slag => new[] { "D...", "....", "..D.", "...." },
        _ => new[] { "C.W.", "..NW", ".W..", "W..C" },
    };

    private static Color WindowLight(DistrictType district, int bay, int floor) => LitWindows(district)[floor][bay] switch
    {
        'W' => new Color(1f, 0.78f, 0.48f),
        'C' => district == DistrictType.CorpCore ? new Color(0.7f, 0.88f, 1f) : new Color(0.55f, 0.82f, 1f),
        'N' => new Color(1f, 0.35f, 0.75f),
        'G' => new Color(0.35f, 1f, 0.55f),
        'S' => new Color(1f, 0.58f, 0.22f),
        'D' => new Color(0.55f, 0.38f, 0.22f),
        _ => Colors.Black,
    };
}
