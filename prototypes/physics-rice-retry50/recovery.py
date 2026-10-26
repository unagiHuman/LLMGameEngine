"""Private Refined-only bounded post-guard velocity recovery prototype."""
from pathlib import Path
import argparse,difflib,json
P='src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs'
A='src/Engine.Physics/Grains/RiceGrainSphereAdaptive.cs'
R='src/Engine.Physics/Grains/RiceGrainSphereRows.cs'
C='src/Engine.Physics/Grains/RiceGrainSphereCcd.cs'
NEW='src/Engine.Physics/Grains/RiceGrainRetryRecovery.cs'
HELPER=r'''using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Private candidate only. A numerical change requires a new public
    // profile/codec before adoption; published W12 is not silently replaced.
    private bool retryRecoveryEnabled = true;
    private ulong[] retryRecoveryCurrent = [], retryRecoveryNext = [], retryRecoveryBodies = [];
    private int retryWitnessSlot = -1, retryWitnessA, retryWitnessB, retryWitnessPairRevision, retryWitnessActiveCount;
    private long retryWitnessTick, retryWitnessClock, retryWitnessStart, retryWitnessStep;
    private int retryWitnessWidth;
    private long auditLoadRetryEpisodes, auditLoadRetryExtraChecks, auditLoadRetryExtraSolves;
    private long auditLoadRetryAffectedBodies, auditLoadRetryGraphBuildRows, auditLoadRetryGraphReuses;
    private long auditLoadRetryRevalidations, auditLoadRetryRescuedTrials, auditLoadRetryBudgetFailures;

    private void InitializeRetryRecovery()
    {
        if (AdaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined) return;
        retryRecoveryCurrent = new ulong[(PersistentContactCapacity + 63) / 64];
        retryRecoveryNext = new ulong[retryRecoveryCurrent.Length];
        retryRecoveryBodies = new ulong[(Count + 63) / 64];
    }

    private void ResetRetryRecoveryWork()
    {
        retryWitnessSlot = -1;
        auditLoadRetryEpisodes = auditLoadRetryExtraChecks = auditLoadRetryExtraSolves = 0;
        auditLoadRetryAffectedBodies = auditLoadRetryGraphBuildRows = auditLoadRetryGraphReuses = 0;
        auditLoadRetryRevalidations = auditLoadRetryRescuedTrials = auditLoadRetryBudgetFailures = 0;
    }

    private void RememberRetryRecoveryWitness(int slot, int a, int b, GrainScalar dt, long clock, long start, int width)
    {
        if (!retryRecoveryEnabled || AdaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined
            || !FixedTossActive(clock, start) || slot < 0 || !activePersistentFlags[slot]
            || !sphereNormalRows[slot].Prepared || sphereNormalRows[slot].A != a || sphereNormalRows[slot].B != b) return;
        retryWitnessSlot = slot; retryWitnessA = a; retryWitnessB = b;
        retryWitnessTick = Tick; retryWitnessClock = clock; retryWitnessStart = start;
        retryWitnessWidth = width; retryWitnessStep = dt.Raw;
        retryWitnessPairRevision = pairRevision; retryWitnessActiveCount = activePersistentCount;
    }

    private void PrepareRetryRecoveryGraph()
    {
        InvalidateAdaptiveSupportRosterReceipt();
        BeginAdaptiveSupportTopology();
        for (int rank = 0; rank < activePersistentCount; rank++)
        {
            int index = activePersistent[rank]; ref var row = ref sphereNormalRows[index];
            adaptiveSupportRanks[index] = rank;
            if (adaptiveSupportTopologyMembership[index] == adaptiveSupportTopologyGeneration)
            { auditLoadRetryGraphReuses++; continue; }
            adaptiveSupportNextA[index] = adaptiveSupportHeads[row.A]; adaptiveSupportHeads[row.A] = index;
            if (row.B >= 0) { adaptiveSupportNextB[index] = adaptiveSupportHeads[row.B]; adaptiveSupportHeads[row.B] = index; }
            adaptiveSupportTopologyMembership[index] = adaptiveSupportTopologyGeneration;
            auditLoadRetryGraphBuildRows++;
        }
    }

    private void QueueRetryRecoveryBody(int body, int currentRank)
    {
        retryRecoveryBodies[body >> 6] |= 1UL << (body & 63);
        adaptiveSupportBodyGeneration[body] = adaptiveSupportGeneration;
        for (int index = adaptiveSupportHeads[body]; index >= 0;)
        {
            ref var row = ref sphereNormalRows[index];
            int next = body == row.A ? adaptiveSupportNextA[index] : adaptiveSupportNextB[index];
            if (activePersistentFlags[index])
            {
                int rank = adaptiveSupportRanks[index];
                if (rank >= 0 && rank < activePersistentCount && activePersistent[rank] == index)
                {
                    var bits = rank > currentRank ? retryRecoveryCurrent : retryRecoveryNext;
                    bits[rank >> 6] |= 1UL << (rank & 63);
                }
            }
            index = next;
        }
    }

    private bool SolveRetryRecoveryRows(int slot, GrainScalar dt)
    {
        Array.Clear(retryRecoveryCurrent); Array.Clear(retryRecoveryNext); Array.Clear(retryRecoveryBodies);
        int seedRank = adaptiveSupportRanks[slot];
        if (seedRank < 0 || seedRank >= activePersistentCount || activePersistent[seedRank] != slot) return false;
        retryRecoveryCurrent[seedRank >> 6] |= 1UL << (seedRank & 63);
        int checks = 0, words = (activePersistentCount + 63) / 64;
        long divisor = SphereGapSpeedScale(dt); bool anyChanged = false;
        try
        {
            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                for (int word = 0; word < words; word++)
                    while (retryRecoveryCurrent[word] != 0)
                    {
                        if (checks >= 512 || auditLoadRetryExtraChecks >= 1024)
                        { auditLoadRetryBudgetFailures++; return false; }
                        ulong bits = retryRecoveryCurrent[word];
                        int bit = BitOperations.TrailingZeroCount(bits), rank = (word << 6) + bit;
                        retryRecoveryCurrent[word] &= ~(1UL << bit);
                        int index = activePersistent[rank]; ref var row = ref sphereNormalRows[index];
                        checks++; auditLoadRetryExtraChecks++; adaptiveSupportRowChecks++;
                        if (adaptiveSupportDirty[index]) PrepareAdaptiveSupportCutoffWithDivisor(index, divisor);
                        adaptiveSupportDirty[index] = false; adaptiveSupportGateGeneration[index] = adaptiveSupportGeneration;
                        long speed = GrainVector.Dot((row.B >= 0 ? candidateVelocity[row.B] : row.WallVelocity)
                            - candidateVelocity[row.A], row.Direction).Raw;
                        bool unsafeRow = AdaptiveSupportUnsafeAtSpeed(index, speed, dt);
                        adaptiveSupportUnsafe[index] = unsafeRow;
                        if (!unsafeRow) continue;
                        long before = row.ImpulseRaw;
                        SolveAdaptiveSupportNormal(index, speed); adaptiveSupportSolves++; auditLoadRetryExtraSolves++;
                        if (row.ImpulseRaw == before) continue;
                        anyChanged = changed = true;
                        adaptiveSupportGeneration = checked(adaptiveSupportGeneration + 1);
                        QueueRetryRecoveryBody(row.A, rank);
                        if (row.B >= 0) QueueRetryRecoveryBody(row.B, rank);
                    }
                if (!changed) break;
                (retryRecoveryCurrent, retryRecoveryNext) = (retryRecoveryNext, retryRecoveryCurrent);
                Array.Clear(retryRecoveryNext);
            }
            return anyChanged;
        }
        finally
        {
            for (int word = 0; word < retryRecoveryBodies.Length; word++)
                auditLoadRetryAffectedBodies += BitOperations.PopCount(retryRecoveryBodies[word]);
            // All actual writes were registered by ApplySphereNormal. Keep the
            // existing velocity snapshot; the next support call compares the
            // touched bodies and refreshes its full dependency generations.
            InvalidateAdaptiveSupportRosterReceipt();
        }
    }

    private bool TryRetryRecovery(GrainScalar dt, long clock, long start, int width, GrainBowlPose moving,
        ref int tests, ref int maximumPairs)
    {
        int slot = retryWitnessSlot; retryWitnessSlot = -1;
        if (!retryRecoveryEnabled || AdaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined
            || !FixedTossActive(clock, start) || slot < 0 || slot >= workingPersistentContactCount
            || auditLoadRetryEpisodes >= 2 || auditLoadRetryExtraChecks >= 1024
            || Tick != retryWitnessTick || clock != retryWitnessClock || start != retryWitnessStart
            || width != retryWitnessWidth || dt.Raw != retryWitnessStep || pairRevision != retryWitnessPairRevision
            || activePersistentCount != retryWitnessActiveCount || !activePersistentFlags[slot]
            || sphereNormalRows[slot].A != retryWitnessA || sphereNormalRows[slot].B != retryWitnessB
            || !sphereNormalRows[slot].Prepared) return false;
        auditLoadRetryEpisodes++;
        long stamp = ProfileStamp(); PrepareRetryRecoveryGraph();
        profilingPreparation += ProfileElapsed(stamp);
        stamp = ProfileStamp(); bool changed = SolveRetryRecoveryRows(slot, dt);
        profilingVelocity += ProfileElapsed(stamp);
        if (!changed) return false;

        // Full coverage and existing Future closure must follow ANY velocity
        // change, including contacts absent at the start of the recovery.
        stamp = ProfileStamp(); bool covered = CheckAdaptiveCoverage(dt, out bool added, out _, out bool predictionPrepared);
        if (covered && added) sphereCandidateExpansions++;
        maximumPairs = Math.Max(maximumPairs, pairCount);
        long elapsed = ProfileElapsed(stamp);
        profilingPreparation += elapsed; profilingCandidateCoverage += elapsed; profilingCoverageUpdate += elapsed;
        bool pendingPrepared = false, needsReplay = false;
        for (int updates = 0; covered; updates++)
        {
            if (!PrepareAdaptiveFutureRows(moving, dt, ref tests, predictionPrepared)) { pendingPrepared = true; break; }
            spherePredictionRestarts++;
            stamp = ProfileStamp(); covered = CheckAdaptiveCoverage(dt, out added, out _, out predictionPrepared);
            if (covered && added) sphereCandidateExpansions++;
            maximumPairs = Math.Max(maximumPairs, pairCount);
            elapsed = ProfileElapsed(stamp);
            profilingPreparation += elapsed; profilingCandidateCoverage += elapsed; profilingCoverageUpdate += elapsed;
            if (updates == 7) { needsReplay = true; break; }
        }
        // Exactly one revalidation, no recursive recovery at this width.
        stamp = ProfileStamp(); auditLoadRetryRevalidations++;
        if (!covered)
        {
            if (width == S / 32) throw new RigidBodyException("RICE_PAIR_COUNT");
            BeginAdaptiveCoverage(resetWork: false);
            return false;
        }
        bool fits = covered && !needsReplay && FixedSphereCcdMotionFits(dt, clock, start, width,
            RiceCcdSubdivisionContext.PostImpulse, pendingPrepared);
        retryWitnessSlot = -1;
        elapsed = ProfileElapsed(stamp);
        profilingPreparation += elapsed; profilingCandidateCoverage += elapsed; profilingMotionGuard += elapsed;
        if (fits) auditLoadRetryRescuedTrials++;
        return fits;
    }
}
'''

