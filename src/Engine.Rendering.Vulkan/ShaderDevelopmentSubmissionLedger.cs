using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Same last-512 receipt as the ordinary ledger. The spare slot permits the
// existing Add / Count / RemoveAt(0) sequence without per-submission retention.
internal sealed class ShaderDevelopmentSubmissionLedger
{
    private readonly record struct Entry(long Serial, ulong Fence, int Result, bool Completed);
    private readonly Entry[] entries = new Entry[513];
    private int head;
    internal int Count { get; private set; }
    internal void Add(ForwardSubmission value)
        => Add(value.Serial, value.FenceHandle, value.WaitResult, value.Completed);

    internal void Add(long serial, ulong fence, int result, bool completed)
    {
        if (Count == entries.Length) throw new InvalidOperationException("SHADER_DEV_SUBMISSION_LEDGER_CAPACITY");
        entries[(head + Count) % entries.Length] = new(serial, fence, result, completed);
        Count++;
    }
    internal void RemoveAt(int index)
    {
        if (index != 0 || Count == 0) throw new ArgumentOutOfRangeException(nameof(index));
        entries[head] = default; head = (head + 1) % entries.Length; Count--;
    }
    internal ForwardSubmission[] ToArray()
    {
        var result = new ForwardSubmission[Count];
        for (int i = 0; i < result.Length; i++)
        {
            var entry = entries[(head + i) % entries.Length];
            result[i] = new(entry.Serial, entry.Fence, entry.Result, entry.Completed);
        }
        return result;
    }

#if SHADER_DEVELOPMENT_WORKER
    internal static int VerifyParity()
    {
        var actual = new ShaderDevelopmentSubmissionLedger();
        var expected = new List<ForwardSubmission>();
        ForwardSubmission[]? saved = null;
        for (int i = 0; i < 1040; i++)
        {
            var value = new ForwardSubmission(i, (ulong)(i * 3), i % 7, i % 2 == 0);
            actual.Add(value); expected.Add(value);
            if (expected.Count > 512) { expected.RemoveAt(0); actual.RemoveAt(0); }
            if (actual.Count != expected.Count || !actual.ToArray().SequenceEqual(expected))
                throw new InvalidOperationException("SHADER_DEV_SUBMISSION_LEDGER_MISMATCH: " + i);
            if (i == 511) saved = actual.ToArray();
        }
        if (saved is null || saved.Length != 512 || saved[0].Serial != 0 || saved[511].Serial != 511)
            throw new InvalidOperationException("SHADER_DEV_SUBMISSION_SNAPSHOT_CHANGED");
        return 1040;
    }
#endif
}
