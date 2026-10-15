"""Apply one numerical candidate to a disposable source copy, never the checkout."""
from pathlib import Path
import argparse, difflib

G = 'src/Engine.Physics/Grains/'

def once(s, a, b):
    assert s.count(a) == 1, (a[:100], s.count(a))
    return s.replace(a, b)

def tree(files):
    p = G + 'RiceGrainAdaptiveCoverage.cs'; s = files[p]
    s = once(s, '        return index;\n    }\n\n    private void RefitAdaptiveCoverageLeaf',
        '        // Children and their bounds are complete. Preorder storage lets\n'
        '        // query skip this entire subtree without a traversal stack.\n'
        '        node.Left = adaptiveCoverageTreeCount;\n'
        '        return index;\n    }\n\n    private void RefitAdaptiveCoverageLeaf')
    s = once(s, '''        int stackCount = 0;
        adaptiveCoverageQueryStack[stackCount++] = 0;
        ref readonly var domain = ref adaptiveCoverageDomains[body];
        while (stackCount != 0)
        {
            int index = adaptiveCoverageQueryStack[--stackCount];''', '''        int index = 0;
        ref readonly var domain = ref adaptiveCoverageDomains[body];
        while (index < adaptiveCoverageTreeCount)
        {''')
    s = once(s, '            if (!AdaptiveCoverageBoundsOverlap(in domain, in node.Bounds)) continue;',
        '            if (!AdaptiveCoverageBoundsOverlap(in domain, in node.Bounds))\n'
        '            { index = node.Left; continue; }')
    s = once(s, '''                continue;
            }
            adaptiveCoverageQueryStack[stackCount++] = node.Right;
            adaptiveCoverageQueryStack[stackCount++] = node.Left;''', '''                index++;
                continue;
            }
            index++;''')
    files[p] = s

def early(files):
    p = G + 'RiceGrainAdaptiveCandidates.cs'; s = files[p]
    s = once(s, '        bool futureContact = false;\n        if (!futureContact && !currentContact)', '''        // Only bypass pure prediction arithmetic after proving that its old
        // checked operations cannot reject. Unknown slots retain the old order.
        if (!currentContact && axisNear && pair.ContactSlot >= 0
            && AdaptiveWarmPredictionArithmeticSafe(a, b)
            && PersistentPairDriftValid(pair.ContactSlot, delta))
        {
            reusedManifolds++; ActivatePersistent(pair.ContactSlot);
            SetAdaptiveActive(slot, AdaptivePairState.Active); return;
        }
        bool futureContact = false;
        if (!futureContact && !currentContact)''')
    s = once(s, '    private void RecheckAdaptivePair(int slot, ref int tests)', '''    private bool AdaptiveWarmPredictionArithmeticSafe(int a, int b)
    {
        // Each component in [-2^25,2^25), dt in [0,S]. With axisNear,
        // |delta_i|<2^15, |move_i|<=2^26, every projected square is <2^56
        // and the wide dot*S is <2^59. Original prediction cannot throw.
        const long limit = 1L << 25;
        var va = candidateVelocity[a]; var vb = candidateVelocity[b];
        ulong range = unchecked((ulong)(va.XRaw + limit) | (ulong)(va.YRaw + limit)
            | (ulong)(va.ZRaw + limit) | (ulong)(vb.XRaw + limit)
            | (ulong)(vb.YRaw + limit) | (ulong)(vb.ZRaw + limit));
        return range < (1UL << 26) && unchecked((ulong)adaptiveDiscoveryStep.Raw) <= (ulong)S;
    }

    private void RecheckAdaptivePair(int slot, ref int tests)''')
    files[p] = s

def layout(files):
    p = G + 'RiceGrainSphereRows.cs'; s = files[p]
    s = once(s, '        internal GrainVector Direction, WallVelocity;', '        internal GrainVector Direction;')
    s = once(s, '    private GrainSphereNormalRow[] sphereNormalRows = [];',
        '    private GrainSphereNormalRow[] sphereNormalRows = [];\n'
        '    // Wall values are cold for pair rows; keep identical slot identity.\n'
        '    private GrainVector[] sphereNormalWallVelocities = [];')
    s = once(s, '        sphereNormalRows = new GrainSphereNormalRow[PersistentContactCapacity];',
        '        sphereNormalRows = new GrainSphereNormalRow[PersistentContactCapacity];\n'
        '        sphereNormalWallVelocities = new GrainVector[PersistentContactCapacity];')
    s = once(s, '            row = new() { Direction = contact.Normal };',
        '            row = new() { Direction = contact.Normal };\n'
        '            sphereNormalWallVelocities[index] = default;')
    assert s.count('row.WallVelocity') == 3 and s.count('normal.WallVelocity') == 1
    s = s.replace('row.WallVelocity', 'sphereNormalWallVelocities[index]').replace('normal.WallVelocity', 'sphereNormalWallVelocities[index]')
    files[p] = s
    for name, count in [('RiceGrainAdaptiveGeometry.cs', 2), ('RiceGrainAdaptiveSupport.cs', 2)]:
        p = G + name; s = files[p]; assert s.count('row.WallVelocity') == count
        files[p] = s.replace('row.WallVelocity', 'sphereNormalWallVelocities[index]')

def main():
    a = argparse.ArgumentParser(); a.add_argument('mode', choices=['tree','early','layout']); a.add_argument('source', type=Path); a.add_argument('--patch', type=Path, required=True); args=a.parse_args()
    root=args.source.resolve(); assert root != Path(__file__).resolve().parents[2] and not (root/'.git').exists()
    paths={'tree':['RiceGrainAdaptiveCoverage.cs'], 'early':['RiceGrainAdaptiveCandidates.cs'], 'layout':['RiceGrainSphereRows.cs','RiceGrainAdaptiveGeometry.cs','RiceGrainAdaptiveSupport.cs']}[args.mode]
    old={G+n:(root/G/n).read_text() for n in paths}; new=dict(old)
    globals()[args.mode](new)
    patch=''.join(''.join(difflib.unified_diff(old[p].splitlines(True),new[p].splitlines(True),fromfile='a/'+p,tofile='b/'+p)) for p in old)
    assert patch and not args.patch.exists()
    for p,t in new.items(): (root/p).write_text(t)
    args.patch.parent.mkdir(parents=True,exist_ok=True); args.patch.write_text(patch)
    print('Applied', args.mode, 'files',len(old))

if __name__=='__main__': main()
