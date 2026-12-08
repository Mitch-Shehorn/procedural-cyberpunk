namespace Deniable.Generation;

/// <summary>Deterministic 2D value noise built on <see cref="DeterministicHash"/>.</summary>
public static class Noise
{
    /// <summary>Smooth noise in [-1, 1] with features about one unit apart.</summary>
    public static float Value(ulong seed, float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);

        float a = Lattice(seed, x0, y0), b = Lattice(seed, x0 + 1, y0);
        float c = Lattice(seed, x0, y0 + 1), d = Lattice(seed, x0 + 1, y0 + 1);

        float top = a + (b - a) * sx, bottom = c + (d - c) * sx;
        return top + (bottom - top) * sy;
    }

    private static float Lattice(ulong seed, int x, int y) =>
        new Rng(DeterministicHash.Hash(seed, x, y)).NextFloat() * 2f - 1f;
}
