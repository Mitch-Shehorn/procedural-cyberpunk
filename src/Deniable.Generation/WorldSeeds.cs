using System.Text;

namespace Deniable.Generation;

/// <summary>
/// Seeds people can type and share: letters and digits, case ignored. The same text gives the
/// same city on every machine.
/// </summary>
public static class WorldSeeds
{
    public const int MaxLength = 16;

    /// <summary>The seed a new player starts with: a flat downtown start.</summary>
    public const string Default = "RAINCITY";

    /// <summary>The text as a seed is read: letters and digits only, upper case, at most <see cref="MaxLength"/>.</summary>
    public static string Normalize(string text)
    {
        var kept = new StringBuilder(MaxLength);
        foreach (char c in text)
        {
            if (kept.Length == MaxLength) break;
            if (c is >= 'a' and <= 'z') kept.Append((char)(c - 'a' + 'A'));
            else if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') kept.Append(c);
        }

        return kept.ToString();
    }

    /// <summary>The world seed for some text: FNV-1a over its normalized characters, then mixed.</summary>
    public static ulong FromText(string text)
    {
        ulong hash = 0xCBF29CE484222325UL;
        foreach (char c in Normalize(text))
        {
            hash ^= c;
            hash *= 0x100000001B3UL;
        }

        return DeterministicHash.Mix(hash);
    }
}
