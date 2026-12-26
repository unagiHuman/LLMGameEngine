# SoftStep physics (`Engine.Physics.SoftStep`)

A rigid-body world for falling and stacked boxes and spheres: float32 with the same bits on every machine (the rules of
[the ECS fast path](ecs-fast.md#determinism-contract)), a Box2D v3-style soft step (4 substeps, one solve and one relax
each), multi-point contacts that are kept from tick to tick, islands and sleep, and its own Save. One thread. It is **opt-in and sits
beside the current solver** (`RigidDynamicsWorld` / `MutableRigidSession` in Engine.Physics, used by the `physics-*`
and `scene-*` templates), which is unchanged and stays the default.

In the SDK it is referenced by games of the `js-ecs-fast` template (`build/ecs-fast.props`); other templates do not
reference it. Use it directly (`SoftWorld`: your code reads poses and draws them) or behind the ECS with
`SoftRigidSession` (`Engine.Physics.SoftStep.Session`, [below](#softrigidsession-softstep-behind-the-ecs)): bodies are
`EcsWorld` entities with the same binding and pose components as `MutableRigidSession`, so `EcsRenderBridge` draws them.
For many bodies on [the ECS fast path](ecs-fast.md), `SoftFastSession` (`Engine.Physics.SoftStep.Fast`,
[below](#softfastsession-softstep-as-a-system-of-a-fastworld)) makes each body a row of a `FastWorld` table and runs
the physics as one system of that world, with no allocation per tick.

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
  4 substeps, contact 45 Hz with damping ratio 10, push-out at most 3 m/s, slop 0.005 m, speculative distance 0.005 m (S7; was 0.02 m),
  restitution threshold 1 m/s, speed limits 100 m/s and 0.25π × 256 rad/s, world half size 16,384 m.
- Planes: `SoftPlane(id, unit normal, offset, material)` — static and infinite.
- Bodies: `SoftBodyDefinition.Box(id, halfExtents, mass, material)`, `.Sphere(id, radius, mass, material)`,
  `.StaticBox(id, halfExtents, material)`, with `SoftBodyState(position, rotation, linearVelocity, angularVelocity)` or
  `SoftBodyState.At(position)`. Ids are non-zero and shared by bodies and planes. Box half extents 0.005–100 m, sphere
  radius 0.01–100 m, mass 0.001–1e6 kg.
- Materials: `SoftMaterial(friction, restitution, rollingResistance = 0)`; pairs combine friction with √(a·b),
  restitution and rolling resistance with max. Rolling resistance acts only in pairs with a sphere; it brakes
  rolling and (J24c) spinning in place, so a ball comes to rest and sleeps. The default 0 lets balls roll on forever
  (there is no default damping; `ScaleVelocities` damps explicitly).
  `SoftMaterial.Default` is friction 0.6, restitution 0.
- Overlapping bodies are not rejected: from the next `Step` they are pushed apart at most `MaxPushOutSpeed` (about
  0.047 m per tick at 3 m/s), so a deep overlap stays visible for a few ticks.

## Step and queries

- `Step()` advances one tick and returns `SoftStepStatistics` (also `LastStatistics`): pairs, contact points, clamps,
  carried penetration, time per phase. Statistics are not saved.
- Between ticks: `AddBody`, `RemoveBody`, `ApplyLinearImpulse`, `ApplyImpulseAtPoint`, `ApplyForce(force, torque)` (the
  next tick only), `SetVelocity(id, SoftVelocity)`, `WakeBody(id)`. `CheckBody(definition, state)` runs the checks of
  `AddBody` without adding. `Fork()` copies the world.
- Reading: `GetPose(id)`, `GetVelocity(id)`, `BodyIds()`, `CopyPoses(positions, rotations)`,
  `CopyVelocities(linear, angular)`, `Tick`, `BodyCount`, `Describe()` (JSON).
- A tick that produced a non-finite value is rejected with `SOFT_INTERNAL_NONFINITE`; the previous state, tick and
  statistics stay.

## Islands and sleep

Bodies touching each other (through contact points) form an island; static bodies and planes do not join islands. An
island sleeps when all its bodies have stayed below `SleepSpeed` (0.01 m/s, and the same speed at the body's corner for
turning) for `SleepTime` (0.5 s = 32 ticks): their velocities become zero and they cost almost nothing (3,000 sleeping
boxes: about 0.002 ms per tick). Sleeping bodies stay in the broad phase and keep their contacts.

An island wakes, all at once, when an awake body touches it, when your code calls `ApplyLinearImpulse`,
`ApplyImpulseAtPoint`, `ApplyForce`, `SetVelocity` or `WakeBody` on one of its bodies, when a body touching it is
removed, or when a static body overlapping it is added or removed. Reading: `GetSleepState(id)` (`Asleep`, `Island` =
the smallest body id of the island, `QuietTicks`), `CopySleepFlags(span)`, `AwakeBodyCount`; the statistics count
awake bodies, woken and slept islands. `SleepEnabled = false` turns it off: the result is then the same, bit for bit,
as without islands.

## Save

`world.Save()` writes magic `PHYSOFT1`, the SHA-256 of the contract `engine.physics.softstep/v1 s6 float32 2026-12-20`,
all settings, the tick, planes, bodies (with pending forces and sleep state) and the remembered contacts, floats bit
for bit. S6 solves contacts in another order and uses a broad-phase margin (`AabbMargin`) of 0.02 m by default (was
0.1 m), so the results differ from earlier builds. Saves of the previous contract (s4, the same bytes) stop with
`SOFT_SAVE_CONTRACT`; `SoftWorld.Load(bytes, SoftLoadOptions.ContinueOlderContract)` loads them and continues with this
build's solver (not bit for bit with the build that wrote them), and `world.LoadedContract` names the contract the save
was written under. Older contracts (s2, s3) always stop.
A world that uses collision filters, sensors or cylinders (below) writes `PHYSOFT2` instead (the plane records end with
the filter group, mask and sensor flag, the body records also with the cylinder's side count); every other world keeps the `PHYSOFT1` bytes. A world with convex polyhedra (J24c) writes `PHYSOFT3`: also a table of the shapes (vertices and faces as given) and each body's shape number; loading rebuilds and checks each shape. `PHYSOFT3` has a contract of its own (`SoftSave.ConvexContractId`): earlier builds let convex polyhedra fall through boxes, so their `PHYSOFT3` saves stop with `SOFT_SAVE_CONTRACT` unless `ContinueOlderContract` is given. Since J24d (piles of convex polyhedra and cylinders fall asleep) a world with a cylinder writes that contract too, and saves of the earlier contracts of such worlds stop the same way. A world with a static mesh (J24d) writes `PHYSOFT4` (the `PHYSOFT3` layout and then a table of the meshes, each with its shape's input), under the same contract. `SoftWorld.Load(bytes)` reads all four
and continues bit for bit. Saves of the current solver (`PHYDYN01`) stop with `SOFT_SAVE_OLD_SOLVER`;
other rejections: `SOFT_SAVE_MAGIC`, `SOFT_SAVE_CONTRACT`, `SOFT_SAVE_TRUNCATED`, `SOFT_SAVE_INVALID`.

## SoftStep or the current solver

| | SoftStep | Current solver (`RigidDynamicsWorld`) |
| --- | --- | --- |
| Numbers | float32, same bits across machines, runtimes and SIMD paths | Q32.32 integers |
| Contacts | multi-point manifolds (up to 4) kept between ticks, soft step | deepest point per pair, rebuilt within the tick |
| Shapes | box, sphere, cylinder (J24b: a prism of 3..32 sides along local Y), convex polyhedron (J24c: 4..64 vertices), static box, static plane, static triangle mesh and height field (J24d) | the shapes, controllers and other features of the `physics-*` templates |
| Sleep | islands sleep after 0.5 s below 0.01 m/s | — |
| Save | `PHYSOFT1` | `PHYDYN01` (each rejects the other) |
| Speed (measured) | 3,000 boxes on a floor: about 14 ms per tick (NativeAOT, one thread) | the same scene: about 1.2 s per tick |

Use SoftStep for many falling or stacked boxes and spheres where the current solver is too slow or unstable, and when
the game needs float32 cross-machine determinism. Keep the current solver for character controllers, ragdolls, the
existing templates and their saves.

Collision filters and sensors (J24b, the SoftWorld entry): `SoftBodyDefinition.FilterGroup` / `FilterMask` (default 1 /
all bits; a pair collides when `(groupA & maskB) != 0 && (groupB & maskA) != 0`, tested in the broad phase) and `IsSensor`
(the pair touches while the shapes overlap — `CopyTouchingPairs` — but is never solved and joins no island), the same on
`SoftPlane`, and `SetCollision(id, group, mask, sensor)` between ticks.

Kinematic bodies (J24, the SoftWorld entry): `SoftBodyDefinition.IsKinematic` — moved only by `SetVelocity` / `SetPose`; pushes dynamic
bodies. It makes no pairs with static bodies, other kinematic bodies or planes, and that includes sensors: a kinematic
body that crosses a static or kinematic sensor, or a sensor plane, is not in `CopyTouchingPairs`. To detect one, make the
sensor a dynamic body (`IsSensor = true`, not `IsStatic` or `IsKinematic`) and, before each `Step`, put it back with
`SetPose` and `SetVelocity(id, default)` (gravity moves it otherwise). Dynamic bodies touch every kind of sensor.

Cylinders (J24b): `SoftBodyDefinition.Cylinder(id, radiusTop, radiusBottom, height, segments, mass, material)` — a convex prism
of `segments` sides along local Y (a frustum when the radii differ), the body position at the middle of the height; ring
vertex k at (r sin(2πk/N), ±h/2, r cos(2πk/N)). Pairs with boxes, spheres, planes and cylinders; rays hit them.

Convex polyhedra (J24c): `SoftConvexShape.Create(vertices, faces)` (faces: vertex index lists, counter-clockwise seen
from outside) checks the input and stops with `SOFT_CONVEX_VERTEX_COUNT` (4..64), `SOFT_CONVEX_FACE_COUNT` (4..124),
`SOFT_CONVEX_FACE`, `SOFT_CONVEX_NOT_CLOSED`, `SOFT_CONVEX_WINDING`, `SOFT_CONVEX_NOT_PLANAR`, `SOFT_CONVEX_NOT_CONVEX`,
`SOFT_CONVEX_DEGENERATE` or `SOFT_SHAPE_RANGE`; it merges coplanar faces and computes the volume, centre of mass and full
inertia tensor of the uniform solid. `SoftBodyDefinition.ConvexHull(id, shape, mass, material)`: the body position is the
centre of mass (`shape.CenterOfMass` in the input frame), the rotation that of the input frame. One shape may serve any
number of bodies. Pairs with every shape; rays hit them.

Static triangle meshes and height fields (J24d): `SoftMeshShape.CreateTrimesh(vertices, indices)` and
`SoftMeshShape.CreateHeightfield(heights, sizeX, sizeY, elementSize)` (point (x, y) at (x·size, y·size, heights[x·sizeY + y])
in the mesh frame, the surface facing +z; each cell split into (x,y)(x+1,y)(x,y+1) and (x+1,y+1)(x,y+1)(x+1,y)), placed with
`new SoftMesh(id, shape, position, rotation, material)` and `world.AddMesh` / `RemoveMesh` (static only: move one by
removing it and adding it again). They stop with `SOFT_MESH_VERTEX_COUNT` (3..262,144 vertices; 2..4,096 points per side),
`SOFT_MESH_TRIANGLE_COUNT` (1..262,144 triangles per mesh, 1,048,576 per world), `SOFT_MESH_COUNT` (1,024 meshes),
`SOFT_MESH_INDEX`, `SOFT_MESH_DEGENERATE`, `SOFT_SHAPE_RANGE` (±100,000 m, element size 0.005..100 m) or
`SOFT_INPUT_NOT_FINITE`; a world with a mesh has no body or plane id from 0xF0000000 up (`SOFT_BODY_ID_RESERVED`). The
largest mesh takes about 0.12 s and 50–75 MB to build and 0.26 s to add. A triangle of a triangle mesh is a 0.1 m slab on
the side away from the body (both sides hit); a height field's triangle is a column down to 1 m below its lowest point.
Every shape pairs with them; a body sliding over a flat or concave join of two triangles does not catch on it (only
convex and outer edges push along the edge). `CopyTouchingPairs` gives one pair per mesh; a ray hits each mesh once
(the nearest triangle; a height field from above only).

Joints (J24d): `new SoftJoint(id, kind, bodyA, bodyB)` with `SoftJointKind.Point` (`AnchorA` / `AnchorB` in the bodies'
frames meet), `Hinge` (also `AxisA` / `AxisB` kept parallel; `MotorEnabled`, `MotorSpeed` = (ωA − ωB)·axis, `MotorMaxForce`),
`Distance` (the centres of mass stay `Distance` apart) and `Lock` (also B's rotation = A's × `Relative`); `MaxForce`
(per row, default 1e6), `CollideConnected` (default true), `Enabled`. `world.AddJoint` / `SetJoint` / `RemoveJoint`,
`GetJointForce(id)` (the rows' forces in the last tick). Joints are soft rows solved inside the substeps on one worker
in id order (the result does not depend on the worker count), join the bodies' islands, and go with a removed body.
At most 65,536 joints per world (4,096 awake joints take about 5–8 ms per tick on one worker). Stops: `SOFT_JOINT_ID`,
`SOFT_JOINT_DUPLICATE`, `SOFT_JOINT_UNKNOWN`, `SOFT_JOINT_KIND`, `SOFT_JOINT_BODY`, `SOFT_JOINT_RANGE`, `SOFT_JOINT_CHANGE`,
`SOFT_JOINT_COUNT`. A world with joints saves as `PHYSOFT5` (a joint table with the warm-start impulses after the
`PHYSOFT4` layout); other worlds keep their bytes. `ConeTwist` is a point joint
whose axes may lean apart by `SwingLimit` and turn about each other by `TwistLimit` (radians; 0 = held, π = free). No hinge
angle limits, distance limits, or springs.

Several shapes in one body: `SoftBodyDefinition.Shapes(id, SoftCompoundShape.Create(parts), mass, material)`, each
`SoftCompoundPart(shape, halfExtents, offset, rotation)` a box, sphere, cylinder or convex polyhedron with its own material class
and sensor flag (1..1,024 of them; body ids stay below 0x40000000). The body position is the centre of mass; the inertia is that of the box around
all shapes. Worlds with either save as `PHYSOFT6`.

Not supported: hinge limits, capsules, dynamic meshes, CCD, controllers, several threads; through `SoftRigidSession` also cylinders, kinematic
bodies, triggers and collision filters. A shape other than box or sphere stops with `SOFT_SOLVER_UNSUPPORTED_SHAPE`; through
`SoftRigidSession` each stops with its own `SOFT_SOLVER_UNSUPPORTED_<feature>` code (below).

## SoftRigidSession: SoftStep behind the ECS

`Engine.Physics.SoftStep.Session.SoftRigidSession` keeps an `EcsWorld` and a `SoftWorld` in step, with the method names
of `MutableRigidSession`. Each body is a root entity carrying your gameplay components plus the physics binding
(`EcsPhysicsSession.BindingComponentId`, collider id) and the pose mirror (`EcsPhysicsSession.PoseComponentId`,
Q32.32 position, orientation and velocity) that the session writes after every tick. `StepChanges().Ecs` goes straight
to `EcsRenderBridge.Apply` with `EcsRenderPose.Physics`.

```csharp
using Engine.Contracts;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation;

// Physics: a floor plane (id 1) at y = 0. ECS: the binding and pose components are added by the session.
var session = new SoftRigidSession(new SoftWorldSettings(), [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

// One 0.5 m box of 1 kg, 2 m above the floor: an entity (gameplay components only) and its body.
var crate = EntityId.Parse("c0000000-0000-4000-8000-000000000001");
uint id = session.AllocateColliderIds(1)[0];   // the smallest free id: 2
session.QueueCreateBody(new EcsEntityDefinition(crate, "crate", []),
    SoftBodyDefinition.Box(id, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 2f, 0f)));

// Step until it sleeps; StepChanges().Ecs is what EcsRenderBridge.Apply takes.
do session.StepChanges(); while (session.AwakeBodyCount > 0);   // asleep at tick 72
SoftPose pose = session.GetPose(crate);                          // y = 0.2494
SoftBodySleep sleep = session.SleepStates[0];                    // collider 2, Asleep = true
SoftRigidSession again = SoftRigidSession.Load(session.Save());  // SOFTSES1: continues bit for bit
```

- Commands are queued and applied at the start of the next `Step` / `StepChanges`, in queue order: `QueueCreateBody`,
  `QueueCreateBodies`, `QueueCreate` (an entity without body), `QueueDestroy`, `QueueDestroyBodies`, `QueueAdd`,
  `QueueSet`, `QueueRemove`, `QueueSetVelocity`, `QueueImpulse`. Creations are checked when queued (values, id unique
  among bodies, planes and queued creations). `AllocateColliderIds(n)` returns the smallest free ids: ids of
  destroyed bodies are reused, smallest first.
- A tick is all or nothing: both worlds are copied, the commands, the physics tick, the pose mirror and the ECS step
  run on the copies, which are kept only when everything succeeded. The binding and pose components are written by the
  session only (`SOFT_SESSION_PROTECTED_COMPONENT`); ECS systems may not write them or change structure.
- Reading: `Tick`, `Entities`, `Query`, `Get`, `GetComponent`, `TryGetHandle`, `PhysicsBindings`, `SleepStates`,
  `AwakeBodyCount`, `GetColliderId`, `GetPose`, `GetVelocity`, `World` and `Physics` (copies), `LastPhysicsStatistics`.
- The old author types convert: `QueueCreateBody(entity, BodyTopologyAddition)` and
  `QueueCreateBodies(IEnumerable<MutableRigidBodyCreation>)` take dynamic and static boxes and spheres (Q32.32 values
  become the nearest float; angular momentum becomes angular velocity), `SoftAuthoring.ToSoft(RigidPlane)` planes.
  Everything else stops at the call, with the session unchanged: `SOFT_SOLVER_UNSUPPORTED_CAPSULE`, `_CONVEX_HULL`,
  `_COMPOUND`, `_MESH`, `_JOINT` (`QueueCreateJoint`), `_KINEMATIC` (`SetKinematicTargets`, kinematic bodies), `_CCD`
  (`Continuous`), `_TRIGGER`, `_COLLISION_FILTER`. There is no fallback to the current solver.
- `Save()` (no queued commands, else `SOFT_SESSION_PENDING`) writes `SOFTSES1`, the contract hash, the ECS save and the
  SoftStep save; `SoftRigidSession.Load(bytes)` checks that every binding names a body.

## SoftFastSession: SoftStep as a system of a FastWorld

`Engine.Physics.SoftStep.Fast.SoftFastSession` connects SoftStep to [the ECS fast path](ecs-fast.md). Each body is a
row of one table; the physics is the system `softstep` of that world (declared after your systems). It writes the
row's pose and velocity columns every tick, so `FastRenderBridge` draws the bodies like any other rows and
`Previous()` gives the pose of the tick before. Your systems read those columns and may write force columns; other
commands are queued.

```csharp
using Engine.Js.Ecs.Fast;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Fast;
using Engine.Simulation.Fast;

var b = new FastWorldBuilder();
var t = b.Table("box", 4096);                              // capacity = the most bodies at once
var body = SoftFastBodies.Declare(t);                      // soft.body, soft.px.. soft.qw, soft.vx.. soft.wz (forces: true adds soft.fx/fy/fz)
var look = t.Int("look");                                  // your own columns, systems, other tables
var session = SoftFastSession.Create(b, body, new SoftWorldSettings(),
    [new SoftPlane(1_000_000, SoftVector3.UnitY, 0f, SoftMaterial.Default)], threads: 6);

session.QueueCreateBody(SoftBodyDefinition.Box(1, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default),
    SoftBodyState.At(new(0f, 3f, 0f))).Set(look, 2);       // the row is made at the next Step, with look = 2
for (int k = 0; k < 128; k++) session.Step();              // 2 s at 64 Hz
FastEntity e = session.EntityOf(1);
float y = session.World.Get(e, body.PositionY);            // about 0.25: on the floor
var bridge = new FastRenderBridge(session.World, [new FastRenderKind(1, "box", t.Handle, new FastRenderPose(body.PositionX, body.PositionY, body.PositionZ)
    { OrientationX = body.RotationX, OrientationY = body.RotationY, OrientationZ = body.RotationZ, OrientationW = body.RotationW })]);
```

The `js-ecs-fast` template has the whole loop in `Boxes.cs` (the product's `--boxes`: 600 boxes, 6 threads).

- One tick (`Step`): the commands in queue order (`QueueCreateBody`, `QueueDestroy`, `QueueSetVelocity`,
  `QueueImpulse`, `QueueWake`), the forces of the rows whose force column is not zero (row order, `ApplyForce` for this tick
  only), the physics tick (with `Scheduler` workers if set), then the rows: destroyed bodies lose their row, created
  bodies get one (their game values from `SoftFastCreation.Set`). Rows are made and removed only by the session; a
  game system may not write `soft.body` or the pose and velocity columns (`SOFT_FAST_COLUMN_OWNED`), and a row that the
  game destroys itself stops the next `Step` with `SOFT_FAST_ROWS`. Between ticks, `World.Set` on your own columns is
  fine.
- A tick is all or nothing: when a game system or the physics fails, the fast world, the physics world, the tick and
  the queue stay as they were (the same commands can be stepped again, or `ClearPending()`). Codes:
  `SOFT_FAST_TABLE_FULL` (more bodies than the table's capacity), `SOFT_VELOCITY_RANGE` and the other `SOFT_*` codes
  of the physics, `ECS_FAST_SYSTEM_FAILED` for your systems.
- The same bits on every fast-ECS thread count and physics worker count, CoreCLR and NativeAOT; the physics is the same
  as `SoftRigidSession` and `SoftWorld` given the same commands.
- `Save()` (no queued commands) writes `SOFTFST1`, the contract hash, the fast world's save (`ECSFAST1`) and the
  physics save; `Load(bytes)` into a session built from the same declaration continues with the same bits, and checks
  everything (declaration, tick, one row per body) before it changes anything.
- Allocation: none per tick once the physics arrays have grown to the largest contact count (the first seconds of a
  growing pile; the physics keeps them), and 1 to 2 KB per tick with physics workers (`JobScheduler`, 6 to 12 threads).
- Reading: `Tick`, `BodyCount`, `AwakeBodyCount`, `PendingCount`, `EntityOf(colliderId)`, `GetColliderId`,
  `GetPose`, `GetVelocity` (the same values as the row's columns), `GetSleepState`, `World`, `Physics` (the live world:
  read only), `LastPhysicsStatistics`, `LastTimings` (copy, commands, physics, fast step, columns, rows).
- `AllocateColliderIds(n)` returns the smallest ids not used by a body, a plane or a queued creation (the rule of
  `SoftRigidSession`). Static bodies (`SoftBodyDefinition.StaticBox`) get a row like dynamic ones; velocity, impulse and
  wake commands on them stop with `SOFT_BODY_STATIC`.
- Compared with `SoftRigidSession`: gameplay data are columns and other tables of the same `FastWorld` (no components
  added or removed at run time), there is no conversion of the old author types (`BodyTopologyAddition`,
  `MutableRigidBodyCreation`, `RigidPlane`), and joints, meshes, kinematic bodies and the other unsupported features
  have no entry point at all.

## Diagnostics (`SoftPhysicsException.Code`)

`SOFT_BODY_ID_ZERO`, `SOFT_BODY_DUPLICATE`, `SOFT_BODY_UNKNOWN`, `SOFT_BODY_STATIC` (impulse on a static body),
`SOFT_SOLVER_UNSUPPORTED_SHAPE`, `SOFT_SHAPE_RANGE`, `SOFT_MASS_RANGE`, `SOFT_MATERIAL_RANGE` (friction 0–10,
restitution 0–1, rolling resistance 0–1), `SOFT_ROTATION_NOT_UNIT`, `SOFT_POSITION_RANGE`, `SOFT_VELOCITY_RANGE`,
`SOFT_STATIC_VELOCITY`, `SOFT_INPUT_NOT_FINITE`, `SOFT_PLANE_NORMAL_NOT_UNIT`, `SOFT_SETTINGS_RANGE`,
`SOFT_INTERNAL_NONFINITE`, and the Save codes above. `SoftRigidSession` adds the `SOFT_SOLVER_UNSUPPORTED_*` codes
above, `SOFT_SESSION_PROTECTED_COMPONENT`, `SOFT_SESSION_NOT_BODY`, `SOFT_SESSION_DESTROY_TWICE`,
`SOFT_SESSION_PENDING`, `SOFT_SESSION_PENDING_COUNT`, `SOFT_SESSION_SYSTEM_STRUCTURE`, `SOFT_SESSION_REENTRANT`,
`SOFT_SESSION_BINDINGS` and `SOFT_SESSION_SAVE_MAGIC`. `SoftFastSession` adds `SOFT_FAST_COLUMN_OWNED`,
`SOFT_FAST_COLUMN_TABLE`, `SOFT_FAST_COLUMN_RANGE`, `SOFT_FAST_CREATE_VALUE`, `SOFT_FAST_ENTITY`, `SOFT_FAST_ROWS` and
`SOFT_FAST_TABLE_FULL`.
