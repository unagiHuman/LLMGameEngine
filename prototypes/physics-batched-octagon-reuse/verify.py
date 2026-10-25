"""Freeze, build and compare a single Batched PointRows optimization.

Builds and engine processes are deliberately serial. Products/raw reports stay
outside Git; the same compiled consumer and Core run against both Physics DLLs.
"""
import hashlib
import json
import math
import os
from pathlib import Path
import resource
import shutil
import statistics
import subprocess
import sys

REPO = Path(__file__).resolve().parents[2]
ROOT = Path(os.environ.get('OCTAGON_ROOT', '/workspace/.cache/llmge-batched-octagon-20261015'))
RAW = Path(os.environ.get('OCTAGON_RAW', REPO / 'artifacts/physics-batched-octagon-cloud-20261015'))
SDK = Path(os.environ.get('OCTAGON_SDK', '/workspace/.tools/dotnet-10.0.401/dotnet'))
PACKAGES = os.environ.get('NUGET_PACKAGES', '/workspace/.cache/nuget/packages')
PARENT = '94c5ec5341483fac9a54a4de1aa6fdbb6a444ddd'
NUMERIC = 'src/Engine.Physics/Batched/BatchedConstraintSolver.cs'
NUMERICS = [NUMERIC]
CASE_PREFIX = 'octagon'
RESULTS_PATH = Path(__file__).resolve().parent / 'results.json'
TRANSFORM_REUSE = None
CURRENT_SOURCE_VARIANT = 'reuse'
RESULT_FIELDS = {}
PROJECT = 'src/Engine.Physics.BatchedProbe/Engine.Physics.BatchedProbe.csproj'
ENV = dict(os.environ, DOTNET_ROOT=str(SDK.parent),
           DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli', NUGET_PACKAGES=PACKAGES)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write(path, data):
    path.write_text(json.dumps(data, indent=2) + '\n')


def inventory(root):
    return {str(p.relative_to(root)): sha(p) for p in sorted(root.rglob('*')) if p.is_file()}


def check(root, entries):
    assert inventory(root) == entries, str(root)


def run(cmd, cwd, log):
    def cpu_stat():
        path = Path('/sys/fs/cgroup/cpu.stat')
        return dict((k, int(v)) for k, v in (line.split() for line in path.read_text().splitlines())) if path.exists() else {}
    before = cpu_stat()
    usage = resource.getrusage(resource.RUSAGE_CHILDREN)
    command = dict(cwd=str(cwd), command=list(map(str, cmd)))
    write(log.with_suffix('.command.json'), command)
    with log.open('w') as output:
        subprocess.run(list(map(str, cmd)), cwd=cwd, env=ENV,
                       stdout=output, stderr=subprocess.STDOUT, check=True)
    after = cpu_stat()
    completed = resource.getrusage(resource.RUSAGE_CHILDREN)
    write(log.with_suffix('.execution.json'), dict(**command,
          cgroupDelta={k: after[k] - before[k] for k in before},
          childUserSeconds=completed.ru_utime - usage.ru_utime,
          childSystemSeconds=completed.ru_stime - usage.ru_stime))


def freeze():
    assert not ROOT.exists(), 'Use a fresh OCTAGON_ROOT; previous evidence is retained.'
    RAW.mkdir(parents=True, exist_ok=True)
    files = []
    for directory in ['src/Engine.Core', 'src/Engine.Physics', 'src/Engine.Physics.BatchedProbe']:
        files += [p for p in (REPO / directory).rglob('*')
                  if p.is_file() and (p.suffix in ('.cs', '.csproj') or p.name.endswith('.lock.json'))
                  and not {'obj', 'bin'}.intersection(p.relative_to(REPO / directory).parts)]
    files += [REPO / p for p in ['Directory.Build.props', 'global.json', 'NuGet.Config',
                                  'src/Engine.Physics.CrowdLab/CrowdScene.cs']]
    for name in ['base', 'reuse']:
        source = ROOT / name / 'source'
        for p in files:
            q = source / p.relative_to(REPO)
            q.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(p, q)
        if name == 'base':
            for relative in NUMERICS:
                (source / relative).write_bytes(subprocess.check_output(
                    ['git', 'show', PARENT + ':' + relative], cwd=REPO))
        elif TRANSFORM_REUSE is not None:
            TRANSFORM_REUSE(source)
        write(RAW / (name + '-source.json'), inventory(source))
    base = inventory(ROOT / 'base/source')
    reuse = inventory(ROOT / 'reuse/source')
    assert base.keys() == reuse.keys()
    assert [f for f in base if base[f] != reuse[f]] == sorted(NUMERICS)
    print('Frozen', len(base), 'inputs;', len(NUMERICS), 'Physics source differences.', flush=True)


def build(name):
    stage = ROOT / name
    source = stage / 'source'
    check(source, json.loads((RAW / (name + '-source.json')).read_text()))
    product = stage / 'product'
    assert not product.exists()
    opts = ['-m:1', '-nr:false', '-p:UseSharedCompilation=false', '-p:PublishAot=false',
            '-p:NuGetAudit=false', '-p:RestorePackagesWithLockFile=false',
            '-p:RestoreLockedMode=false', '-p:NuGetLockFilePath=' + str(stage / 'private.lock.json')]
    run([SDK, 'restore', PROJECT, '-r', 'linux-x64', '--source', PACKAGES,
         '--artifacts-path', stage / 'build', *opts], source, RAW / (name + '-restore.log'))
    run([SDK, 'build', PROJECT, '-c', 'Release', '-r', 'linux-x64', '--no-restore',
         '--artifacts-path', stage / 'build', '-o', product, *opts], source, RAW / (name + '-build.log'))
    check(source, json.loads((RAW / (name + '-source.json')).read_text()))
    write(RAW / (name + '-as-built-product.json'), inventory(product))
    if name == 'reuse':
        for p in (ROOT / 'base/product').iterdir():
            if p.is_file() and p.name not in ('Engine.Physics.dll', 'Engine.Physics.pdb'):
                shutil.copy2(p, product / p.name)
    write(RAW / (name + '-product.json'), inventory(product))
    print('Built', name, flush=True)


def execute(name, mode, label):
    product = ROOT / name / 'product'
    check(product, json.loads((RAW / (name + '-product.json')).read_text()))
    output = RAW / label
    assert not output.exists()
    run([SDK, product / 'Engine.Physics.BatchedProbe.dll', '--case', CASE_PREFIX + '-' + mode,
         '--output', output], REPO, RAW / (label + '.log'))
    print('Passed', label, flush=True)


def samples(values):
    values = sorted(values)
    return dict(n=len(values), mean=statistics.mean(values), median=statistics.median(values),
                p95=values[math.ceil(.95 * len(values)) - 1], maximum=max(values))


def audit():
    reports = {name: json.loads((RAW / name / 'report.json').read_text()) for name in
               ['base-verify', 'reuse-verify', 'cost-a1', 'cost-b1', 'cost-b2', 'cost-a2']}
    assert all(r['status'] == 'passed' for r in reports.values())
    assert all(r['case'] == CASE_PREFIX + ('-cost' if name.startswith('cost-') else '-verify')
               for name, r in reports.items())
    assert reports['base-verify'] == reports['reuse-verify'], 'Verify authority or diagnostic difference'
    reference = reports['base-verify']
    assert reference['statisticsFieldCount'] == 24
    verified = {f['id']: f for f in reference['fixtures']}
    timed = {}
    for name, report in reports.items():
        if not name.startswith('cost-'):
            continue
        assert (report['warmTicks'], report['measuredTicks'], report['statisticsFieldCount']) == (16, 16, 24)
        for window in report['windows']:
            assert window['status'] == 'passed' and window['untimedReplayFinalSaveByteExact']
            assert window['completedTicks'] == 32 and window['completedMeasuredTicks'] == 16
            authority = [{k: v for k, v in row.items()
                          if k not in ['milliseconds', 'allocatedBytes', 'collections']} for row in window['ticks']]
            assert authority == verified[window['id']]['ticks'], (name, window['id'], 'Save / Statistics / Quality')
            assert all(len(row['statistics']) == 24 for row in authority)
            measured = [row for row in window['ticks'] if 'milliseconds' in row]
            assert len(measured) == 16
            times = [row['milliseconds'] for row in measured]
            stats = samples(times)
            for key, reported in [('mean', 'meanMilliseconds'), ('median', 'medianMilliseconds'),
                                  ('p95', 'p95Milliseconds'), ('maximum', 'maxMilliseconds')]:
                assert math.isclose(stats[key], window[reported], rel_tol=1e-12), (name, key)
            assert window['stepAllocatedBytes'] == sum(row['allocatedBytes'] for row in measured)
            assert window['stepCollections'] == [sum(row['collections'][g] for row in measured) for g in range(3)]
            timed[(name, window['id'])] = measured
    summary = []
    for case_id in [w['id'] for w in reports['cost-a1']['windows']]:
        base = timed[('cost-a1', case_id)] + timed[('cost-a2', case_id)]
        reuse = timed[('cost-b1', case_id)] + timed[('cost-b2', case_id)]
        a, b = samples([r['milliseconds'] for r in base]), samples([r['milliseconds'] for r in reuse])
        summary.append(dict(id=case_id, baseMilliseconds=a, reuseMilliseconds=b,
                            meanChangePercent=(b['mean'] / a['mean'] - 1) * 100,
                            allocatedBytes=dict(base=sum(r['allocatedBytes'] for r in base),
                                                reuse=sum(r['allocatedBytes'] for r in reuse)),
                            collections=dict(base=[sum(r['collections'][g] for r in base) for g in range(3)],
                                             reuse=[sum(r['collections'][g] for r in reuse) for g in range(3)]),
                            processMeans={name: statistics.mean(r['milliseconds'] for r in timed[(name, case_id)])
                                          for name in ['cost-a1', 'cost-b1', 'cost-b2', 'cost-a2']}))
    manifests = {}
    for name in ['base', 'reuse']:
        source = json.loads((RAW / (name + '-source.json')).read_text())
        check(ROOT / name / 'source', source)
        product = json.loads((RAW / (name + '-product.json')).read_text())
        check(ROOT / name / 'product', product)
        manifests[name] = dict(sourceInputs=len(source), sourceManifestSha256=sha(RAW / (name + '-source.json')),
                               productManifestSha256=sha(RAW / (name + '-product.json')),
                               physicsSha256=product['Engine.Physics.dll'])
        for f, h in source.items():
            if name == CURRENT_SOURCE_VARIANT:
                assert sha(REPO / f) == h, 'Current source differs: ' + f
    base = json.loads((RAW / 'base-product.json').read_text())
    reuse = json.loads((RAW / 'reuse-product.json').read_text())
    assert base.keys() == reuse.keys()
    assert [f for f in base if base[f] != reuse[f]] == ['Engine.Physics.dll', 'Engine.Physics.pdb']
    executions = {name: json.loads((RAW / (name + '.execution.json')).read_text())
                  for name in reports}
    result = dict(parent=PARENT, sourceChange=NUMERIC, pinning=manifests,
                  verification=dict(reports=6, exactVerifyReport=True, statisticsFields=24,
                                    verifyPrimaryTicks=sum(len(f['ticks']) for f in verified.values()) * 2,
                                    verifySuffixSteps=sum(len(f['loadForkSuffix']) for f in verified.values()) * 4,
                                    costReplayTicksCompared=4 * 3 * 32, timedSamples=4 * 3 * 16,
                                    sameConsumerAndCore=True),
                  performance=summary,
                  cgroupDeltas={name: r['cgroupDelta'] for name, r in executions.items()},
                  scope='One independent-process ABBA, natural JIT/GC, Jobs4, 16 warm + 16 measured ticks per fixture. Linux CPU only. Save/statistics/quality evidence from untimed exact replay. No all-World, Rice, GPU, SDK or other ISA performance claim.')
    result.update(RESULT_FIELDS)
    write(RAW / 'audit-results.json', result)
    write(RESULTS_PATH, result)
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    action = sys.argv[1]
    if action == 'freeze':
        freeze()
    elif action == 'build':
        build(sys.argv[2])
    elif action == 'run':
        execute(*sys.argv[2:5])
    elif action == 'audit':
        audit()
    else:
        raise ValueError(action)
