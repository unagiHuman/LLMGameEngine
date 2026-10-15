"""Run only the private coarse observer; normal performance is measured separately."""
from pathlib import Path
import json, os
import profile as baseline

REPO, RAW = baseline.REPO, baseline.RAW
ROOT = Path(os.environ.get('RICE_ALIGNED50_DETAIL_ROOT', '/workspace/.cache/llmge-rice-aligned50-audit-20261015'))
baseline.STAGE = ROOT / 'detail'
source = json.loads((RAW / 'detail-source-manifest.json').read_text())
product = json.loads((RAW / 'detail-runtime-product-manifest.json').read_text())
normal = json.loads((RAW / 'normal-source-manifest.json').read_text())
assert all(baseline.sha(REPO / f) == h for f, h in normal['source']['files'].items())
assert all(baseline.sha(Path(source['sourceRoot']) / f) == h for f, h in source['files'].items())
assert all(baseline.sha(baseline.STAGE / 'product-runtime' / f) == h for f, h in product['files'].items())
order = [('a', 'first'), ('a', 'second'), ('b', 'second'), ('b', 'first')]
(RAW / 'detail-run-order.json').write_text(json.dumps(dict(order=order,
    scope='Private observer only; same original W11 input and identical typed consumer source. No optimizer. Diagnostic clocks/counters change JIT shape and elapsed time; never pool into normal performance.'), indent=2) + '\n')
for rep, w in order:
    out = baseline.invoke(f'detail-{rep}-{w}', 'runtime', ['--input', str(REPO / f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'),
        '--profile', 'false', '--label', f'detail-{rep}-{w}'])
    baseline.cross(RAW / f'profile-off-a-{w}', out)
for w in ('first', 'second'):
    baseline.cross(RAW / f'detail-a-{w}', RAW / f'detail-b-{w}')
