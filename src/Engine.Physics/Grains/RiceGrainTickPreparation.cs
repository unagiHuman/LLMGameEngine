namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private struct GrainSpherePairPreparation
    {
        internal long Margin;
        internal GrainVector RelativePosition;
        internal int ContactSlot;
    }

    private GrainSpherePairPreparation[] sphereTickPreparations = [];
    private int[] sphereTickKeys = [], sphereTickSlots = [], spherePairWorkSlots = [];
    private int sphereTickPreparationCount, sphereTickMappingRevision, sphereTickHashShift;
    private bool sphereTickMappingValid;
    private int spherePreparationEntries, sphereSeparationProofReuses, spherePreparationCacheResets, sphereBowlGeometryReuses;
    private GrainVector[] sphereBowlSamplePositions = [];
    private long[] sphereBowlSampleY = [], sphereBowlSampleLength = [];
    private GrainBowlPose sphereBowlSamplePose;
    private bool sphereBowlSamplesValid;
    private int[] sphereWallContactSlots = [];
    private long profilingCandidateCoverage, profilingContactDiscovery, profilingContactRows;

    private void BeginSphereTickPreparation()
    {
        if (sphereTickPreparations.Length == 0)
        {
            int capacity = Math.Max(1, Math.Min(pairs.Length, Count * (Count - 1) / 2));
            int hashBits = System.Numerics.BitOperations.Log2((uint)(capacity * 2 - 1)) + 1;
            int hashCapacity = 1 << hashBits; sphereTickHashShift = 32 - hashBits;
            sphereTickPreparations = new GrainSpherePairPreparation[capacity];
            sphereTickKeys = new int[hashCapacity]; sphereTickSlots = new int[hashCapacity];
            spherePairWorkSlots = new int[capacity];
            sphereBowlSamplePositions = new GrainVector[Count];
            sphereBowlSampleY = new long[Count]; sphereBowlSampleLength = new long[Count];
            sphereGridHeads = new int[Count * 27];
            sphereWallContactSlots = new int[Count * 2];
        }
        Array.Clear(sphereTickKeys); sphereTickPreparationCount = 0; sphereTickMappingValid = false;
        spherePreparationEntries = sphereSeparationProofReuses = spherePreparationCacheResets = sphereBowlGeometryReuses = 0;
        sphereBowlSamplesValid = false;
    }

    private int SphereTickPreparationSlot(int a, int b)
    {
        int key = a * 1024 + b + 1, mask = sphereTickKeys.Length - 1;
        int hash = (int)(unchecked((uint)key * 2654435761U) >> sphereTickHashShift);
        while (sphereTickKeys[hash] != 0 && sphereTickKeys[hash] != key) hash = (hash + 1) & mask;
        if (sphereTickKeys[hash] == key) return sphereTickSlots[hash];
        if (sphereTickPreparationCount == sphereTickPreparations.Length) return -1;
        int slot = sphereTickPreparationCount++;
        sphereTickPreparations[slot] = new() { ContactSlot = -2 };
        sphereTickKeys[hash] = key; sphereTickSlots[hash] = slot; spherePreparationEntries++;
        return slot;
    }

    private void PrepareSphereTickPairMapping()
    {
        if (sphereTickMappingValid && sphereTickMappingRevision == pairRevision) return;
        while (true)
        {
            int p = 0;
            for (; p < pairCount; p++)
            {
                var (a, b) = pairs[p]; int slot = SphereTickPreparationSlot(a, b);
                if (slot < 0) break;
                spherePairWorkSlots[p] = slot;
            }
            if (p == pairCount) break;
            // History may exceed the cache capacity while the current candidate
            // set fits. Forget preparation only, then map that entire current set.
            // Warm contacts, candidates, their order and motion guards are unchanged.
            Array.Clear(sphereTickKeys); sphereTickPreparationCount = 0; spherePreparationCacheResets++;
        }
        sphereTickMappingRevision = pairRevision; sphereTickMappingValid = true;
    }

    private ref GrainSpherePairPreparation SphereTickPair(int pair)
        => ref sphereTickPreparations[spherePairWorkSlots[pair]];

    private void CacheSphereBowlSample(int body, GrainVector point, long localY, long length)
    {
        sphereBowlSamplePositions[body] = point;
        sphereBowlSampleY[body] = localY; sphereBowlSampleLength[body] = length;
    }

    private int StoreSphereWall(GrainPersistentContact value)
    {
        // Sphere walls have feature 0 (bowl) or 2 (floor). Working row slots
        // stay stable until this trial ends; BeginPersistentContacts reseeds.
        int key = value.A * 2 + value.Feature / 2, slot = sphereWallContactSlots[key];
        if (slot >= 0) return UpdatePersistent(slot, value);
        int index = StorePersistent(value);
        sphereWallContactSlots[key] = index;
        return index;
    }
}
