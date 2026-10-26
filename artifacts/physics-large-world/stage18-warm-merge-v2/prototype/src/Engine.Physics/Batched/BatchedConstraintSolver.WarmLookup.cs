namespace Engine.Physics.Batched;

// Probe counters describe the last accepted Prepare phase, never Snapshot authority.
internal readonly record struct BatchedWarmLookupDiagnostics(int ContactLegacyEntries, int ContactLookups,
    int ContactHits, int ContactMergeComparisons, int SurfaceLegacyEntries, int SurfaceLookups,
    int SurfaceHits, int SurfaceMergeComparisons);

internal sealed partial class BatchedConstraintSolver
{
    internal bool LegacyContactWarmLookup { get; set; }
    internal bool LegacySurfaceWarmLookup { get; set; }
    private int _contactLegacyEntries, _contactLookups, _contactHits, _contactComparisons;
    private int _surfaceLegacyEntries, _surfaceLookups, _surfaceHits, _surfaceComparisons;
    internal BatchedWarmLookupDiagnostics WarmLookupDiagnosticsForProbe => new(
        _contactLegacyEntries, _contactLookups, _contactHits, _contactComparisons,
        _surfaceLegacyEntries, _surfaceLookups, _surfaceHits, _surfaceComparisons);

    private void BeginContactWarmLookup()
    {
        _contactLegacyEntries = _contactLookups = _contactHits = _contactComparisons = 0;
        if (!LegacyContactWarmLookup) return;
        _warmIndex ??= new(); _warmIndex.Clear();
        for (int i = 0; i < _warmCount; i++) _warmIndex.Add(_warm[i].Key, i);
        _contactLegacyEntries = _warmCount;
    }

    private bool TryGetWarmContactIndex(ContactKey key, ref int cursor, out int index)
    {
        _contactLookups++;
        if (LegacyContactWarmLookup)
        {
            bool found = _warmIndex!.TryGetValue(key, out index);
            if (found) _contactHits++;
            return found;
        }
        // Both streams are strictly canonical. A skipped separated contact needs
        // no lookup: the next searched key advances past any omitted old keys.
        while (cursor < _warmCount)
        {
            int comparison = Compare(_warm[cursor].Key, key); _contactComparisons++;
            if (comparison < 0) { cursor++; continue; }
            if (comparison == 0) { index = cursor++; _contactHits++; return true; }
            break;
        }
        index = -1; return false;
    }

    private void ResetSurfaceWarmLookupDiagnostics() =>
        _surfaceLegacyEntries = _surfaceLookups = _surfaceHits = _surfaceComparisons = 0;

    private void BeginSurfaceWarmLookup()
    {
        if (!LegacySurfaceWarmLookup) return;
        _surfaceWarmIndex ??= new(); _surfaceWarmIndex.Clear();
        for (int i = 0; i < _surfaceWarmCount; i++) _surfaceWarmIndex.Add(_surfaceWarm[i].Key, i);
        _surfaceLegacyEntries = _surfaceWarmCount;
    }

    private bool TryGetWarmSurfaceIndex(ContactKey key, ref int cursor, out int index)
    {
        _surfaceLookups++;
        if (LegacySurfaceWarmLookup)
        {
            bool found = _surfaceWarmIndex!.TryGetValue(key, out index);
            if (found) _surfaceHits++;
            return found;
        }
        // Group-first keys are a strictly increasing subsequence of contact keys.
        // Groups with no eligible friction points may be skipped independently.
        while (cursor < _surfaceWarmCount)
        {
            int comparison = Compare(_surfaceWarm[cursor].Key, key); _surfaceComparisons++;
            if (comparison < 0) { cursor++; continue; }
            if (comparison == 0) { index = cursor++; _surfaceHits++; return true; }
            break;
        }
        index = -1; return false;
    }
}
