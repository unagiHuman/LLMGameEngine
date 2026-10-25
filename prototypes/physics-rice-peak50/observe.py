"""Pure-read pass residuals and coarse failed-trial clocks, disposable copies only."""
from pathlib import Path
import argparse,difflib

PREFIX='auditLoadPeak'
PATH='src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs'

def transform(root):
    p=root/PATH;old=p.read_text();t=old
    names=['PassCount','TrialAccepted','TrialFailed','FailedCoverage','FailedMotion','FailedReplay','AcceptedTicks','FailedTicks','AcceptedPreparationTicks','FailedPreparationTicks','AcceptedVelocityTicks','FailedVelocityTicks']
    names += ['Width'+str(w) for w in [65536,32768,16384,8192,4096,2048]]+['WidthOther']
    names += [f'{k}Pass{i:02}' for i in range(33) for k in ['Pair','Bowl','Moved']]
    fields='\n'.join('    private long '+PREFIX+n+';' for n in names)
    reset='\n'.join('        '+PREFIX+n+' = 0;' for n in names)
    anchor='        stepping = true;';assert t.count(anchor)==1;t=t.replace(anchor,anchor+'\n'+reset)
    anchor='''                while (true)
                {
                    profile = ProfileStamp(); dt = FixedSegmentStep''';assert t.count(anchor)==1
    t=t.replace(anchor,'''                while (true)
                {
                    long peakTrialStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    long peakTrialPrep = profilingPreparation, peakTrialVelocity = profilingVelocity;
                    profile = ProfileStamp(); dt = FixedSegmentStep''')
    anchor='''                        if (width == S / 32) throw new RigidBodyException("RICE_PAIR_COUNT");
                        segmentVelocity.CopyTo(candidateVelocity, 0);''';assert t.count(anchor)==1
    t=t.replace(anchor,'''                        AuditPeakTrial(width, false, 1, peakTrialStart, peakTrialPrep, peakTrialVelocity);
'''+anchor)
    anchor='''                        if (fits && !needsReplay) break;''';assert t.count(anchor)==1
    t=t.replace(anchor,'''                        AuditPeakTrial(width, fits && !needsReplay,
                            (!covered ? 1 : !fits ? 2 : 0) | (needsReplay ? 4 : 0),
                            peakTrialStart, peakTrialPrep, peakTrialVelocity);
'''+anchor)
    anchor='''            long repairProfile = ProfileStamp();''';assert t.count(anchor)==1
    t=t.replace(anchor,anchor+'\n            AuditPeakResidual(0, pose);')
    anchor='''                projectionPasses++; profilingPosition += ProfileElapsed(profile);''';assert t.count(anchor)==1
    t=t.replace(anchor,anchor+'\n                AuditPeakResidual(projectionPasses, pose);')
    cases='\n'.join(f'''            case {i}: {PREFIX}PairPass{i:02} = pair; {PREFIX}BowlPass{i:02} = bowl; {PREFIX}MovedPass{i:02} = moved; break;''' for i in range(33))
    widthcases='\n'.join(f'            case {w}: {PREFIX}Width{w}++; break;' for w in [65536,32768,16384,8192,4096,2048])
    helper='''namespace Engine.Physics.Grains;
public sealed partial class RiceGrainWorld
{
FIELDS
    private void AuditPeakTrial(int width, bool accepted, int reason, long started, long prep, long velocity)
    {
        long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        if (accepted)
        {
            auditLoadPeakTrialAccepted++; auditLoadPeakAcceptedTicks += elapsed;
            auditLoadPeakAcceptedPreparationTicks += profilingPreparation - prep;
            auditLoadPeakAcceptedVelocityTicks += profilingVelocity - velocity;
        }
        else
        {
            auditLoadPeakTrialFailed++; auditLoadPeakFailedTicks += elapsed;
            auditLoadPeakFailedPreparationTicks += profilingPreparation - prep;
            auditLoadPeakFailedVelocityTicks += profilingVelocity - velocity;
            if ((reason & 1) != 0) auditLoadPeakFailedCoverage++;
            if ((reason & 2) != 0) auditLoadPeakFailedMotion++;
            if ((reason & 4) != 0) auditLoadPeakFailedReplay++;
        }
        switch (width)
        {
WIDTHCASES
            default: auditLoadPeakWidthOther++; break;
        }
    }
    // Read all body pairs; never call EnsurePairs/BuildPairs or alter caches/counters.
    // This observer's time is deliberately excluded from speedup evidence.
    private void AuditPeakResidual(int pass, GrainBowlPose pose)
    {
        if (SolverMode != RiceSolverMode.SphereAdaptive || CollisionShape != RiceCollisionShape.Sphere) return;
        ulong minimum = (ulong)(4 * Radius * Radius), maximumWall = 0;
        long floor = 0, moved = 0;
        for (int a = 0; a < Count; a++)
        {
            for (int b = a + 1; b < Count; b++)
                minimum = Math.Min(minimum, Squared(candidatePosition[b] - candidatePosition[a]));
            var point = pose.InverseRotate(candidatePosition[a] - pose.Position);
            if (point.YRaw <= BowlDepth)
            {
                ulong square = Squared(point - new GrainVector(0, BowlRadius, 0));
                long outer = BowlRadius + 3 * Radius;
                if (square <= (ulong)(outer * outer + outer)) maximumWall = Math.Max(maximumWall, square);
            }
            floor = Math.Max(floor, -4 * S - candidatePosition[a].YRaw + Radius);
            if (pass != 0 && candidatePosition[a] != previousPosition[a]) moved++;
        }
        long pair = Math.Max(0, 2 * Radius - GrainVector.Root(minimum));
        long bowl = Math.Max(floor, maximumWall == 0 ? 0 : Math.Max(0, GrainVector.Root(maximumWall) - (BowlRadius - Radius)));
        auditLoadPeakPassCount = pass;
        switch (pass)
        {
CASES
        }
    }
}
'''.replace('FIELDS',fields).replace('WIDTHCASES',widthcases).replace('CASES',cases)
    return {PATH:(old,t),'src/Engine.Physics/Grains/RiceGrainPeakObserver.cs':('',helper)}

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('--patch',required=True,type=Path);a=ap.parse_args()
    assert a.root.resolve()!=Path(__file__).resolve().parents[2] and not (a.root/'.git').exists()
    changes=transform(a.root)
    for f,(_,t) in changes.items():(a.root/f).write_text(t)
    a.patch.write_text(''.join(''.join(difflib.unified_diff(o.splitlines(True),t.splitlines(True),fromfile='a/'+f if o else '/dev/null',tofile='b/'+f)) for f,(o,t) in changes.items()))