def changes(root):
    old={f:(root/f).read_text() for f in [P,A,R,C]};new=dict(old)
    anchor='''    private void StepSphereCcd(bool toss)
    {'''
    assert new[C].count(anchor)==1
    new[C]=new[C].replace(anchor,anchor+'''\n        if (AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined) ResetRetryRecoveryWork();''')
    anchor='''                        if (!covered && SolverMode == RiceSolverMode.SphereAdaptive)'''
    assert new[P].count(anchor)==1
    new[P]=new[P].replace(anchor,'''                        if (!fits && covered && !needsReplay && SolverMode == RiceSolverMode.SphereAdaptive
                            && AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined)
                        {
                            long beforeRecovery = ProfileElapsed(profile);
                            profilingPreparation += beforeRecovery; profilingCandidateCoverage += beforeRecovery;
                            profilingMotionGuard += beforeRecovery;
                            fits = TryRetryRecovery(dt, Tick * S + clock, proposedToss, width, moving, ref tests, ref maximumPairs);
                            profile = ProfileStamp();
                        }
'''+anchor)
    anchor='''        long budget = Radius / 2 - 4;'''
    assert new[A].count(anchor)==1
    new[A]=new[A].replace(anchor,'''        retryWitnessSlot = -1;
'''+anchor)
    anchor='''                && lower >= 2 * Radius - InternalDepth) continue;
            return false;'''
    assert new[A].count(anchor)==1
    new[A]=new[A].replace(anchor,'''                && lower >= 2 * Radius - InternalDepth) continue;
            RememberRetryRecoveryWitness(slot, a, b, dt, clock, start, clockWidth);
            return false;''')
    anchor='''        InitializeAdaptiveGeometry();'''
    assert new[R].count(anchor)==1
    new[R]=new[R].replace(anchor,anchor+'''\n        InitializeRetryRecovery();''')
    helper=HELPER
    if (root/'src/Engine.Physics/Grains/RiceGrainRetainedTopology.cs').exists():
        marker='''            adaptiveSupportTopologyMembership[index] = adaptiveSupportTopologyGeneration;
            auditLoadRetryGraphBuildRows++;'''
        assert helper.count(marker)==1
        helper=helper.replace(marker,'''            adaptiveSupportTopologyMembership[index] = adaptiveSupportTopologyGeneration;
            RecordRefinedSupportTopologyEdge(index, row.A, row.B);
            auditLoadRetryGraphBuildRows++;''')
    out={f:(old[f],t) for f,t in new.items() if t!=old[f]};out[NEW]=('',helper)
    return out

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('--patch',required=True,type=Path);ap.add_argument('--manifest',required=True,type=Path);ap.add_argument('--fixtures',action='store_true');args=ap.parse_args()
    assert not (args.root/'.git').exists() and args.root.resolve()!=Path(__file__).resolve().parents[2]
    cc=changes(args.root)
    if args.fixtures:
        from recovery_fixtures import changes as fixture_changes
        cc.update(fixture_changes(args.root))
    for f,(_,t) in cc.items():(args.root/f).write_text(t)
    args.patch.write_text(''.join(''.join(difflib.unified_diff(a.splitlines(True),b.splitlines(True),fromfile='a/'+f if a else '/dev/null',tofile='b/'+f)) for f,(a,b) in cc.items()))
    args.manifest.write_text(json.dumps(dict(mode='private-recovery',changed=list(cc),maximumAdditionalPasses=2,maximumEpisodeRowChecks=512,maximumStepRowChecks=1024,maximumStepEpisodes=2,extraHeapPayloadBytes='8192 + 8*ceil(Count/64), Refined only',scope='Existing targets and hard supports; full coverage/Future/guard revalidation. New numerical profile required before public adoption.'),indent=2)+'\n')
