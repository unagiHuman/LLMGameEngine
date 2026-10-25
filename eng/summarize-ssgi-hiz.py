import json,hashlib,math
from pathlib import Path
base=Path('artifacts/instant-game-ssgi-hiz-20261023')
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def distribution(a):
 a=sorted(a);return dict(median=a[len(a)//2] if len(a)%2 else (a[len(a)//2-1]+a[len(a)//2])/2,p95=a[math.ceil(len(a)*.95)-1],maximum=a[-1],samples=len(a))
windows={}
for runtime in ['CoreCLR','NativeAOT']:
 windows[runtime]={}
 for tag,directory in [('reference','baseline-windows'),('hiZ','accepted-windows')]:
  files=list((base/directory/runtime/'gpu').glob('producer-*.ndjson'));assert len(files)==1
  rows=[json.loads(line) for line in files[0].read_text(encoding='utf-8-sig').splitlines()];assert len(rows)==180
  a=rows[10:];windows[runtime][tag]={'extent':[a[0]['width'],a[0]['height']],'warmup':10,'gpuStageSumMilliseconds':distribution([r['gpuStageMilliseconds'] for r in a]),'drawWallMilliseconds':distribution([r['totalMilliseconds'] for r in a]),'allocationBytes':a[-1]['allocationBytes']}
  if tag=='hiZ':windows[runtime][tag]['hierarchyLogicalBytes']=load(base/directory/runtime/'hiz-memory.json')['hierarchyLogicalBytes']
 windows[runtime]['medianGpuRatio']=windows[runtime]['hiZ']['gpuStageSumMilliseconds']['median']/windows[runtime]['reference']['gpuStageSumMilliseconds']['median']
browsers=list((base/'accepted-browser/browser').glob('*browser-disposed.json'));assert len(browsers)==1
browser=load(browsers[0])['report']
performance={'status':'measured','windows':windows,'browser':{'renderTarget':browser.get('renderTarget') or {'actual':[browser['hiZQuality']['samples'][0]['width'],browser['hiZQuality']['samples'][0]['height']],'reason':'Existing host accepted/candidate transaction fit; actual extent verified in Hi-Z samples'},'timing':browser['gpuTiming'],'hiZ':browser['hiZQuality']},'scope':'Same Windows 1920x1080 scene/camera sequence, sequential reference and Hi-Z runs. Reference was taken while SDK build ran, so CPU wall is descriptive, not a controlled speed claim. GPU stage sums exclude compositor. Browser and Windows timing scopes differ. Hi-Z gate-only diagnostic modes both build/retain the hierarchy. No all-frame 60 FPS certification.'}
(base/'performance.json').write_text(json.dumps(performance,indent=2),encoding='utf-8')
pixel=load(base/'accepted-windows/pixel-comparison.json')
comparisons=pixel['crossRuntime']
identical=sum((base/'accepted-windows/CoreCLR'/c['name']).read_bytes()==(base/'accepted-windows/NativeAOT'/c['name']).read_bytes() for c in comparisons)
(base/'pixel-comparison.json').write_text(json.dumps({'status':'compared','pairs':len(comparisons),'identicalPairs':identical,**pixel},indent=2),encoding='utf-8')
print(json.dumps({'windows':windows,'pngPairs':len(comparisons),'pngIdentical':identical}))
