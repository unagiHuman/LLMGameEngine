"""Focused cloud checks. Every command builds/runs serially in a fresh source snapshot."""
from pathlib import Path
import hashlib
import json
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[2]
ROOT = Path(os.environ.get('FIXED_UPDATE_ROOT', '/workspace/.cache/llmge-engine-fixed50-20261016/v1'))
RAW = Path(os.environ.get('FIXED_UPDATE_RAW', REPO / 'artifacts/engine-fixed50-cloud-20261016/v1'))
SDK = Path(os.environ.get('FIXED_UPDATE_SDK', '/workspace/.tools/dotnet-10.0.401/dotnet'))
PACKAGES = os.environ.get('NUGET_PACKAGES', '/workspace/.cache/nuget/packages')
RENDERING = os.environ.get('FIXED_UPDATE_RENDERING', '/workspace/.cache/llmge-rice-fixed50-20261015/v1/product-lab')
SOURCE = ROOT / 'source'
ENV = dict(os.environ, DOTNET_ROOT=str(SDK.parent), DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli', NUGET_PACKAGES=PACKAGES,
           MSBUILDDISABLENODEREUSE='1', DOTNET_CLI_USE_MSBUILD_SERVER='0', DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1')


def inventory(directory):
    return {str(p.relative_to(directory)): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(directory.rglob('*')) if p.is_file()}


def write(path, value):
    path.write_text(json.dumps(value, indent=2) + '\n')


def run(command, label):
    write(RAW / (label + '.command.json'), dict(cwd=str(SOURCE), command=list(map(str, command))))
    with (RAW / (label + '.log')).open('x') as log:
        subprocess.run(list(map(str, command)), cwd=SOURCE, env=ENV, stdout=log, stderr=subprocess.STDOUT, check=True)
    print(label, 'passed', flush=True)


def freeze():
    assert not ROOT.exists() and not RAW.exists(), 'Use fresh ROOT/RAW; previous evidence is retained.'
    RAW.mkdir(parents=True)
    for parent in ('src', 'tests/Engine.FixedUpdate.Probe', 'assets/gameplay'):
        for p in (REPO / parent).rglob('*'):
            if p.is_file() and (parent == 'assets/gameplay' or p.suffix in ('.cs', '.csproj') or p.name.endswith('.lock.json')) and not {'obj', 'bin'}.intersection(p.parts):
                target = SOURCE / p.relative_to(REPO); target.parent.mkdir(parents=True, exist_ok=True); shutil.copy2(p, target)
    for relative in ('Directory.Build.props', 'global.json', 'NuGet.Config'):
        shutil.copy2(REPO / relative, SOURCE / relative)
    write(RAW / 'source.json', inventory(SOURCE))
    print('frozen', len(inventory(SOURCE)), 'inputs', flush=True)


def build(label, project, extra=(), publish=False):
    assert inventory(SOURCE) == json.loads((RAW / 'source.json').read_text()), 'Frozen source changed'
    stage = ROOT / label; product = stage / 'product'
    options = ['-m:1', '-nr:false', '-p:UseSharedCompilation=false', '-p:NuGetAudit=false',
               '-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false',
               '-p:NuGetLockFilePath=' + str(stage / 'unused-private.lock.json'),
               '-p:PublishAot=' + ('true' if publish else 'false'), *extra]
    sources = ['--source', PACKAGES]
    checkout_cache = REPO / '.cache/nuget/packages'
    if checkout_cache.is_dir() and checkout_cache != Path(PACKAGES): sources += ['--source', checkout_cache]
    run([SDK, 'restore', project, '-r', 'linux-x64', *sources, '--artifacts-path', stage / 'build', *options], label + '-restore')
    run([SDK, 'publish' if publish else 'build', project, '-r', 'linux-x64', '-c', 'Release', '--no-restore',
         '--artifacts-path', stage / 'build', '-o', product, *options], label + '-build')
    write(RAW / (label + '-product.json'), inventory(product))
    assert inventory(SOURCE) == json.loads((RAW / 'source.json').read_text())
    return product


command = sys.argv[1]
if command == 'freeze':
    freeze()
elif command == 'integration':
    project = SOURCE / 'tests/Engine.FixedUpdate.Probe/Engine.FixedUpdate.Probe.csproj'
    reference = os.environ.get('FIXED_UPDATE_ENGINE_PRODUCT')
    if reference:
        # A corrected assertion may reuse the exact already-tested engine DLLs.
        # Only the consumer is rebuilt; source snapshots and first failure remain intact.
        reference = Path(reference)
        consumer = ROOT / 'consumer'; consumer.mkdir()
        shutil.copy2(SOURCE / 'Directory.Build.props', consumer / 'Directory.Build.props')
        shutil.copy2(project.parent / 'Program.cs', consumer / 'Program.cs')
        xml = ET.parse(project)
        group = xml.getroot().find('ItemGroup')
        for item in list(group):
            if item.tag == 'ProjectReference': group.remove(item)
            elif item.tag == 'Compile': item.set('Include', str((project.parent / item.get('Include')).resolve()))
        for name in ('Engine.Core', 'Engine.Gameplay', 'Engine.Physics', 'Engine.Gameplay.Windows', 'Engine.Gameplay.Browser.Runtime'):
            item = ET.SubElement(group, 'Reference', Include=name)
            ET.SubElement(item, 'HintPath').text = str(reference / (name + '.dll'))
        project = consumer / 'Engine.FixedUpdate.Probe.csproj'; xml.write(project)
        write(RAW / 'consumer-inputs.json', inventory(consumer))
        write(RAW / 'reference-product.json', inventory(reference))
    product = build(command, project)
    if reference:
        for name in ('Engine.Core', 'Engine.Gameplay', 'Engine.Physics', 'Engine.Gameplay.Windows', 'Engine.Gameplay.Browser.Runtime'):
            assert (product / (name + '.dll')).read_bytes() == (reference / (name + '.dll')).read_bytes()
    run([SDK, product / 'Engine.FixedUpdate.Probe.dll', '--output', RAW / 'integration'], 'integration-run')
elif command == 'development':
    product = build(command, 'src/Engine.Development.Probe/Engine.Development.Probe.csproj')
    run([SDK, product / 'Engine.Development.Probe.dll', '--fixed-step-only', '--output', RAW / 'development'], 'development-run')
elif command == 'rice':
    product = build(command, 'src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj')
    for mode in ('fixed50', 'aligned50', 'refined', 'adaptive', 'tangent-packing', 'sphere', 'preparation'):
        run([SDK, product / 'Engine.Physics.RiceProbe.dll', '--solver', 'adaptive', '--shape', 'sphere',
             '--' + mode + '-fixtures', '--output', RAW / ('rice-' + mode)], 'rice-' + mode + '-run')
elif command == 'lab':
    build(command, 'src/Engine.Physics.RiceLab/Engine.Physics.RiceLab.csproj', ['-p:RiceRenderingProduct=' + RENDERING])
elif command == 'console':
    build(command, 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', ['-p:EnableGameDevelopment=true'])
elif command == 'native':
    build(command, 'src/Engine.Gameplay.Browser/Engine.Gameplay.Browser.csproj', ['-p:NativeLib=Shared', '-p:SelfContained=true'], publish=True)
elif command == 'rice-extra':
    product = ROOT / 'rice/product'
    for mode in ('sphere', 'preparation'):
        run([SDK, product / 'Engine.Physics.RiceProbe.dll', '--solver', 'adaptive', '--shape', 'sphere',
             '--' + mode + '-fixtures', '--output', RAW / ('rice-' + mode)], 'rice-' + mode + '-run')
elif command == 'gameplay':
    product = build(command, 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj')
    run([SDK, product / 'Engine.Gameplay.Probe.dll', '--suite', REPO / 'tests/p6/fixtures-v1.json',
         '--details', REPO / 'tests/p6/contract-details-v1.json', '--output', RAW / 'gameplay'], 'gameplay-run')
else:
    raise ValueError(command)
