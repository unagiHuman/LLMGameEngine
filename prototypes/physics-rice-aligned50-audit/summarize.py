"""Aggregate existing reports; never build or run the engine."""
from pathlib import Path
import hashlib, json, math, os, statistics

REPO = Path(__file__).resolve().parents[2]
RAW = Path(os.environ.get('RICE_ALIGNED50_RAW', str(REPO / 'artifacts/physics-rice-aligned50-audit-cloud-20261015')))
OUT = Path(__file__).with_name('results.json')
PHASES = ('Integration', 'Preparation', 'Velocity', 'Position', 'Geometry')

def report(name):
    r = json.loads((RAW / name / 'report.json').read_text())
    assert r['Status'] == 'passed' and r['Failure'] is None
    assert r['FixedTicksPerSecond'] == 50 and r['ReplayTicks'] == 25 and r['LoadSuffixTicks'] == 13
    assert len(r['Warm']) == len(r['Measured']) == 25
    for row in r['Warm'] + r['Measured']:
        q = row['Quality']
        assert q['PairChecks'] == 499500
        assert all(q[k] <= .2501 for k in ('PairMillimetres', 'BowlMillimetres', 'FloorMillimetres'))
        assert row['Statistics']['EscapedGrains'] == 0
        # Private observer resets per StepPersistent; whole-Tick retries would
        # require aggregation outside that method instead of this report.
        assert row['Statistics']['RetryCount'] == 0
    return r

def distribution(values):
    v = sorted(values)
    return dict(count=len(v), mean=statistics.mean(v), median=statistics.median(v),
                p95=v[math.ceil(len(v) * .95) - 1], maximum=max(v), over20=sum(x > 20 for x in v))

def cpu_delta(name):
    c = json.loads((RAW / (name + '-command.json')).read_text())
    def parse(t): return dict((k, int(v)) for k, v in (line.split() for line in t.splitlines()))
    a, b = parse(c['cpuStatBefore']), parse(c['cpuStatAfter'])
    return {k: b[k] - a[k] for k in a}

def mean_group(rows, group):
    return {k: statistics.mean(r[group][k] for r in rows) for k in rows[0][group]}

names = [f'profile-{mode}-{rep}-{w}' for mode in ('off', 'on') for rep in ('a', 'b') for w in ('first', 'second')]
reports = {n: report(n) for n in names}
result = dict(
    scope='Current unchanged 1000-sphere SphereAdaptive, fixed50Hz TickAligned50. Independent processes, half-second warm/reload/measured. Phase clocks are diagnostic wall time, not exclusive CPU or expected savings.',
    head='7d70d09c4202dfb84448d6b4d33918ab55a90eb7',
    host=next(iter(reports.values()))['Host'],
    normalSourceAndProduct=json.loads((RAW / 'normal-source-manifest.json').read_text()),
    rawRoot=str(RAW), windows={}, reports={}, comparisons={})
all_rows = []
for name, r in reports.items():
    all_rows += r['Warm'] + r['Measured']
    delta = cpu_delta(name)
    assert delta['nr_throttled'] == delta['throttled_usec'] == 0
    result['reports'][name] = dict(summary=r['Summary'], cgroupDelta=delta, reportSha256=hashlib.sha256((RAW / name / 'report.json').read_bytes()).hexdigest())

for w in ('first', 'second'):
    modes = {}
    for mode in ('off', 'on'):
        rows = sum([reports[f'profile-{mode}-{rep}-{w}']['Measured'] for rep in ('a', 'b')], [])
        modes[mode] = dict(wallMilliseconds=distribution([r['Milliseconds'] for r in rows]),
            meanAllocatedBytes=statistics.mean(r['AllocatedBytes'] for r in rows),
            meanProcessAllocatedBytes=statistics.mean(r['ProcessAllocatedBytes'] for r in rows),
            gc={k: sum(r[k] for r in rows) for k in ('Gen0', 'Gen1', 'Gen2')})
        if mode == 'on':
            t = rows[0]['Timings']
            means = {k: statistics.mean(r['Timings'][k] * 1000 / r['Timings']['Frequency'] for r in rows) for k in t if k != 'Frequency'}
            modes[mode]['meanTimingMilliseconds'] = means
            modes[mode]['primaryPhasePercentOfTimingTotal'] = {k: 100 * means[k] / means['Total'] for k in PHASES}
            modes[mode]['outsidePrimaryPhasesMilliseconds'] = means['Total'] - sum(means[k] for k in PHASES)
            modes[mode]['finalRepairInclusivePercentOfTimingTotal'] = 100 * means['FinalRepair'] / means['Total']
            modes[mode]['nestedScopes'] = 'FinalRepair overlaps Preparation/Position/Geometry. Current/Future, CoverageBuild/Update/Guard and tree scopes overlap their parents; never sum all fields.'
            modes[mode]['workMeans'] = {g: mean_group(rows, g) for g in ('Statistics', 'AdaptiveWork', 'CoverageWork', 'GeometryWork')}
    modes['profileOnOffMeanDeltaPercent'] = 100 * (modes['on']['wallMilliseconds']['mean'] / modes['off']['wallMilliseconds']['mean'] - 1)
    modes['profileCostLimit'] = 'Flag comparison uses identical numerical/runtime DLLs. This small cloud cohort includes JIT/scheduling noise; the mean delta does not isolate clock overhead.'
    result['windows'][w] = modes

