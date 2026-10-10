using Engine.Core.Jobs;
using System.Numerics;
using System.Runtime.ExceptionServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private struct GrainContactJobBlock
    {
        internal int First, Second, Phase;
        internal int MatrixEpoch;
        internal long MatrixDtRaw;
        internal bool MatrixSoft;
        internal GrainPairVelocityBlock Matrix;
        internal bool MatrixUsable;
    }

    private sealed class GrainContactJobRange(RiceGrainWorld owner, int slot)
    {
        internal void Execute() => owner.ExecuteContactJobRange(owner.contactJobRangeStarts[slot], owner.contactJobRangeLengths[slot]);
    }

    private const int ContactJobBatchSize = 128;
    private GrainContactJobBlock[] contactJobBlocks = [];
    private int[] contactJobPacked = [], contactJobPhaseStarts = [], contactJobPhaseLengths = [], contactJobPhaseCursors = [];
    private ulong[] contactJobBodyPhases = [];
    private int contactJobPhaseWords, contactJobBlockCount, contactJobPhaseCount, contactJobBatchCount;
    private int[] contactJobRangeStarts = [], contactJobRangeLengths = [], contactJobGraphPhaseRanges = [];
    private Action?[] contactJobRangeActions = [];
    private List<JobGraph>? contactJobGraphs;
    private List<int>? contactJobGraphRanges;
    private int contactJobGraphPhaseCount = -1, contactJobMatrixEpoch = 1;
    private GrainScalar contactJobDt, contactJobMass;
    private bool contactJobSoft, contactJobFriction;

    private void InitializeContactJobStorage()
    {
        if (contactJobBlocks.Length != 0) return;
        // Each grain has at most Count-1 pair blocks and two wall blocks.
        // First-fit edge coloring uses fewer than twice that degree.
        int phases = 2 * Count + 8;
        contactJobPhaseWords = (phases + 63) / 64;
        contactJobBlocks = new GrainContactJobBlock[PersistentContactCapacity];
        contactJobPacked = new int[PersistentContactCapacity];
        contactJobPhaseStarts = new int[phases]; contactJobPhaseLengths = new int[phases]; contactJobPhaseCursors = new int[phases];
        contactJobBodyPhases = new ulong[Count * contactJobPhaseWords];
        contactJobRangeStarts = new int[PersistentContactCapacity]; contactJobRangeLengths = new int[PersistentContactCapacity];
        contactJobRangeActions = new Action?[PersistentContactCapacity];
        contactJobGraphPhaseRanges = new int[phases];
        contactJobGraphs = []; contactJobGraphRanges = [];
    }

    private void InvalidateContactJobMatrices()
    {
        if (contactJobMatrixEpoch == int.MaxValue)
        {
            for (int i = 0; i < contactJobBlockCount; i++) contactJobBlocks[i].MatrixEpoch = 0;
            contactJobMatrixEpoch = 1;
        }
        else contactJobMatrixEpoch++;
    }

    private void PrepareContactJobPhases()
    {
        InitializeContactJobStorage();
        InvalidateContactJobMatrices();
        Array.Clear(contactJobBodyPhases); Array.Clear(contactJobPhaseLengths);
        contactJobBlockCount = contactJobPhaseCount = 0;
        for (int at = 0; at < activePersistentCount;)
        {
            int first = activePersistent[at++], second = -1;
            var row = workingPersistentContacts[first];
            if (at < activePersistentCount)
            {
                int next = activePersistent[at]; var other = workingPersistentContacts[next];
                if (row.A == other.A && row.B == other.B && (row.Feature & 1) == 0 && other.Feature == row.Feature + 1)
                { second = next; at++; }
            }
            int phase = FirstContactJobPhase(row.A, row.B);
            int block = contactJobBlockCount++;
            contactJobBlocks[block] = new() { First = first, Second = second, Phase = phase };
            contactJobPhaseLengths[phase]++;
            contactJobPhaseCount = Math.Max(contactJobPhaseCount, phase + 1);
        }
        int start = 0;
        for (int phase = 0; phase < contactJobPhaseCount; phase++)
        {
            contactJobPhaseStarts[phase] = contactJobPhaseCursors[phase] = start;
            start += contactJobPhaseLengths[phase];
        }
        // Canonical input order within each color, independent of worker count.
        for (int block = 0; block < contactJobBlockCount; block++)
            contactJobPacked[contactJobPhaseCursors[contactJobBlocks[block].Phase]++] = block;
    }

    private int FirstContactJobPhase(int a, int b)
    {
        int ai = a * contactJobPhaseWords, bi = b >= 0 ? b * contactJobPhaseWords : -1;
        for (int word = 0; word < contactJobPhaseWords; word++)
        {
            ulong used = contactJobBodyPhases[ai + word] | (bi >= 0 ? contactJobBodyPhases[bi + word] : 0);
            if (used == ulong.MaxValue) continue;
            int bit = BitOperations.TrailingZeroCount(~used), phase = word * 64 + bit;
            if (phase >= contactJobPhaseLengths.Length) break;
            ulong mask = 1UL << bit;
            contactJobBodyPhases[ai + word] |= mask;
            if (bi >= 0) contactJobBodyPhases[bi + word] |= mask;
            return phase;
        }
        throw new RigidBodyException("RICE_CONTACT_PHASE_COUNT");
    }

    private int SolveContactJobNormals(GrainScalar dt, bool soft, JobScheduler? scheduler)
    {
        contactJobDt = dt; contactJobSoft = soft; contactJobFriction = false;
        var a = dt * F(2048 * S); var mass = a * (F(2 * S) + a);
        contactJobMass = mass / (GrainScalar.One + mass);
        ExecuteContactJobPhases(scheduler);
        // All normal rows were visited once; publication stays on the owner.
        return activePersistentCount;
    }

    private void SolveContactJobFriction(JobScheduler? scheduler)
    {
        contactJobFriction = true;
        ExecuteContactJobPhases(scheduler);
    }

    private void ExecuteContactJobPhases(JobScheduler? scheduler)
    {
        if (contactJobBlockCount == 0) return;
        bool wide = false;
        for (int phase = 0; phase < contactJobPhaseCount; phase++) wide |= contactJobPhaseLengths[phase] > ContactJobBatchSize;
        if (scheduler is null || scheduler.WorkerCount == 1 || !wide)
        {
            for (int phase = 0; phase < contactJobPhaseCount; phase++)
                ExecuteContactJobRange(contactJobPhaseStarts[phase], contactJobPhaseLengths[phase]);
            return;
        }
        PrepareContactJobGraphs();
        for (int i = 0; i < contactJobGraphs!.Count; i++)
        {
            try { scheduler.Schedule(contactJobGraphs[i]).Complete(); }
            catch (JobExecutionException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            contactJobBatchCount += contactJobGraphRanges![i];
        }
    }

    private void PrepareContactJobGraphs()
    {
        bool same = contactJobGraphPhaseCount == contactJobPhaseCount;
        int slot = 0;
        for (int phase = 0; phase < contactJobPhaseCount; phase++)
        {
            int count = contactJobPhaseLengths[phase], ranges = (count + ContactJobBatchSize - 1) / ContactJobBatchSize;
            same &= contactJobGraphPhaseRanges[phase] == ranges;
            contactJobGraphPhaseRanges[phase] = ranges;
            for (int offset = 0; offset < count; offset += ContactJobBatchSize)
            {
                contactJobRangeStarts[slot] = contactJobPhaseStarts[phase] + offset;
                contactJobRangeLengths[slot] = Math.Min(ContactJobBatchSize, count - offset);
                if (contactJobRangeActions[slot] is null) contactJobRangeActions[slot] = new GrainContactJobRange(this, slot).Execute;
                slot++;
            }
        }
        if (same) return;
        contactJobGraphs!.Clear(); contactJobGraphRanges!.Clear();
        var graph = new JobGraph(); int graphRanges = 0;
        JobHandle[] dependency = []; slot = 0;
        for (int phase = 0; phase < contactJobPhaseCount; phase++)
        {
            int ranges = contactJobGraphPhaseRanges[phase];
            if (ranges == 0) continue;
            if (graph.Count + ranges + 1 > JobGraph.MaximumJobs)
            {
                contactJobGraphs.Add(graph); contactJobGraphRanges.Add(graphRanges);
                graph = new JobGraph(); graphRanges = 0; dependency = [];
            }
            var jobs = new JobHandle[ranges];
            for (int i = 0; i < ranges; i++) jobs[i] = graph.Add(contactJobRangeActions[slot++]!, dependency);
            dependency = [graph.Add(static () => { }, jobs)]; graphRanges += ranges;
        }
        if (graph.Count != 0) { contactJobGraphs.Add(graph); contactJobGraphRanges.Add(graphRanges); }
        contactJobGraphPhaseCount = contactJobPhaseCount;
    }

    private void ExecuteContactJobRange(int first, int count)
    {
        for (int at = first; at < first + count; at++)
        {
            ref var block = ref contactJobBlocks[contactJobPacked[at]];
            if (contactJobFriction)
            {
                SolveContactJobFrictionRow(block.First);
                if (block.Second >= 0) SolveContactJobFrictionRow(block.Second);
            }
            else if (block.Second < 0 || !SolveContactJobBlock(ref block))
            {
                SolveContactJobNormalRow(block.First);
                if (block.Second >= 0) SolveContactJobNormalRow(block.Second);
            }
        }
    }

    private void SolveContactJobNormalRow(int index)
    {
        ref var row = ref normalVelocity[index]; var old = row.Axis.Impulse;
        var correction = PersistentTarget(index, contactJobDt, contactJobSoft) - RelativeSpeed(row.A, row.B, row.WallVelocity, ref row.Axis);
        if (old.Raw == 0 && correction.Raw <= 0) return;
        EnsureNormalPrepared(index);
        var m = contactJobSoft && persistentGaps[index] <= 0 ? contactJobMass : GrainScalar.One;
        var value = old + m * row.Axis.InverseMass * correction - (GrainScalar.One - m) * old;
        row.Axis.Impulse = F(Math.Clamp(value.Raw, 0, 512 * S));
        var change = row.Axis.Impulse - old;
        if (change.Raw != 0) ApplyPrepared(row.A, row.B, ref row.Axis, change);
    }

    private bool SolveContactJobBlock(ref GrainContactJobBlock block)
    {
        ref var first = ref normalVelocity[block.First]; ref var second = ref normalVelocity[block.Second];
        var correction0 = PersistentTarget(block.First, contactJobDt, contactJobSoft) - RelativeSpeed(first.A, first.B, first.WallVelocity, ref first.Axis);
        var correction1 = PersistentTarget(block.Second, contactJobDt, contactJobSoft) - RelativeSpeed(second.A, second.B, second.WallVelocity, ref second.Axis);
        if (first.Axis.Impulse.Raw == 0 && second.Axis.Impulse.Raw == 0 && correction0.Raw <= 0 && correction1.Raw <= 0) return true;
        if (block.MatrixEpoch != contactJobMatrixEpoch || block.MatrixDtRaw != contactJobDt.Raw || block.MatrixSoft != contactJobSoft)
        {
            EnsureNormalPrepared(block.First); EnsureNormalPrepared(block.Second);
            var cross01 = F(first.B >= 0 ? 2 * S : S) * GrainVector.Dot(first.Axis.Direction, second.Axis.Direction)
                + GrainVector.Dot(first.Axis.JacobianA, second.Axis.ResponseA) + GrainVector.Dot(first.Axis.JacobianB, second.Axis.ResponseB);
            var cross10 = F(first.B >= 0 ? 2 * S : S) * GrainVector.Dot(second.Axis.Direction, first.Axis.Direction)
                + GrainVector.Dot(second.Axis.JacobianA, first.Axis.ResponseA) + GrainVector.Dot(second.Axis.JacobianB, first.Axis.ResponseB);
            var cross = (cross01 + cross10) * F(S / 2);
            var m0 = contactJobSoft && persistentGaps[block.First] <= 0 ? contactJobMass : GrainScalar.One;
            var m1 = contactJobSoft && persistentGaps[block.Second] <= 0 ? contactJobMass : GrainScalar.One;
            block.Matrix = new() { K00 = first.Axis.Denominator / m0, K01 = cross, K11 = second.Axis.Denominator / m1 };
            var diagonal = block.Matrix.K00 * block.Matrix.K11;
            block.Matrix.Determinant = diagonal - cross * cross;
            block.MatrixUsable = block.Matrix.Determinant.Raw > Math.Max(8, diagonal.Raw / 1024);
            block.MatrixEpoch = contactJobMatrixEpoch;
            block.MatrixDtRaw = contactJobDt.Raw; block.MatrixSoft = contactJobSoft;
        }
        if (!block.MatrixUsable) return false;
        var rhs0 = correction0 + first.Axis.Denominator * first.Axis.Impulse + block.Matrix.K01 * second.Axis.Impulse;
        var rhs1 = correction1 + second.Axis.Denominator * second.Axis.Impulse + block.Matrix.K01 * first.Axis.Impulse;
        if (!PairLcp(ref block.Matrix, rhs0, rhs1, out var p, out var q)) return false;
        p = F(Math.Min(512 * S, p.Raw)); q = F(Math.Min(512 * S, q.Raw));
        var dp = p - first.Axis.Impulse; var dq = q - second.Axis.Impulse;
        first.Axis.Impulse = p; second.Axis.Impulse = q;
        if (dp.Raw != 0) ApplyPrepared(first.A, first.B, ref first.Axis, dp);
        if (dq.Raw != 0) ApplyPrepared(second.A, second.B, ref second.Axis, dq);
        return true;
    }

    private void SolveContactJobFrictionRow(int index)
    {
        ref var contact = ref workingPersistentContacts[index];
        ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
        var old0 = t0.Impulse; var old1 = t1.Impulse;
        if (normalVelocity[index].Axis.Impulse.Raw == 0 && old0.Raw == 0 && old1.Raw == 0) return;
        EnsurePersistentFriction(index);
        if (persistentGaps[index] <= PositionSlop)
        {
            var wall = normalVelocity[index].WallVelocity;
            t0.Impulse -= RelativeSpeed(contact.A, contact.B, wall, ref t0) * t0.InverseMass;
            t1.Impulse -= RelativeSpeed(contact.A, contact.B, wall, ref t1) * t1.InverseMass;
            ClampPersistentFriction(index);
        }
        else t0.Impulse = t1.Impulse = GrainScalar.Zero;
        var change = t0.Impulse - old0;
        if (change.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t0, change);
        change = t1.Impulse - old1;
        if (change.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t1, change);
    }
}
