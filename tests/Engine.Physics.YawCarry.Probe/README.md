# Yaw carry CPU Probe

This outer draft has not been compiled or executed. Copy the whole project to
`<SourceRoot>/tests/Engine.Physics.YawCarry.Probe` before the parent executor's
private offline builds. Its literal `../../src/Engine.Physics` reference is for
that source layout. Do not build it against an unrelated outer `src` directory.

The nine fixed cases are `identity`, `quarter`, `sampler`, `schedule`,
`boundaries`, `orbit`, `ownership`, `snapshot`, and `resume`. An unknown case
produces a failed report. No expectation, historical fixture or golden is updated.
The public contract under test is YAWCTL17: fixed-COM pure-yaw Box and prescribed
Capsule geometry; the nested all-static query world always has Tick 0. This is
not dynamic rotation, friction carry, a walking controller, ECS/UI/GPU/SDK or an
other-CPU certification.

Run the built product with:

```text
<probe> --output <fresh-directory>
<probe> --output <fresh-directory> --case orbit
<probe> --output <fresh-directory> --resume <accepted-main>/pending/pending.bin
<probe> --output <fresh-directory> --resume <accepted-main>/mid/pending.bin
```

BigInteger rational nearest-even arithmetic, integer square roots, raw yaw matrix
products and the absolute-Tick sampler form an independent oracle. Source and
target equal in raw bytes bypass interior normalization. A legal near-unit
constant quaternion `(0,S+3,0,0)` detects accidental normalization. Other cases
include both 90-degree directions, fractional/negative anchors, oblique source,
shortest-hemisphere canonical sign crossing, nonorthogonal near-unit endpoints,
eight 32-Tick schedules without accumulated drift, a 64-bit epoch, exact local
support-margin boundary, zero Capsule segment, the maximum floor enclosure,
and duration limits. Duration 4096 covers preflight and the first actual sample;
it is not a full 4096-Step continuation or a long-duration stability claim.

The arc trap independently proves clear endpoints and chord, yet an intersecting
interior arc. Separate cases reject a floor-only swept wall and a ceiling. A
corner obstacle intersects the enclosure AABB while passing the filled-cylinder
proof. Constant-pose targets use exact current clearance. Named refusals and
complete owner bytes are required; an unknown code fails the case.

External rehashed candidates check settings/scene identity, full nested COM and
yaw, canonical flags/lengths/hash, current pose and Carry, plan epoch/source,
pending duration, busy-plan replacement and whole-orbit certificate. Save,
Restore, Fork, constructor input, query-world getters and result arrays are
checked for ownership and atomic retention. Valid large idle Tick envelopes
exercise 64-bit plan epochs without billions of Steps.

Every `*.bin` and `*.tsv` is canonical raw evidence. `*.states.tsv` has no header:
each row records Tick, full owner SHA/base64, full query-world SHA/base64, complete
State, pending target, retained plan and immutable scene digest. `*.events.bin`
records full query Save, every body definition and pose, enclosures, Step result,
support ray and exact actor/floor overlaps. Compare file shape and **all bytes**
across CoreCLR/NativeAOT/CoreCLR repeat; do not compare JSON timing/PID fields.

The main `resume` case creates two independent suffix directories:

| Directory | Snapshot phase | Expected suffix |
|---|---|---|
| `pending/` | Tick 0, pending +90 target of duration 128 | 128 Steps to exact endpoint |
| `mid/` | Tick 64, active duration 192 plan | 128 remaining Steps to exact endpoint |

Each has `pending.bin`, `states.tsv`, `events.bin`, `final.bin`, `producer.json`.
The main also compares local replay state/results/all raw bytes. A consumer writes
`states.tsv`, `events.bin`, `final.bin`, `consumer.json` in its fresh output root.
It requires a different real PID, receipt/input SHA agreement, exactly 128 Ticks,
full state/query/events/final bytes equal to the producer, and final SHA agreement.
Run both suffixes under each Runtime in four separate consumer processes.

`report.json` contains status/mode/selectedCase, process/runtime/architecture,
contract, checks, failed cases, named refusals and consumer input SHA. JSON alone
contains PID, clock and allocation metadata. Partial failed raw files remain on
disk; a failed case is never promoted or repaired by rewriting expectations.
