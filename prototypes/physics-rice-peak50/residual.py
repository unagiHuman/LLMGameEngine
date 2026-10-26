"""Evaluate the sphere wall endpoint once; both old endpoints coincide exactly."""
from pathlib import Path
import argparse,difflib
PATH='src/Engine.Physics/Grains/RiceGrainContacts.cs'
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path);ap.add_argument('--patch',required=True,type=Path);a=ap.parse_args()
    assert a.root.resolve()!=Path(__file__).resolve().parents[2] and not (a.root/'.git').exists()
    p=a.root/PATH;old=p.read_text();t=old
    anchor='''            for (int end = -1; end <= 1; end += 2)
            {
                var point = pose.InverseRotate(candidatePosition[i] + halfAxes[i] * F(end * S) - pose.Position);'''
    assert t.count(anchor)==1
    t=t.replace(anchor,'''            // Sphere has zero Half/halfAxes. Its second endpoint repeats the
            // same successful checked arithmetic and the same maximum update.
            for (int end = -1; end <= (CollisionShape == RiceCollisionShape.Sphere ? -1 : 1); end += 2)
            {
                var point = pose.InverseRotate(candidatePosition[i] + halfAxes[i] * F(end * S) - pose.Position);''')
    p.write_text(t);a.patch.write_text(''.join(difflib.unified_diff(old.splitlines(True),t.splitlines(True),fromfile='a/'+PATH,tofile='b/'+PATH)))
