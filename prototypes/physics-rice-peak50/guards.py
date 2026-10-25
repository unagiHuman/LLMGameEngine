"""Record the first refused pair/floor/bowl guard in bounded W11 trials only."""
from pathlib import Path
import argparse,difflib
P='src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs'
A='src/Engine.Physics/Grains/RiceGrainSphereAdaptive.cs'
PREFIX='auditLoadPeakGuard'
def transform(root):
    old={f:(root/f).read_text() for f in [P,A]};changed=dict(old)
    fields=['Count','Truncated','PostPair','PostFloor','PostBowl','GrowthPair','GrowthFloor','GrowthBowl']
    eventfields=['Kind','Post','A','B','Clock','Width','Move','Budget']
    fields += [f'Event{i}{k}' for i in range(8) for k in eventfields]
    reset='\n'.join('        '+PREFIX+n+' = 0;' for n in fields)
    t=changed[P];anchor='        stepping = true;';assert t.count(anchor)==1
    t=t.replace(anchor,anchor+'\n        peakGuardPost = false;\n'+reset)
    anchor='''                        bool fits = covered && FixedSphereCcdMotionFits(dt, Tick * S + clock, proposedToss, width,
                            RiceCcdSubdivisionContext.PostImpulse, adaptivePendingPrepared);''';assert t.count(anchor)==1
    t=t.replace(anchor,'                        peakGuardPost = true;\n'+anchor+'\n                        peakGuardPost = false;');changed[P]=t
    t=changed[A]
    anchor='''            return false;
        }
        // The old loop counts the complete pair prefix''';assert t.count(anchor)==1
    t=t.replace(anchor,'''            AuditPeakGuardFailure(1, a, b, clock, clockWidth, Manhattan(move), budget);
'''+anchor)
    anchor='''                if (!(floorMinimum >= -4 * S + Radius - InternalDepth + 4 && (move.YRaw >= 0 || prepared)))
                    return false;''';assert t.count(anchor)==1
    t=t.replace(anchor,'''                if (!(floorMinimum >= -4 * S + Radius - InternalDepth + 4 && (move.YRaw >= 0 || prepared)))
                {
                    AuditPeakGuardFailure(2, i, -1, clock, clockWidth, Math.Abs(move.YRaw) + 4, budget);
                    return false;
                }''')
    anchor='''            if (wallMove > budget) return false;''';assert t.count(anchor)==1
    t=t.replace(anchor,'''            if (wallMove > budget)
            {
                AuditPeakGuardFailure(3, i, -1, clock, clockWidth, wallMove, budget);
                return false;
            }''');changed[A]=t
    decl='\n'.join('    private long '+PREFIX+n+';' for n in fields)
    cases='\n'.join('            case '+str(i)+': '+ ' '.join(PREFIX+f'Event{i}{k} = '+v+';' for k,v in zip(eventfields,['kind','peakGuardPost ? 1 : 0','a','b','clock','width','move','budget']))+' break;' for i in range(8))
    helper='''namespace Engine.Physics.Grains;
public sealed partial class RiceGrainWorld
{
    private bool peakGuardPost;
DECL
    private void AuditPeakGuardFailure(int kind, int a, int b, long clock, int width, long move, long budget)
    {
        if (peakGuardPost)
        {
            if (kind == 1) auditLoadPeakGuardPostPair++;
            else if (kind == 2) auditLoadPeakGuardPostFloor++;
            else auditLoadPeakGuardPostBowl++;
        }
        else
        {
            if (kind == 1) auditLoadPeakGuardGrowthPair++;
            else if (kind == 2) auditLoadPeakGuardGrowthFloor++;
            else auditLoadPeakGuardGrowthBowl++;
        }
        switch (auditLoadPeakGuardCount++)
        {
CASES
            default: auditLoadPeakGuardTruncated++; break;
        }
    }
}
'''.replace('DECL',decl).replace('CASES',cases)
    changes={f:(old[f],t) for f,t in changed.items()};changes['src/Engine.Physics/Grains/RiceGrainPeakGuardObserver.cs']=('',helper);return changes
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('--patch',required=True,type=Path);a=ap.parse_args()
    assert a.root.resolve()!=Path(__file__).resolve().parents[2] and not (a.root/'.git').exists()
    changes=transform(a.root)
    for f,(_,t) in changes.items():(a.root/f).write_text(t)
    a.patch.write_text(''.join(''.join(difflib.unified_diff(o.splitlines(True),t.splitlines(True),fromfile='a/'+f if o else '/dev/null',tofile='b/'+f)) for f,(o,t) in changes.items()))
