# SoftStep physics (`Engine.Physics.SoftStep`)

A rigid-body world for falling and stacked boxes and spheres: float32 with the same bits on every machine (the rules of
[the ECS fast path](ecs-fast.md#determinism-contract)), a Box2D v3-style soft step (4 substeps, one solve and one relax
each), multi-point contacts that are kept from tick to tick, and its own Save. One thread. It is **opt-in and sits
beside the current solver** (`RigidDynamicsWorld` / `MutableRigidSession` in Engine.Physics, used by the `physics-*`
and `scene-*` templates), which is unchanged and stays the default.

In the SDK it is referenced by games of the `js-ecs-fast` template (`build/ecs-fast.props`); other templates do not
reference it. It is not connected to the ECS, the fast path or a renderer: your code reads poses and draws them.

## Minimal example: drop a box and read its position

```csharp
using Engine.Physics.SoftStep;

// A world with a floor plane (id 1) at y = 0.
var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) },
    [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

// A 0.5 m box of 2 kg (id 10), 3 m above the floor.
world.AddBody(SoftBodyDefinition.Box(10, new(0.25f, 0.25f, 0.25f), 2f, SoftMaterial.Default),
    SoftBodyState.At(new(0f, 3f, 0f)));

for (int tick = 0; tick < 128; tick++) world.Step();      // 2 seconds at 64 Hz
SoftPose pose = world.GetPose(10);                         // pose.Position.Y is about 0.25: on the floor
Console.WriteLine($"box at ({pose.Position.X}, {pose.Position.Y}, {pose.Position.Z})");

byte[] save = world.Save();                                // PHYSOFT1
SoftWorld again = SoftWorld.Load(save);                    // continues bit for bit
```

To draw it in a `js-ecs-fast` game, copy poses after each `Step` into float columns of a fast-path table (or your own
arrays) and draw that table with `FastRenderBridge`; position and orientation (`SoftQuaternion`) map to the bridge's
pose columns.

## Building a world

- `new SoftWorld(SoftWorldSettings?, IReadOnlyList<SoftPlane>?)`. Settings are saved; defaults: 64 Hz (`TickRate`),
  4 substeps, contact 45 Hz with damping ratio 10, push-out at most 3 m/s, slop 0.005 m, speculative distance 0.02 m,
  restitution threshold 1 m/s, speed limits 100 m/s and 0.25π × 256 rad/s, world half size 16,384 m.
- Planes: `SoftPlane(id, unit normal, offset, material)` — static and infinite.
- Bodies: `SoftBodyDefinition.Box(id, halfExtents, mass, material)`, `.Sphere(id, radius, mass, material)`,
  `.StaticBox(id, halfExtents, material)`, with `SoftBodyState(position, rotation, linearVelocity, angularVelocity)` or
  `SoftBodyState.At(position)`. Ids are non-zero and shared by bodies and planes. Box half extents 0.005–100 m, sphere
  radius 0.01–100 m, mass 0.001–1e6 kg.
- Materials: `SoftMaterial(friction, restitution, rollingResistance = 0)`; pairs combine friction with √(a·b),
  restitution and rolling resistance with max. Rolling resistance acts only in pairs with a sphere.
  `SoftMaterial.Default` is friction 0.6, restitution 0.
- Overlapping bodies are not rejected: from the next `Step` they are pushed apart at most `MaxPushOutSpeed` (about
  0.047 m per tick at 3 m/s), so a deep overlap stays visible for a few ticks.

## Step and queries

- `Step()` advances one tick and returns `SoftStepStatistics` (also `LastStatistics`): pairs, contact points, clamps,
  carried penetration, time per phase. Statistics are not saved.
- Between ticks: `AddBody`, `RemoveBody`, `ApplyLinearImpulse`, `ApplyImpulseAtPoint`, `ApplyForce(force, torque)` (the
  next tick only).
- Reading: `GetPose(id)`, `GetVelocity(id)`, `BodyIds()`, `CopyPoses(positions, rotations)`,
  `CopyVelocities(linear, angular)`, `Tick`, `BodyCount`, `Describe()` (JSON).
- A tick that produced a non-finite value is rejected with `SOFT_INTERNAL_NONFINITE`; the previous state, tick and
  statistics stay.

## Save

`world.Save()` writes magic `PHYSOFT1`, the SHA-256 of the contract `engine.physics.softstep/v1 s2 float32 2026-12-18`,
all settings, the tick, planes, bodies (with pending forces) and the remembered contacts, floats bit for bit.
`SoftWorld.Load(bytes)` continues bit for bit. Saves of the current solver (`PHYDYN01`) stop with `SOFT_SAVE_OLD_SOLVER`;
other rejections: `SOFT_SAVE_MAGIC`, `SOFT_SAVE_CONTRACT`, `SOFT_SAVE_TRUNCATED`, `SOFT_SAVE_INVALID`.

## SoftStep or the current solver

| | SoftStep | Current solver (`RigidDynamicsWorld`) |
| --- | --- | --- |
| Numbers | float32, same bits across machines, runtimes and SIMD paths | Q32.32 integers |
| Contacts | multi-point manifolds (up to 4) kept between ticks, soft step | deepest point per pair, rebuilt within the tick |
| Shapes | box, sphere, static box, static plane | the shapes, controllers and other features of the `physics-*` templates |
| Save | `PHYSOFT1` | `PHYDYN01` (each rejects the other) |
| Speed (measured) | 3,000 boxes on a floor: about 14 ms per tick (NativeAOT, one thread) | the same scene: about 1.2 s per tick |

Use SoftStep for many falling or stacked boxes and spheres where the current solver is too slow or unstable, and when
the game needs float32 cross-machine determinism. Keep the current solver for character controllers, ragdolls, the
existing templates and their saves.

Not supported: joints, capsules, convex hulls, meshes, CCD, sleeping and islands, controllers, several threads, a
connection to the ECS or `MutableRigidSession`. A shape other than box or sphere stops with
`SOFT_SOLVER_UNSUPPORTED_SHAPE`; the others have no API.

## Diagnostics (`SoftPhysicsException.Code`)

`SOFT_BODY_ID_ZERO`, `SOFT_BODY_DUPLICATE`, `SOFT_BODY_UNKNOWN`, `SOFT_BODY_STATIC` (impulse on a static body),
`SOFT_SOLVER_UNSUPPORTED_SHAPE`, `SOFT_SHAPE_RANGE`, `SOFT_MASS_RANGE`, `SOFT_MATERIAL_RANGE` (friction 0–10,
restitution 0–1, rolling resistance 0–1), `SOFT_ROTATION_NOT_UNIT`, `SOFT_POSITION_RANGE`, `SOFT_VELOCITY_RANGE`,
`SOFT_STATIC_VELOCITY`, `SOFT_INPUT_NOT_FINITE`, `SOFT_PLANE_NORMAL_NOT_UNIT`, `SOFT_SETTINGS_RANGE`,
`SOFT_INTERNAL_NONFINITE`, and the Save codes above.
