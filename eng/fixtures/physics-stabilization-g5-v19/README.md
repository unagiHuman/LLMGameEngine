# G5 numeric v2 — explicit stabilization v19 preparation

This is a separate, unapplied and uncompiled numeric harness. It preserves the old failed G5 run and every old compiled G5 input and scope byte. It does not claim numerical success, formal acceptance, old/new result identity, improved performance, general Alpha, or the original 12-scenario G5 certificate. Root owns production mode/math integration, the final source-derived CID freeze, private Build/run, and later acceptance. This folder is the only authored scope.

The project is `tests/Engine.Physics.Stabilization.G5.Probe/Engine.Physics.Stabilization.G5.Probe.csproj`. Its AssemblyName and RootNamespace are `Engine.Physics.Stabilization.G5.Probe`. Explicit internal C# namespaces remain `Engine.Physics.G5.Probe`, so the reused Oracles, Performance and Raw sources retain their complete original bytes. Engine public APIs remain in `Engine.Physics`.

## Only fixture changes

| Authority | Creation mode |
| --- | --- |
| R free Sphere/Box/Capsule World | Original constructor, default stabilization false |
| R gravity support Ball pair and Box World | Original fixture, then `WithStabilizationV19()` |
| D16 Capsule controller | Original World/settings, `DynamicCapsuleControllerWorld.CreateStabilized()` |
| J18 Joint Capsule controller | Original World/settings, `JointCapsuleControllerWorld.CreateStabilized()` |
| Y17 finite Box carry | Original constructor and mode |

Body shapes, dimensions, mass, initial pose/velocity, gravity, friction, Skin, Plane/Actor/sensor, Joint definitions, filters, targets and inputs are unchanged. Only the three explicit opt-in API uses in `Fixtures.cs` change. All mutation, pending-input, full Save/Load/canonicality, atomic failure, raw serialization and oracle code is retained. No witness is fabricated or failure made expected success.

The new Profile/Contract identify this v2 opt-in harness. Program's ExecutionContract retains the complete old composite and appends `RigidDynamicsWorld.StabilizationV19ContractId`. The fixed scope-manifest SHA changes the existing checkpoint fingerprint: the Raw source retains `G5NUM001` and version 1 verbatim, and its full manifest fingerprint rejects the old scope's checkpoints. Raw frame formats and complete event/state/snapshot ownership remain unchanged.

## Fixed scope and immutable budgets

Windows x64, one calling thread, seeds `1, 0x13579BDF, 0x2468ACE1, 0xC0FFEE01`. R/Y run 8192 outer Ticks; R free authority stops at its real Tick4096 while its support World continues. D16/J18 run4096. Inputs remain first X=S/32, then the absolute pre-Step Tick modulo128 selects ±S/128. Existing independent BigInteger position/momentum/closed free energy, Sphere/Plane/Actor geometry, Ball anchor, quaternion and full Yaw sampler oracles are unmodified.

All original quality limits and final warm/quiet/sleep/trigger witnesses are preserved. Contact penetration is S/2048; Joint anchor/axis S/1024 and limit S/512. The fixture remains Ball-only, with Hinge/limit/Motor and broader phase coverage unmeasured. External prescribed-kinematic and stabilization work, pure kernel cost, long Session/ECS/Game/SDK/GPU and general Alpha remain explicit gaps. The original 12 scenarios/four-hour/200-GiB proposal is retained as a separate, unexecuted proposal.

The formal helper remains serial CoreCLR main → NativeAOT main → CoreCLR repeat. Each main has16 lane/seed runs and48 checkpoints. Formal actual consumers use **only accepted CoreCLR main**:48 checkpoints × CoreCLR/NativeAOT =96 distinct new PIDs, each128 suffix Ticks. The other two producers' full raw sets, checkpoint/expected/local suffix bytes and receipts bind to CoreCLR main; this does not claim actual resumes from NativeAOT or repeat parent producers. Total completed formal reports remain99. Every raw state/event/snapshot and full saved continuation is compared, with actual OS launch PID/runtime and canonical parent receipt/hash bindings.

The public Step performance gate is unchanged: first128 producer Ticks excluded only from warm statistics, nearest-rank p99 and max ≤15.625ms, mean allocation ≤65536 bytes, max allocation ≤131072 bytes, and Gen2=0. All actual samples are retained, without outlier removal. Queue/getter/oracle/Save/raw IO is outside the Step sample and remains in process elapsed accounting. Producer wall limit7200 seconds, storage20GiB, authority16MiB and frame1MiB remain unchanged. Numeric budget verification remains separate from environment qualification; unavailable/active competing process environment can suppress qualified performance without turning a numeric pass into failure. The G5 certificate stays false.

## Separate helper and codec inspection

`eng/verify-physics-stabilization-g5.ps1` is forked from the existing actual `verify-physics-g5-numeric.ps1`. Its SourceRoot/output/scope/draft arguments remain mandatory absolute paths; there was no old default manifest. Canonical new metadata resides in `eng/fixtures/physics-stabilization-g5-v19`. Its reviewed ledger still has exactly eight inputs: this README, scope, six compiled Probe files. Tests resolve directly from SourceRoot; metadata resolves beside the canonical ledger. Source/lock/product/full-raw guards, process/runtime receipts, private offline builds,99 reports/96 consumer gates, environment qualification and performance aggregation remain authoritative.

The new helper explicitly parses `PHYSTB19` version19 with the old @44 length/@48 nested layout and demands its immediate `PHYPAT13` child. D16/J18 authorities are `DYNSTB19`/`JNTSTB19` version19 with unchanged owner offsets and `PHYSTB19` nested World. R index0 requires original `PHYSHAP2`; R index1 requires `PHYSTB19`. Y17 retains `YAWCTL17`/`PHYSHAP2` and query Tick0. The existing depth8 and all length/version/hash/no-tail/clock guards are retained. This explicit adaptation accepts the new fixed mode rather than weakening the old parser into an arbitrary-envelope search.

## Preparation and remaining work

Preparation receipts check exact Oracles/Performance/Raw bytes,17 unchanged deep scope sections, the three allowed fixture replacements, source-derived identity changes, exact inverse old compiled/helper bytes, syntax and unchanged old inputs/failed reports. They are syntax/static evidence only. No semantic compilation, Build, numeric run, Git operation, actual source edit or result claim is produced here.

Root must finish and freeze the actual v19 mode/CIDs and validate the helper's fixed expected ExecutionContract against that source before invocation; this draft uses reviewed World-mode declaration text rather than runtime-adopted hashes. Then fresh opt-in smoke, fixed full numerical runs, serial formal matrix and a later clean reproduction must each retain failed prefixes. Old `g5-f1` remains failed (one Core producer,12 failures, no formal consumer). Short diagnostic success cannot replace any unchanged terminal witness or full acceptance condition.
