# J15: self time of a V8 CPU profile (.cpuprofile JSON) by file and by function. python profile.py <profile> [top]
import json, sys, collections, os
p = json.load(open(sys.argv[1])); top = int(sys.argv[2]) if len(sys.argv) > 2 else 15
nodes = {n['id']: n for n in p['nodes']}
dt = collections.Counter()
for sid, d in zip(p['samples'], p['timeDeltas']): dt[sid] += d
total = sum(dt.values())
byfile, byfn = collections.Counter(), collections.Counter()
for nid, us in dt.items():
    cf = nodes[nid]['callFrame']; f = os.path.basename(cf['url'].split('?')[0]) or '(' + cf['functionName'] + ')'
    byfile[f] += us; byfn[f'{cf["functionName"] or "(anon)"} {f}:{cf["lineNumber"] + 1}'] += us
print(f'total {total / 1000:.0f} ms sampled')
for k, v in byfile.most_common(top): print(f'  {100 * v / total:5.1f}%  {k}')
print('functions:')
for k, v in byfn.most_common(top): print(f'  {100 * v / total:5.1f}%  {k}')
