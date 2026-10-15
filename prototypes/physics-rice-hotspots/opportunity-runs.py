from pathlib import Path
import json,runpy,statistics,sys
ROOT=Path('/workspace/.cache/llmge-rice-hotspots-20261015');RAW=Path('/workspace/LLMGameEngine/artifacts/physics-rice-hotspots-cloud-20261015')

def summarize():
    summary={}
    for window in ['first','second']:
        report=json.loads((RAW/f'opportunities-a-{window}/report.json').read_text());assert report['Status']=='passed'
        for phase in ['Warm','Measured']:
            for tick in report[phase]:
                v=tick['AuditWork'];p='auditLoadHot'
                assert not any(n for k,n in v.items() if 'InvariantFailures' in k)
                assert v[p+'CurrentExpiredSeparated']==v[p+'CurrentOneExpiredSeparated']+v[p+'CurrentBothExpiredSeparated']
                assert v[p+'CurrentCombinedSafe']==sum(v[p+k] for k in ['CurrentCombinedSafeAxisFar','CurrentCombinedSafeWarmWins','CurrentCombinedSafeNegativeRecertify','CurrentCombinedSafeAppend','CurrentCombinedSafeFreshCertify'])
                assert v[p+'SupportDenseStableUnsafeGates']+v[p+'SupportSparseStableUnsafeGates']==v[p+'SupportStableUnsafeNoDeltaSolves']
                assert v[p+'SupportUnsafeSolves']==v[p+'SupportDeltaSolves']+v[p+'SupportNoDeltaSolves']
                assert v[p+'ClampCertifiedInputs']==v[p+'ClampEqualCapCertifiedInputs']+v[p+'ClampExpandedCapCertifiedInputs']
                assert sum(v[p+k] for k in ['ClampPrepareCalls','ClampSolveCalls','ClampRelaxCalls'])==sum(v[p+k] for k in ['ClampZeroCalls','ClampInsideCalls','ClampScaledCalls'])
        rows=report['Measured'];assert len(rows)==32
        summary[window]={k:statistics.mean(t['AuditWork'][k] for t in rows) for k in rows[0]['AuditWork']}
    (RAW/'opportunities-means.json').write_text(json.dumps(summary,indent=2)+'\n')
    return summary

if __name__=='__main__':
    if sys.argv[1]=='run':
        driver=runpy.run_path(str(ROOT/'audit-runs.py'))
        for window in ['first','second']:
            driver['run']('opportunities-a-'+window,window,ROOT/'opportunities/product/Engine.Physics.RiceRuntime.Probe.dll')
            driver['cross']('current-a-'+window,'opportunities-a-'+window)
    else: assert sys.argv[1]=='summarize'
    summarize();print('opportunity means and invariants passed')
