using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Receipt for the interval after a successful production support call.
    // Bulk integration/restore writes happen before full row preparation,
    // which invalidates it. Only sphere impulse writes occur between local
    // support calls; direct fixture callers retain the full comparison path.
    private ulong[] adaptiveSupportVelocityTouched = [];
    private bool adaptiveSupportVelocityTrackingValid;
    private long adaptiveSupportVelocityBodyChecks, adaptiveSupportVelocityCopyBodies;
    private long adaptiveSupportVelocityTrackedCalls;

    private void ResetAdaptiveSupportVelocityTracking(bool valid)
    {
        InvalidateAdaptiveSupportRosterReceipt();
        if (!valid) adaptiveSupportRosterRankedCount = 0;
        if (adaptiveSupportVelocityTouched.Length == 0)
            adaptiveSupportVelocityTouched = new ulong[(Count + 63) / 64];
        else Array.Clear(adaptiveSupportVelocityTouched);
        adaptiveSupportVelocityTrackingValid = valid;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TrackAdaptiveSupportVelocityWrite(int body)
    {
        if (adaptiveSupportVelocityTrackingValid)
            adaptiveSupportVelocityTouched[body >> 6] |= 1UL << (body & 63);
    }

    private void CompareAdaptiveSupportTouchedVelocities()
    {
        adaptiveSupportVelocityTrackedCalls++;
        // Match the old ascending Body scan, including checked generation
        // increments. Repeated writes and changes that cancel are not new
        // dependency changes until this exact snapshot comparison succeeds.
        for (int word = 0; word < adaptiveSupportVelocityTouched.Length; word++)
        {
            ulong bits = adaptiveSupportVelocityTouched[word];
            while (bits != 0)
            {
                int body = (word << 6) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                adaptiveSupportVelocityBodyChecks++;
                if (candidateVelocity[body] != adaptiveSupportLastVelocity[body])
                    InvalidateAdaptiveSupportBody(body, -1);
            }
        }
    }

    private void CopyAdaptiveSupportTouchedVelocities()
    {
        // Support impulses add their endpoints to the same set. Copy its
        // complete union only after every pass succeeds, then start the next
        // local interval with an empty set and this exact velocity snapshot.
        for (int word = 0; word < adaptiveSupportVelocityTouched.Length; word++)
        {
            ulong bits = adaptiveSupportVelocityTouched[word];
            while (bits != 0)
            {
                int body = (word << 6) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                adaptiveSupportLastVelocity[body] = candidateVelocity[body];
                adaptiveSupportVelocityCopyBodies++;
            }
            adaptiveSupportVelocityTouched[word] = 0;
        }
    }
}
