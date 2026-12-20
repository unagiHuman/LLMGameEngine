using System.Runtime.CompilerServices;
namespace Engine.Physics.SoftStep;

// jobs zero-alloc: Array.Sort on a uint[] range allocates 48 B per call under NativeAOT (CoreCLR: 0 B), and the
// removal and wake paths sort every tick. Ascending order of plain integers has one result, so the order is the
// same as Array.Sort's. Insertion sort for short ranges, heap sort above (no recursion, no allocation).
internal static class SoftSort
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Sort(uint[] a, int count)
    {
        if (count < 2) return;
        if (count <= 16)
        {
            for (int i = 1; i < count; i++)
            {
                uint v = a[i]; int j = i - 1;
                while (j >= 0 && a[j] > v) { a[j + 1] = a[j]; j--; }
                a[j + 1] = v;
            }
            return;
        }
        for (int i = count / 2 - 1; i >= 0; i--) Down(a, i, count);
        for (int end = count - 1; end > 0; end--)
        {
            (a[0], a[end]) = (a[end], a[0]);
            Down(a, 0, end);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Down(uint[] a, int i, int n)
    {
        uint v = a[i];
        while (true)
        {
            int c = 2 * i + 1;
            if (c >= n) break;
            if (c + 1 < n && a[c + 1] > a[c]) c++;
            if (a[c] <= v) break;
            a[i] = a[c]; i = c;
        }
        a[i] = v;
    }
}
