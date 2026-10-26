"""Check the real NativeAOT C ABI on Linux; not a browser-wasm/GPU acceptance."""
import ctypes
import json
from pathlib import Path
import sys

library, output = map(Path, sys.argv[1:])
assert not output.exists()
engine = ctypes.CDLL(str(library))
engine.engine_init.argtypes = [ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_int]
engine.engine_init.restype = ctypes.c_int
engine.engine_update.argtypes = [ctypes.c_double, ctypes.c_int, ctypes.c_int, ctypes.c_int]
engine.engine_update.restype = ctypes.c_int
engine.engine_action.argtypes = [ctypes.c_char_p, ctypes.c_int, ctypes.c_int]
engine.engine_action.restype = ctypes.c_int
engine.engine_restore.argtypes = [ctypes.c_char_p, ctypes.c_int]
engine.engine_restore.restype = ctypes.c_int
for name in ('engine_state', 'engine_save', 'engine_error'):
    getattr(engine, name).restype = ctypes.c_char_p
engine.engine_dispose.restype = ctypes.c_int
checks = []


def check(label, condition):
    assert condition, (label, engine.engine_error().decode())
    checks.append(label)


def action(name):
    value = name.encode()
    check('action.' + name, engine.engine_action(value, len(value), 0) == 1)


def update(timestamp, gate=0, suspended=0):
    check('update.' + str(timestamp), engine.engine_update(timestamp, 0, gate, suspended) == 1)


def state():
    return json.loads(engine.engine_state())


scale = 1 << 32
prefab = json.dumps(dict(schemaVersion=1, id='65000000-0000-4000-8000-000000000001',
    body=dict(position=dict(xRaw='0', yRaw=str(scale // 4), zRaw='0'),
              velocity=dict(xRaw='0', yRaw='0', zRaw='0'), radiusRaw=str(scale // 4), grounded=True, lastContactId='floor'),
    boxes=[])).encode()
try:
    check('init', engine.engine_init(prefab, len(prefab), b'0' * 64, 64) == 1)
    action('start'); update(0)
    update(5, gate=1); update(10, gate=1); update(20)
    check('ordered-gate-edges', state()['tick'] == 1 and state()['inputSequence'] == 3 and not state()['gateOpen'])
    for frame in range(2, 51):
        update(frame * 20)
    check('native-fifty-ticks-in-one-second', state()['tick'] == 50 and state()['physicsContract'].endswith('fixed50-v2'))
    saved = bytes(engine.engine_save()); before = state()
    update(1020)
    check('restore', engine.engine_restore(saved, len(saved)) == 1 and state() == before)
    update(10_000); check('restore-clock-rebased', state()['tick'] == 50)
    update(10_020); check('restore-next-fixed-update', state()['tick'] == 51)
    held = bytes(engine.engine_save())
    check('reverse-time-refused', engine.engine_update(9_000, 0, 0, 0) == 0 and bytes(engine.engine_save()) == held)
    update(11_000, suspended=1); update(20_000)
    check('hidden-time-discarded', state()['tick'] == 51)
    update(20_020); check('resume-next-fixed-update', state()['tick'] == 52)
    output.write_text(json.dumps(dict(status='success', checks=len(checks), names=checks,
        scope='Linux x64 NativeAOT C ABI; no browser-wasm, Windows UI or GPU execution'), indent=2) + '\n')
    print('success native checks=' + str(len(checks)))
finally:
    assert engine.engine_dispose() == 1
