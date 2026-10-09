using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Physics;

namespace Engine.Physics.AabbNative;

// ABI v1: caller-owned, valid buffers; six long columns of count elements,
// query[6] = minXYZ/maxXYZ, and hits[outputLength]. No pointer is retained.
// >=0 is the hit count; -1 is bad metadata/buffer shape or alias, -2 mode,
// -3 unavailable SIMD, -4 an unexpected managed exception. Invalid addresses
// are the caller's responsibility and are not a supported validation input.
internal static unsafe class NativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "aabb_kernel_abi_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static int Abi() => 1;

    [UnmanagedCallersOnly(EntryPoint = "aabb_kernel_capabilities_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static int Capabilities()
    {
        int mask = 0;
        for (int mode = 0; mode < 3; mode++)
        {
            try { AabbBatchKernel.Resolve((AabbKernelMode)mode); mask |= 1 << mode; }
            catch (PlatformNotSupportedException) { }
        }
        return mask;
    }

    [UnmanagedCallersOnly(EntryPoint = "aabb_kernel_scan_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static int Scan(int mode, int count, long* minX, long* minY, long* minZ,
        long* maxX, long* maxY, long* maxZ, long* query, byte* hits, int outputLength)
    {
        if (count < 0 || count > AabbBatchKernel.MaximumCount || outputLength < count || query == null
            || (count != 0 && (minX == null || minY == null || minZ == null
                || maxX == null || maxY == null || maxZ == null || hits == null))
            || (outputLength != 0 && hits == null)) return -1;
        if (mode is < 0 or > 3) return -2;
        try
        {
            var output = new Span<byte>(hits, outputLength);
            if (MemoryMarshal.AsBytes(new ReadOnlySpan<long>(query, 6)).Overlaps(output)) return -1;
            return AabbBatchKernel.Scan(new(minX, count), new(minY, count), new(minZ, count),
                new(maxX, count), new(maxY, count), new(maxZ, count),
                query[0], query[1], query[2], query[3], query[4], query[5],
                output, (AabbKernelMode)mode);
        }
        catch (PlatformNotSupportedException) { return -3; }
        catch (ArgumentException) { return -1; }
        catch (Exception) { return -4; }
    }

    // These counters belong to this DLL's embedded runtime. The probe also
    // measures its caller runtime independently; neither forces collection.
    [UnmanagedCallersOnly(EntryPoint = "aabb_kernel_allocated_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static long Allocated() => GC.GetTotalAllocatedBytes(true);

    [UnmanagedCallersOnly(EntryPoint = "aabb_kernel_gc_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static int Collections(int generation) => generation is >= 0 and <= 2 ? GC.CollectionCount(generation) : -1;
}
