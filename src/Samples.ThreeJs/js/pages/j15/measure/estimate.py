# J15: offload estimates (ms per frame, engine) from the measured breakdown. python estimate.py <out root>
# copy: JS reads position/quaternion/scale of each object into a typed array for C# (measured 0.03 us/object on the engine, poseCopy in out/nogl)
import json, os, sys
R = sys.argv[1]; COPY_US = 0.03
def load(n, s):
    for d in ('main', 'sweep'):
        p = f'{R}/{d}/engine-{s}-{n}.json'
        if os.path.exists(p):
            try:
                e = json.load(open(p)); e['pageFrameStats']['ms']; return e
            except Exception: pass
    if n == 50000 and s == 'C': return json.load(open(f'{R}/c50/engine-C-50000.json'))
    return None
print('| 場面 | N | 1 frame | ロジック（割合） | 1：行列・除外を C# | 2：WebGL の段で 1 draw | 1＋2＋three の一覧を通さない | 発行を Chrome 並みに |')
print('| --- | --- | --- | --- | --- | --- | --- | --- |')
rows = []
for n in (1000, 2000, 5000, 10000, 20000, 50000):
    for s in 'ABCD':
        e = load(n, s)
        if not e: continue
        m = e['pageFrameStats']['ms']; em = e['engineMs']
        med = lambda k: m[k]['median']
        frame = em['loopInterval']['median']; rec = em['record (WebGL2 commands -> Vulkan)']['median']
        c = None
        for d in ('main', 'sweep'):
            p = f'{R}/{d}/chrome-{s}-{n}.json'
            if os.path.exists(p): c = json.load(open(p))['stats']['ms']
        copy = COPY_US * n / 1000
        o1 = med('umw') + med('project') - copy                       # three skips compose and the frustum test; JS copies poses out
        o2 = rec                                                        # three still issues every call; the C# record of N draws becomes ~1
        o3 = med('umw') + med('project') + med('sort') + med('issue') + rec - copy   # the engine draws these objects itself
        o0 = med('issue') - (c['issue']['median'] if c else 0)
        logic = med('logic')
        rows.append(dict(scene=s, n=n, frame=frame, logic=logic, o1=o1, o2=o2, o3=o3, o0=o0))
        print(f"| {s} | {n} | {frame:.1f} | {logic:.1f}（{100 * logic / frame:.0f}%） | −{o1:.1f} | −{o2:.1f} | −{o3:.1f}（→ {frame - o3:.1f}） | −{o0:.1f} |")
json.dump(rows, open(f'{R}/estimate.json', 'w'), indent=1)
