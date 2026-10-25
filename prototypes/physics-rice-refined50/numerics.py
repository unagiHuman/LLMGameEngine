"""Apply one numerical Refined variant to an isolated source copy."""
from pathlib import Path
import argparse,difflib
P='src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs'
PROJ='src/Engine.Physics/Grains/RiceGrainProjection.cs'

def changes(root,mode):
    old={f:(root/f).read_text() for f in [P,PROJ]};out=dict(old)
    if mode in ['checks','checks-toss']:
        anchor='''                if ((projectionPasses & (projectionPasses - 1)) == 0 || projectionPasses == 32)'''
        assert out[P].count(anchor)==1
        extra=' && FixedTossActive(Tick * S, proposedToss)' if mode=='checks-toss' else ''
        out[P]=out[P].replace(anchor,'''                if ((projectionPasses & (projectionPasses - 1)) == 0 || projectionPasses == 32
                    || AdaptiveSolverProfile == RiceAdaptiveSolverProfile.RefinedEXTRA && projectionPasses > 8 && (projectionPasses & 1) == 0)'''.replace('EXTRA',extra))
    elif mode in ['gain100','gain125']:
        gain='S' if mode=='gain100' else '5 * S / 4'
        original=old[PROJ];start=original.index('    private bool ProjectPair(');end=original.index('    private void ProjectBowl(',start)
        method=original[start:end].replace('ProjectPair(', 'ProjectRefinedPair(',1).replace('F(3 * S / 2)',f'F({gain})')
        assert method.count(f'F({gain})')==2 and 'ProjectRefinedPair' not in original
        out[PROJ]=original[:end]+method+original[end:]
        anchor='''                    tests++; if (ProjectPair(c, a, b)) contactCount++;''';assert out[P].count(anchor)==1
        out[P]=out[P].replace(anchor,'''                    tests++;
                    if (AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && FixedTossActive(Tick * S, proposedToss)
                        ? ProjectRefinedPair(c, a, b) : ProjectPair(c, a, b)) contactCount++;''')
    elif mode=='alternating':
        anchor='''                for (int c = 0; c < pairCount; c++)
                {
                    var (a, b) = pairs[c]; if (PositionPairSeparated(a, b)) continue;''';assert out[P].count(anchor)==1
        out[P]=out[P].replace(anchor,'''                bool reverseRepair = AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined
                    && FixedTossActive(Tick * S, proposedToss) && (projectionPasses & 1) != 0;
                for (int at = 0; at < pairCount; at++)
                {
                    int c = reverseRepair ? pairCount - 1 - at : at;
                    var (a, b) = pairs[c]; if (PositionPairSeparated(a, b)) continue;''')
    else:raise ValueError(mode)
    return {f:(old[f],t) for f,t in out.items() if t!=old[f]}

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('mode');ap.add_argument('--patch',required=True,type=Path);a=ap.parse_args()
    assert a.root.resolve()!=Path(__file__).resolve().parents[2] and not (a.root/'.git').exists()
    cc=changes(a.root,a.mode)
    for f,(_,t) in cc.items():(a.root/f).write_text(t)
    a.patch.write_text(''.join(''.join(difflib.unified_diff(o.splitlines(True),t.splitlines(True),fromfile='a/'+f,tofile='b/'+f)) for f,(o,t) in cc.items()))
