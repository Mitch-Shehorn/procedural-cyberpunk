namespace Deniable.Generation;

/// <summary>
/// Stable integer hashing for seeding. Every machine and every .NET version must
/// produce the same values, or co-op clients would generate different cities.
///
/// Never use System.HashCode (randomized per process) or System.Random
/// (implementation can change between runtimes) for anything that shapes the world.
/// </summary>
public static class DeterministicHash
{
    /// <summary>SplitMix64 finalizer: good avalanche, cheap, fully specified.</summary>
    public static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public static ulong Combine(ulong seed, long value) => Mix(seed ^ Mix(unchecked((ulong)value)));

    public static ulong Hash(ulong seed, long a) => Combine(seed, a);

    public static ulong Hash(ulong seed, long a, long b) => Combine(Combine(seed, a), b);

    public static ulong Hash(ulong seed, long a, long b, long c) => Combine(Combine(Combine(seed, a), b), c);

    public static ulong Hash(ulong seed, long a, long b, long c, long d) =>
        Combine(Combine(Combine(Combine(seed, a), b), c), d);

    /// <summary>
    /// Salts keep independent decisions from sharing a random stream.
    /// Add new salts at the end; never renumber existing ones, or every saved seed changes.
    /// </summary>
    public static class Salt
    {
        public const long Column = 1;
        public const long DistrictPoint = 2;
        public const long DistrictType = 3;
        public const long Lots = 4;
        public const long Buildings = 5;
        public const long Connectors = 6;
        public const long TunnelAccess = 7; // retired (append-only: never reuse or renumber)
        public const long RoadNode = 8;
        public const long RoadEdge = 9;
        public const long RoadDiagonal = 10;
        public const long StreetWarp = 11;
        public const long LotCandidates = 12;
        public const long LotPriority = 13; // retired
        public const long Terrain = 14;
        public const long TerraceRamp = 15; // retired
        public const long Entrances = 16;
        public const long Parking = 17;
        public const long BuildingForm = 18;
        public const long GroundCover = 19;
        public const long Places = 20;
        public const long Megastructures = 21;
        public const long Corporate = 22;
        public const long Ruins = 23;
        public const long Landmarks = 24;
        public const long Canals = 25;
    }
}
