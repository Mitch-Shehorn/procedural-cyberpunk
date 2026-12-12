namespace Deniable.Generation;

/// <summary>Deterministic 2D value noise built on <see cref="DeterministicHash"/>.</summary>
public static class Noise
{
    /// <summary>Smooth noise in [-1, 1] with features about one unit apart.</summary>
    public static float Value(ulong seed, float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        return Blend(Lattice(seed, x0, y0), Lattice(seed, x0 + 1, y0), Lattice(seed, x0, y0 + 1), Lattice(seed, x0 + 1, y0 + 1),
            x - x0, y - y0);
    }

    /// <summary>
    /// Same as <see cref="Value"/>, but remembers the last lattice square it looked up in
    /// <paramref name="cache"/>: nearby samples (every height under one chunk) then skip the
    /// hashing. Results are identical.
    /// </summary>
    public static float Value(ulong seed, float x, float y, ref LatticeCache cache)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        if (!cache.Valid || cache.X0 != x0 || cache.Y0 != y0)
        {
            cache = new LatticeCache(x0, y0, Lattice(seed, x0, y0), Lattice(seed, x0 + 1, y0),
                Lattice(seed, x0, y0 + 1), Lattice(seed, x0 + 1, y0 + 1));
        }

        return Blend(cache.A, cache.B, cache.C, cache.D, x - x0, y - y0);
    }

    /// <summary>The four corner values of one lattice square (see <see cref="Value(ulong, float, float, ref LatticeCache)"/>).</summary>
    public readonly record struct LatticeCache(int X0, int Y0, float A, float B, float C, float D)
    {
        public bool Valid { get; } = true;
    }

    private static float Blend(float a, float b, float c, float d, float fx, float fy)
    {
        float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);
        float top = a + (b - a) * sx, bottom = c + (d - c) * sx;
        return top + (bottom - top) * sy;
    }

    private static float Lattice(ulong seed, int x, int y) =>
        new Rng(DeterministicHash.Hash(seed, x, y)).NextFloat() * 2f - 1f;
}
