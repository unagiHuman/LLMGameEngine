# J15: table of the engine / Chrome breakdown (medians, ms) from an out dir. python table.py <outDir>
import json, sys, glob, os
O = sys.argv[1]
def g(d, *k):
    for x in k:
        if d is None: return None
        d = d.get(x) if isinstance(d, dict) else None
    return d
def f(v, nd=2):
    return '-' if v is None else (f'{v:.{nd}f}' if isinstance(v, (int, float)) else str(v))
rows = []
for n in (1000, 10000, 50000):
    for s in 'ABCD':
        e = c = None
        p = f'{O}/engine-{s}-{n}.json'
        if os.path.exists(p):
            try: e = json.load(open(p))
            except Exception: e = None
        p = f'{O}/chrome-{s}-{n}.json'
        if os.path.exists(p): c = json.load(open(p))
        if not e and not c: continue
        es = g(e, 'pageFrameStats', 'ms') or {}; cs = g(c, 'stats', 'ms') or {}
        em = g(e, 'engineMs') or {}
        med = lambda d, k: g(d, k, 'median')
        rows.append(dict(scene=s, n=n,
          e_interval=med(es, 'interval'), e_frame=med(es, 'frame'), e_logic=med(es, 'logic'), e_umw=med(es, 'umw'), e_project=med(es, 'project'),
          e_sort=med(es, 'sort'), e_issue=med(es, 'issue'), e_render=med(es, 'render'),
          e_js=g(em, 'jsFrame (rAF callbacks writing commands)', 'median'), e_record=g(em, 'record (WebGL2 commands -> Vulkan)', 'median'),
          e_submit=g(em, 'submitAndPresent (GPU1 BeginPresent: record + present wait)', 'median'), e_loop=g(em, 'loopInterval', 'median'),
          e_gpu=g(e, 'engineGpu', 'gpuMeanMs'), e_bytes=g(e, 'managedBytesPerFrame', 'median'), e_heap=g(e, 'pageFrameStats', 'jsHeap', 'growthBytesPerFrame'),
          c_interval=med(cs, 'interval'), c_frame=med(cs, 'frame'), c_logic=med(cs, 'logic'), c_umw=med(cs, 'umw'), c_project=med(cs, 'project'),
          c_sort=med(cs, 'sort'), c_issue=med(cs, 'issue'), c_render=med(cs, 'render'), c_gpu=med(cs, 'gpu'), c_heap=g(c, 'stats', 'jsHeap', 'growthBytesPerFrame'),
          draws=g(e, 'pageFrameStats', 'drawCalls', 'median') or g(c, 'stats', 'drawCalls', 'median'),
          e_p95=g(es, 'interval', 'p95'), c_p95=g(cs, 'interval', 'p95')))
json.dump(rows, open(f'{O}/table.json', 'w'), indent=1)
H = '| 場面 | N | 側 | 1 frame の間隔 | ロジック | updateMatrixWorld | 一覧（projectObject） | 並べ替え | 発行 | JS の計 | C# 記録 | GPU | 確保 |'
print(H); print('|' + ' --- |' * 13)
for r in rows:
    print(f"| {r['scene']} | {r['n']} | engine | {f(r['e_loop'])} | {f(r['e_logic'])} | {f(r['e_umw'])} | {f(r['e_project'])} | {f(r['e_sort'])} | {f(r['e_issue'])} | {f(r['e_js'])} | {f(r['e_record'])} | {f(r['e_gpu'])} | JS {f((r['e_heap'] or 0)/1024,0)} KB・C# {f((r['e_bytes'] or 0)/1024,0)} KB |")
    print(f"| | | Chrome | {f(r['c_interval'])} | {f(r['c_logic'])} | {f(r['c_umw'])} | {f(r['c_project'])} | {f(r['c_sort'])} | {f(r['c_issue'])} | {f(r['c_frame'])} | - | {f(r['c_gpu'])} | JS {f((r['c_heap'] or 0)/1024,0)} KB |")
