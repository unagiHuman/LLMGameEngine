using System.Numerics;
using Engine.Physics.Grains;

internal static partial class Program
{
    private static bool GrainRootChecks()
    {
        // The independent oracle compares squared half-integer boundaries in
        // UInt128. It uses neither floating point nor the implementation's Newton path.
        static bool Check(ulong value)
        {
            long answer = GrainVector.Root(value);
            if (answer < 0 || answer > 1L << 32) return false;
            UInt128 twice = (UInt128)(ulong)answer * 2, scaled = (UInt128)value * 4;
            if (answer != 0 && scaled <= (twice - 1) * (twice - 1)) return false;
            if (scaled >= (twice + 1) * (twice + 1)) return false;
            return answer == PreviousGrainRoot(value);
        }
        static bool CheckBounded(UInt128 value) => value > ulong.MaxValue || Check((ulong)value);

        for (ulong value = 0; value < 65536; value++)
            if (!Check(value)) return false;

        for (int bit = 0; bit < 64; bit++)
        {
            ulong value = 1UL << bit;
            if (!Check(value) || !Check(value - 1) || !Check(value + 1) || !Check(value + 2)) return false;
            if (value >= 2 && !Check(value - 2)) return false;
        }

        ulong[] roots = [0, 1, 2, 3, 4, 5, 7, 15, 16, 31, 32, 63, 64, 127, 128,
            255, 256, 511, 512, 1023, 1024, 4095, 4096, 65535, 65536, 1048575, 1048576,
            int.MaxValue, 2147483648, uint.MaxValue - 1UL, uint.MaxValue];
        foreach (ulong root in roots)
        {
            UInt128 square = (UInt128)root * root;
            if (!CheckBounded(square) || !CheckBounded(square + 1)
                || !CheckBounded(square + root) || !CheckBounded(square + root + 1)) return false;
            if (root != 0 && (!CheckBounded(square - 1) || !CheckBounded(square - root)
                || !CheckBounded(square - root + 1))) return false;
        }

        if (!Check(ulong.MaxValue) || !Check(ulong.MaxValue - 1)
            || !Check(ulong.MaxValue - uint.MaxValue)) return false;

        ulong seed = 0x4f1bbcdc676541adUL;
        for (int sample = 0; sample < 32768; sample++)
        {
            // Fixed xorshift sequence covers the full input domain without System.Random.
            seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17;
            if (!Check(seed)) return false;
            ulong root = seed & uint.MaxValue;
            UInt128 square = (UInt128)root * root;
            if (!CheckBounded(square) || !CheckBounded(square + root)
                || !CheckBounded(square + root + 1)) return false;
        }
        return true;
    }

    // Kept only in the fixture to certify the previous nearest-integer contract.
    private static long PreviousGrainRoot(ulong value)
    {
        if (value == 0) return 0;
        ulong root = 1UL << ((BitOperations.Log2(value) + 2) / 2);
        while (true)
        {
            ulong next = (root + value / root) >> 1;
            if (next >= root) break;
            root = next;
        }
        if (value - root * root > root) root++;
        return checked((long)root);
    }
}
