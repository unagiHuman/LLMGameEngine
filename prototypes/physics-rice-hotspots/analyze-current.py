from pathlib import Path
import json,statistics,math
root=Path('/workspace/LLMGameEngine/artifacts/physics-rice-hotspots-cloud-20261015')
report={}
for prefix in ['current','detail']:
 result={}
 for w in ['first','second']:
  rows=[t for rep in ['a','b'] for t in json.loads((root/f'{prefix}-{rep}-{w}/report.json').read_text())['Measured']]
  for x in rows:
   t=x['Timings'];x['GapMs']=(t['Total']-sum(t[k] for k in ['Integration','Preparation','Velocity','Position','Geometry']))*1000/t['Frequency'];x['ExternalGapMs']=x['Milliseconds']-t['Total']*1000/t['Frequency']
  ordered=sorted(rows,key=lambda x:x['Milliseconds'],reverse=True);den=sum(max(x['Milliseconds']-15.625,0) for x in rows)
  groups={'all':rows,'overBudget':[x for x in rows if x['Milliseconds']>15.625],'top25percent':ordered[:16],'retry':[x for x in rows if x['Statistics']['SegmentRetries']>0],'noRetry':[x for x in rows if x['Statistics']['SegmentRetries']==0],'repair':[x for x in rows if x['Statistics']['PositionIterations']>0]}
  out={}
  for g,v in groups.items():
   if not v:continue
   out[g]={'count':len(v),'meanMs':statistics.mean(x['Milliseconds'] for x in v),'timeShare':sum(x['Milliseconds'] for x in v)/sum(x['Milliseconds'] for x in rows),'excessBudgetMs':sum(max(x['Milliseconds']-15.625,0) for x in v),'excessShare':sum(max(x['Milliseconds']-15.625,0) for x in v)/den,'internalGapMeanMs':statistics.mean(x['GapMs'] for x in v),'externalGapMeanMs':statistics.mean(x['ExternalGapMs'] for x in v),'phasesMeanMs':{k:statistics.mean(x['Timings'][k]*1000/x['Timings']['Frequency'] for x in v) for k in rows[0]['Timings'] if k!='Frequency'}}
   if v[0].get('AuditWork'):out[g]['auditMeans']={k:statistics.mean(x['AuditWork'][k] for x in v) for k in v[0]['AuditWork']}
  out['slowest']=[{'tick':x['RelativeTick'],'ms':x['Milliseconds'],'gapMs':x['GapMs'],'stats':x['Statistics']} for x in ordered[:4]]
  out['repeatedSameWork']=[{'tick':i,'minMs':min(rows[i]['Milliseconds'],rows[i+32]['Milliseconds']),'maxMs':max(rows[i]['Milliseconds'],rows[i+32]['Milliseconds']),'absoluteDifferenceMs':abs(rows[i]['Milliseconds']-rows[i+32]['Milliseconds'])} for i in range(32)]
  result[w]=out
 report[prefix]=result
(root/'hotspot-analysis.json').write_text(json.dumps(report,indent=2)+'\n')
for w,v in report['current'].items():print(w,{k:v[k] for k in ['all','retry','repair']})
