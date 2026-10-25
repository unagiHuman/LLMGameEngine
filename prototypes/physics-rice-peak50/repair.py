"""Keep exact repair passes/order while reusing unchanged no-op pair results."""
from pathlib import Path
import argparse,difflib
PATH='src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs'

def transform(root):
    old=(root/PATH).read_text();t=old
    anchor='''            long repairProfile = ProfileStamp();''';assert t.count(anchor)==1
    t=t.replace(anchor,anchor+'''
            // Sphere-only scratch: cached non-separated status reproduces tests.
            // No receipt crosses the repair loop or a pair roster revision.
            bool repairReceipt = SolverMode == RiceSolverMode.SphereAdaptive && CollisionShape == RiceCollisionShape.Sphere;
            int repairPairRevision = -1;
            if (repairReceipt) Array.Fill(positionDirty, true);''')
    anchor='''                profile = ProfileStamp(); EnsurePairs(ref maximumPairs); PreparePairKernels();
                profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                if (ccd) { candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0); }
                for (int c = 0; c < pairCount; c++)
                {
                    var (a, b) = pairs[c]; if (PositionPairSeparated(a, b)) continue;
                    tests++; if (ProjectPair(c, a, b)) contactCount++;
                }
                for (int i = 0; i < Count; i++) SolveBowl(i, pose, pose, false);''';assert t.count(anchor)==1
    t=t.replace(anchor,'''                profile = ProfileStamp(); EnsurePairs(ref maximumPairs); PreparePairKernels();
                if (repairReceipt)
                {
                    if (repairPairRevision != pairRevision) Array.Fill(positionDirty, true);
                    repairPairRevision = pairRevision;
                    Array.Clear(nextPositionDirty);
                }
                profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                if (ccd) { candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0); }
                for (int c = 0; c < pairCount; c++)
                {
                    var (a, b) = pairs[c];
                    if (repairReceipt && !positionDirty[a] && !positionDirty[b] && !nextPositionDirty[a] && !nextPositionDirty[b])
                    {
                        // Both bodies were unchanged throughout the prior pass
                        // and the current prefix. The old projection returned false.
                        if (pairKernels[c].EndpointS != 0) tests++;
                        continue;
                    }
                    bool separated = PositionPairSeparated(a, b);
                    if (repairReceipt) pairKernels[c].EndpointS = separated ? 0 : 1;
                    if (separated) continue;
                    tests++;
                    if (!ProjectPair(c, a, b)) continue;
                    contactCount++;
                    if (repairReceipt) nextPositionDirty[a] = nextPositionDirty[b] = true;
                }
                for (int i = 0; i < Count; i++)
                {
                    var before = candidatePosition[i]; SolveBowl(i, pose, pose, false);
                    if (repairReceipt && before != candidatePosition[i]) nextPositionDirty[i] = true;
                }
                if (repairReceipt) (positionDirty, nextPositionDirty) = (nextPositionDirty, positionDirty);''')
    return {PATH:(old,t)}

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('--patch',required=True,type=Path);a=ap.parse_args()
    assert a.root.resolve()!=Path(__file__).resolve().parents[2] and not (a.root/'.git').exists()
    changes=transform(a.root)
    for f,(_,t) in changes.items():(a.root/f).write_text(t)
    a.patch.write_text(''.join(''.join(difflib.unified_diff(o.splitlines(True),t.splitlines(True),fromfile='a/'+f,tofile='b/'+f)) for f,(o,t) in changes.items()))