# Cross-checks were written only after comparing every gzip Save byte and all
# statistics/public-work fields, warm and measured, in the measurement driver.
for p in sorted(RAW.glob('*-vs-*.json')):
    c = json.loads(p.read_text())
    assert c['fullSaveBytesAndAllPublicWorkExact'] is True
    result['comparisons'][p.name] = c

detail_names = [f'detail-{rep}-{w}' for rep in ('a', 'b') for w in ('first', 'second')]
if all((RAW / n / 'report.json').exists() for n in detail_names):
    detail_reports = {n: report(n) for n in detail_names}
    d = dict(scope='Private observer only. Added method clocks/counters alter JIT shape and overhead; no measured speedup. Nested scopes are not additive. No new arrays.', windows={}, reports={},
        transform=json.loads((RAW / 'detail-observer-transform.json').read_text()),
        productHashes=json.loads((RAW / 'detail-runtime-product-manifest.json').read_text())['files'])
    for name, r in detail_reports.items():
        all_rows += r['Warm'] + r['Measured']
        delta = cpu_delta(name)
        assert delta['nr_throttled'] == delta['throttled_usec'] == 0
        d['reports'][name] = dict(summary=r['Summary'], cgroupDelta=delta, reportSha256=hashlib.sha256((RAW / name / 'report.json').read_bytes()).hexdigest())
    for w in ('first', 'second'):
        rows = sum([detail_reports[f'detail-{rep}-{w}']['Measured'] for rep in ('a', 'b')], [])
        p = 'auditLoadAligned'
        for row in rows:
            a = row['AuditWork']
            assert a[p+'SupportGateCalls'] == row['AdaptiveWork']['SupportRowChecks']
            assert a[p+'SupportGateCalls'] == a[p+'SupportGateFastCalls'] + a[p+'SupportGateFallbackCalls']
            assert a[p+'SupportGateSecondClauseCalls'] <= a[p+'SupportGateFallbackCalls']
            assert a[p+'SupportCutoffPrepareCalls'] == a[p+'SupportCutoffZeroDivisorCalls']
            assert a[p+'FinalClassificationBelow'] + a[p+'FinalClassificationEqual'] + a[p+'FinalClassificationAbove'] == 1000
        audit = mean_group(rows, 'AuditWork')
        d['windows'][w] = dict(wallMilliseconds=distribution([r['Milliseconds'] for r in rows]), auditMeans=audit,
            methodMilliseconds={k: v * 1000 / result['host']['StopwatchFrequency'] for k, v in audit.items() if k.endswith('Ticks')},
            supportSecondClausePerCutoffPreparation=audit[p+'SupportGateSecondClauseCalls']/audit[p+'SupportCutoffPrepareCalls'],
            potentialFinalClassificationRootsSavedPerTick=2*audit[p+'FinalClassificationBelow']+audit[p+'FinalClassificationEqual'],
            meanAllocatedBytes=statistics.mean(r['AllocatedBytes'] for r in rows),
            gc={k: sum(r[k] for r in rows) for k in ('Gen0', 'Gen1', 'Gen2')})
    result['detail'] = d

result['verification'] = dict(reportCount=len(reports) + (len(detail_names) if 'detail' in result else 0),
    warmMeasuredRowCount=len(all_rows), gzipSaveStreams=2 * (len(reports) + (len(detail_names) if 'detail' in result else 0)),
    maximumOracleMillimetres={k: max(r['Quality'][k] for r in all_rows) for k in ('PairMillimetres', 'BowlMillimetres', 'FloorMillimetres')},
    escaped=0, wholeTickRetries=0, allReportsPassed=True,
    measuredGc={k: sum(r['Measured'][i][k] for r in list(reports.values()) + (list(detail_reports.values()) if 'detail' in result else []) for i in range(25)) for k in ('Gen0', 'Gen1', 'Gen2')})
OUT.write_text(json.dumps(result, indent=2) + '\n')
print(json.dumps(result['verification'], indent=2))
for w, r in result['windows'].items():
    print(w, 'OFF', r['off']['wallMilliseconds'], 'ON', r['on']['wallMilliseconds'])
