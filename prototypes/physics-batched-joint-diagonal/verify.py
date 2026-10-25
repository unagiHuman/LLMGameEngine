"""Joint-diagonal experiment; reuse the previous serial build/authority audit.

Only the declared parent, two Physics sources, CLI prefix and output roots change.
The common audit compares all Save hashes/statistics/quality and pins the consumer.
"""
import importlib.util
import os
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('batched_reuse', HERE.parent / 'physics-batched-octagon-reuse/verify.py')
shared = importlib.util.module_from_spec(spec)
spec.loader.exec_module(shared)
shared.ROOT = Path(os.environ.get('JOINT_DIAGONAL_ROOT', '/workspace/.cache/llmge-batched-joint-diagonal-20261015'))
shared.RAW = Path(os.environ.get('JOINT_DIAGONAL_RAW', shared.REPO / 'artifacts/physics-batched-joint-diagonal-cloud-20261015'))
shared.SDK = Path(os.environ.get('JOINT_DIAGONAL_SDK', '/workspace/.tools/dotnet-10.0.401/dotnet'))
shared.ENV = dict(os.environ, DOTNET_ROOT=str(shared.SDK.parent),
                  DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli', NUGET_PACKAGES=shared.PACKAGES)
shared.PARENT = '2aff1d335d0f705668b683f6e375226c1e1ac3c6'
shared.NUMERICS = sorted(['src/Engine.Physics/Batched/BatchedConstraintSolver.cs',
                          'src/Engine.Physics/Batched/BatchedConstraintSolver.Blocks.cs'])
shared.NUMERIC = shared.NUMERICS
shared.CASE_PREFIX = 'joint-diagonal'
shared.RESULTS_PATH = HERE / 'results.json'
shared.CURRENT_SOURCE_VARIANT = 'base'
shared.RESULT_FIELDS = dict(adopted=False, currentSourceVariant='base',
                            candidatePatchSha256=shared.sha(HERE / 'reuse.patch'))


def apply_candidate(source):
    subprocess.run(['git', 'apply', '--no-index', '--unidiff-zero', str(HERE / 'reuse.patch')], cwd=source, check=True)


shared.TRANSFORM_REUSE = apply_candidate

if __name__ == '__main__':
    action = sys.argv[1]
    if action == 'freeze':
        shared.freeze()
    elif action == 'build':
        shared.build(sys.argv[2])
    elif action == 'run':
        shared.execute(*sys.argv[2:5])
    elif action == 'audit':
        shared.audit()
    else:
        raise ValueError(action)
