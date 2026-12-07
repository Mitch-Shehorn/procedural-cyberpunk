namespace Deniable.Generation;

/// <summary>
/// Address of one chunk. X and Z are horizontal; Y is the vertical band index
/// (0 = street level up to one band height, -1 = the undercity just below the street).
/// </summary>
public readonly record struct ChunkCoord(int X, int Y, int Z)
{
    /// <summary>The chunk that contains a world-space point.</summary>
    public static ChunkCoord FromWorld(float x, float y, float z, WorldConfig config) => new(
        (int)MathF.Floor(x / config.ChunkSize),
        (int)MathF.Floor(y / config.BandHeight),
        (int)MathF.Floor(z / config.ChunkSize));

    public override string ToString() => $"({X}, {Y}, {Z})";
}
