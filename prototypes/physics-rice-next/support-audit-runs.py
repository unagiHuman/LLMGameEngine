from pathlib import Path
import json,runpy,statistics
ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=Path('/workspace/LLMGameEngine/artifacts/physics-rice-next-cloud-20261015');d=runpy.run_path(str(ROOT/'trial.py'));out={};order=[]
for mode,feature in [('off','none'),('on','support')]:
 for w in ['first','second']:order.append({'name':f'support-audit-{mode}-{w}','window':w,'mode':mode,'feature':feature})
(RAW/'support-audit-order.json').write_text(json.dumps({'scope':'Private diagnostic work attribution only; same numerical sources with Physics RICE_SUPPORT_UNION_AUDIT. Not used as speed evidence. Four processes, same full original W09 protocol.','order':order},indent=2)+'\n')
for x in order:
 d['run'](x['name'],x['window'],ROOT/'support-audit/product/Engine.Physics.RiceRuntime.Probe.dll',('--feature',x['feature']))
 d['cross'](RAW/f'support-{x["mode"]}-a-{x["window"]}',RAW/x['name'])
for w in ['first','second']:
 a=json.loads((RAW/f'support-audit-off-{w}/report.json').read_text());b=json.loads((RAW/f'support-audit-on-{w}/report.json').read_text());p='auditLoadNextSupport'
 for phase in ['Warm','Measured']:
  for x,y in zip(a[phase],b[phase]):
   u,v=x['AuditWork'],y['AuditWork'];assert u[p+'LegacyPostpassLinkedVisits']==v[p+'UnionCandidateEdges'];assert v[p+'UnionCandidateEdges']==v[p+'UnionPostpassRows']+v[p+'UnionDuplicateEdges'];assert v[p+'LegacyPostpassLinkedVisits']==0
 out[w]={mode:{k:statistics.mean(t['AuditWork'][k] for t in r['Measured']) for k in r['Measured'][0]['AuditWork']} for mode,r in [('off',a),('on',b)]}
(RAW/'support-audit-means.json').write_text(json.dumps(out,indent=2)+'\n');print('audit work identities passed',out)
