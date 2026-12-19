# ECS fast path (`Engine.Simulation.Fast`)

For tens of thousands to hundreds of thousands of entities stepped every tick, deterministically, on several threads.
It sits beside the current ECS (`EcsWorld`, Q32.32, template `js-ecs`); neither references the other, and the current
ECS, its API and its Save are unchanged. Template: `js-ecs-fast` (C# moves the entities, the page draws one
`InstancedMesh`).

```powershell
& "$sdk/new-game.ps1" -Template js-ecs-fast -Name MySwarm -OutputDirectory C:\games\my-swarm
& "$sdk/dev-game.ps1" start -Project C:\games\my-swarm        # page saves reload; a C# change needs dev-game.ps1 update
& "$sdk/check-game.ps1" -Project C:\games\my-swarm -Gpu
& "$sdk/build-game.ps1" -Project C:\games\my-swarm -Runtime NativeAOT
```

Measured on the J12 flock (each boid looks at its 8 nearest neighbours; Windows x64, 12 logical cores): 100,000 boids
take 12.5 ms per tick on 6 threads and 8.0 ms on 12; 64 Hz holds up to about 120,000 boids on 6 threads. 0 bytes are
allocated per tick in the steady state.

## Shape

```text
FastWorldBuilder.Table(name, capacity) → FastTableBuilder.Float(name[, initial]) / Float(name, min, max, initial) / Int(name[, initial])
FastWorldBuilder.System(name, table, IFastSystem, reads, writes, chunkRows = 1024)
FastWorldBuilder.Build(threads = 1, logCapacity = 65536) → FastWorld
FastWorld.Step() / Create(table) / Destroy(entity) / Set(entity, column, value) / Get / Current(column) / Previous(column)
          Count / Capacity / RowOf / EntityAt / IsLive / Save() / Load(bytes) / Describe() / LastStatistics
IFastSystem.Prepare(in FastSystemContext)  once per tick, one thread (e.g. a grid of all rows)
IFastSystem.Run(in FastChunk)              per chunk of rows, on any thread: read any row, write only its own rows
IFastSystem.Finish(in FastSystemContext)   once per tick, one thread (combine per-chunk values in chunk order)
```

- **Table**: rows of entities that all have the same columns. A column is `float` (float32) or `int` (int32), stored
  as a contiguous array. Rows stay packed: destroying an entity moves the last row into the hole. The capacity is
  yours (`Table(name, capacity)`); there is no small engine limit (the .NET array size and half of the memory the
  process may use, `ECS_FAST_CAPACITY_MEMORY`). At most 64 columns per table.
- **Entity**: `FastEntity(Table, Slot, Generation)`. The slot stays while the entity lives; a stale entity stops with
  `ECS_FAST_ENTITY`.
- **System**: declares its table, the columns it reads (any table) and writes (its own table only), and the chunk size.
  Only one system writes a column. A system may write no column: its `Prepare` builds per-tick scratch (a grid of
  several tables) that later systems read through the shared object. Give it a large `chunkRows` so `Run` is called once.

Minimal example (the template's `Swarm.cs` is the same shape):

```csharp
using Engine.Simulation.Fast;

var b = new FastWorldBuilder();
var bee = b.Table("bee", 10_000);
var px = bee.Float("px"); var vx = bee.Float("vx");
b.System("move", bee.Handle, new Move(px, vx), reads: [px, vx], writes: [px]);
using var world = b.Build(threads: 4);
for (int i = 0; i < 10_000; i++) { var e = world.Create(bee.Handle); world.Set(e, vx, (i % 7) - 3f); }
for (int tick = 0; tick < 64; tick++) world.Step();
float x0 = world.Current(px)[0];                       // the same bits with threads: 1

sealed class Move(FastColumn<float> px, FastColumn<float> vx) : IFastSystem
{
    public void Run(in FastChunk c)                    // each chunk, any thread: its own rows
    {
        var x = c.Read(px); var v = c.Read(vx); var ox = c.Write(px);
        for (int r = 0; r < c.Count; r++) { int i = c.Start + r; ox[r] = x[i] + v[i] / 64f; }
    }
}
```

## Threads and a tick

`Step()` runs the systems in declaration order, then commits; a tick is all or nothing.

1. `Prepare` (one thread) can read every row of the table.
2. `Run` per chunk. Chunk i owns rows [i × chunkRows, …); the chunk size does not depend on the thread count. Reads see
   the state before this system: the tick's start, plus columns earlier systems wrote this tick. Reading a column the
   system itself writes gives the tick-start value for every row (Jacobi style).
3. After the chunks: a non-finite value in a written float column rejects the tick; ranged columns
   (`Float(name, min, max, initial)`) are clamped and counted (`LastStatistics.Clamped`).
4. `Finish` (one thread) combines per-chunk values in chunk order.
5. Commit: written columns swap with their work copy (`Previous()` is the last tick), then destroys and creates (in
   system, chunk and request order; creates over capacity are dropped and counted, `CreatesDropped`).

`Create` / `Destroy` / `Set` between ticks (inside `Step` they stop with `ECS_FAST_IN_STEP`). `Set` changes both the
current and previous value (a teleport, not interpolated). Each world owns its worker threads (`threads` 1..256).
Fields of a system object are per-tick scratch: what decides the next tick belongs in columns (only columns are saved).

## Determinism contract

Contract `engine.simulation.fast/v1 float32 2026-12-18` (`FastWorld.ContractId`). The same declarations, inputs and
Save give the same bits on CoreCLR and NativeAOT (x64), on any thread count, and across Save → Load. ARM64 has not been
checked. The rules are those of SoftStep (float32 across machines):

- No `Math` / `MathF`: square root, sin and cos come from `Engine.Numerics.Deterministic.SoftMath`.
- No FMA or estimates, no `Vector<T>` / `Vector256` / System.Numerics vectors, no `double` / `decimal` / `Half`.
- No `Dictionary` / `HashSet` / `GetHashCode`, `Parallel` / `Task` / `ThreadPool`, clocks or `Random` in the simulation.
- Sums in a fixed order (per chunk in `Run`, chunk order in `Finish`).

The engine checks its own code with these rules before compiling (`SOFT_NUMERIC_RULE`). For game code the check is
**opt-in**: put `<EngineNumericRules>true</EngineNumericRules>` in a `<PropertyGroup>` of the game's `.csproj`, and every
C# file of the game is checked (comments and strings are ignored). The template's `Program.cs` and `Swarm.cs` pass it.

Converting to and from the current ECS's Q32.32: `FastQ32.ToFloat(raw)` / `FastQ32.FromFloat(value)`.

## Save

`world.Save()` → bytes; `world.Load(bytes)` checks everything first and replaces the state, or rejects and changes
nothing. Magic `ECSFAST1`, the contract id, the SHA-256 of the declarations (tables, columns, initial values, ranges,
systems, reads, writes, chunk sizes), the tick, every table's slots, free slots and the live rows of every column, bit
for bit. Not saved: thread count, statistics, the structural log, `Previous()` (after `Load` it equals `Current()`).

## Drawing: `FastRenderBridge` (Engine.Js.Ecs.Fast)

```csharp
var bridge = new FastRenderBridge(world, [new FastRenderKind(0, "bee", bee.Handle, new FastRenderPose(px, py, pz))]);
// JsGameOptions: Setup = ctx => { bridge.Rebuild(); ctx.ExposeEcs(bridge); }
//                Step = ctx => { world.Step(); bridge.Snapshot(); }     // tick thread (see "Overlapping the step")
//                AfterStep = ctx => bridge.Sync()
//                BeforeFrame = (ctx, alpha) => bridge.Write(alpha)
// (Without overlap: Tick = ctx => { world.Step(); bridge.Sync(); } and no Snapshot.)
```

```js
const mesh = ecs.define(0, {instanced: true, geometry, material});   // js/engine/ecs.js, EcsBridge
scene.add(mesh);                                                      // each frame: ecs.update()
```

- One kind draws one table: row i is instance i (one `InstancedMesh`, one draw). `FastRenderPose` names the position
  columns, and optionally orientation (x, y, z, w) and scale columns.
- `Sync()` turns the world's structural log into page events; when it fell behind the log or after `Load`, it rebuilds.
- `Write(alpha)` interpolates `Previous()` → `Current()` and writes three.js `Matrix4.compose` matrices into shared
  memory (position linear, orientation short-arc nlerp, scale linear). No allocation.
- The shared layout is that of `EcsRenderBridge`, so the page uses the same `EcsBridge` (`js/engine/ecs.js`). The bridge
  never writes the world; page requests come out with `TakeRequests` at a tick boundary.

### Overlapping the step with the frames (`JsGameOptions.Step`)

With only `Tick`, JsGame runs the tick and the frame (page, drawing, present) one after the other on the main thread.
When the two together take longer than a display refresh (16.7 ms), the present waits for several frames at once and a
frame now and then takes about 50 ms, although the average stays near 60 fps. `Step` runs the step on a tick thread of
its own while the main thread draws and presents:

```csharp
JsGame.Run(args, new JsGameOptions
{
    TicksPerSecond = 64,
    Setup = ctx => { bridge.Rebuild(); ctx.ExposeEcs(bridge); },
    Tick = ctx => { /* main thread, at the tick boundary: TakeRequests, world.Set */ },
    Step = ctx => { world.Step(); bridge.Snapshot(); },          // tick thread
    AfterStep = ctx => bridge.Sync(),                            // main thread, when the tick is due
    BeforeFrame = (ctx, alpha) => bridge.Write(alpha),          // reads the snapshot, not the world
    StepWorkerAllocatedBytes = () => world.WorkerAllocatedBytes, // --stats: the worker threads' bytes
});
```

- Order per tick: `Tick` (main) → `Step` (tick thread) → `AfterStep` (main). In live play the next tick's `Tick` and
  `Step` start right after `AfterStep`, so the step runs one tick ahead, during the frames before its tick. `--capture`
  and `--self-test` run the three at once (same order and pictures as `Tick` alone). The first tick runs at once.
- `bridge.Snapshot()` copies the drawn columns (pose and attributes, `Previous()` and `Current()`) right after the step.
  From the first call on, `Write` reads only snapshots and never the world, with the same bits as reading the world.
  `Sync()` makes the latest snapshot the one `Write` reads. Memory: `SnapshotBytes` (two sets; the fish school with
  100,000 fish: about 18 MB), allocated once.
- `bridge.WriteThreads = 4` (default 1) splits `Write`'s rows into chunks of 4096 over that many threads (the calling
  thread included); the bits do not change. With 100,000 fish `Write` took about 5 ms on the main thread, and a main
  thread busy that long before each present made the frames uneven again; count these threads with the step's threads
  against the machine's. `ECS_BRIDGE_WRITE_THREADS` outside 1..64.
- Between `Tick` and `AfterStep` the main thread does not touch the world (`world.InStep` is true while it steps;
  `Create` / `Destroy` / `Set` then stop with `ECS_FAST_IN_STEP`, and `Write` without snapshots with
  `ECS_BRIDGE_IN_STEP`). Put world changes in `Tick` or `AfterStep`.
- Latency: the picture at a given time is the same as without overlap; page requests enter one tick (1/64 s) later.
  Determinism does not change: input still enters at a tick boundary, with its tick number.
- Late ticks: as before, every due tick runs (a second one in the same frame is waited for), and after more than 250 ms
  behind the clock jumps to now.
- A step that throws stops the game at the next tick boundary, as an exception in `Tick` does.
- `--stats` adds `tickOverlap`, `tickWaitMs` (how long the main thread waited for a step), `beforeFrameMs` and
  `presentCallMs`; `tickAllocatedBytes` then counts per thread: the main-thread hooks, the tick thread and
  `StepWorkerAllocatedBytes` (the page allocates on the main thread at the same time, so a process-wide count would not
  be the tick's).

### Instance attributes (per-row values for the shader)

```csharp
var kind = new FastRenderKind(0, "fish", fish.Handle, pose)
{
    Attributes = [new FastRenderAttribute("swim", [phase, speed, turn, variant],
        [FastInterpolation.Cyclic(1f), FastInterpolation.Linear, FastInterpolation.Linear, FastInterpolation.Current])],
};
```

```js
const mesh = ecs.define(0, {instanced: true, geometry, material, attributes: ['swim']});
// the vertex shader reads `attribute vec4 swim;` (one value per instance)
```

- 1 to 4 float columns of the kind's table become one `InstancedBufferAttribute` (vec1..vec4) of the geometry. At most 8
  per kind; names are GLSL names that three.js does not use itself.
- `Write(alpha)` interpolates each component as declared: `Linear`, `Cyclic(period)` (the shorter way round, result in
  [0, period): phases, angles) or `Current` (ids, variants). No allocation. `ecs.update()` uploads the live rows.
- Not saved (the columns are). After `Load` or a rejected tick the first frame is not interpolated, as for the matrices.

### Typed requests (floats from the page)

```csharp
var bridge = new FastRenderBridge(world, kinds, [new FastRequest("pointer", "ifff") { Min = -1000, Max = 1000 }]);
var taken = new List<FastRequestValue>(64);          // reuse: no allocation once it has room
// Tick: taken.Clear(); bridge.TakeRequests(world.Tick, taken);
//       foreach (var r in taken) { int mode = r.Int(0); float x = r.Float(1); ... }   then world.Set(...); world.Step();
```

```js
ecs.request('pointer', 1, x, y, z);   // one value per type letter: i = int32, f = float32
```

- A float travels as its float32 bits (`Math.fround` on the page): record `FastRequestValue` (or
  `FastRequestValue.FromBits`) and a replay gives the same bits. Requests enter at the tick boundary where they are
  taken; a value the page sends mid-frame enters the next tick.
- The page stops a non-finite value or one outside [`Min`, `Max`] at `ecs.request`. `TakeRequests` checks again: it
  leaves such a request out, counts it (`RejectedRequests`), takes the rest, then throws
  `ECS_BRIDGE_REQUEST_NOT_FINITE` / `ECS_BRIDGE_REQUEST_RANGE`.
- Requests are not saved. A value that must last (a pointer that stays where it is) belongs in a column the host sets
  between ticks (`world.Set`), so Save holds it. The old form `(name, int count)` and the `int[]` `TakeRequests` stay.

`JsGame --stats out.json` adds `tickMs` (median, p95, p99, max, mean), `ticksPerSecond` (target, measured) and
`tickAllocatedBytes` (managed bytes of the whole process while `Tick` ran, total and per tick) when the game has a
`Tick`.

## Diagnostics (`FastWorldException.Code`)

| Code | When |
| --- | --- |
| `ECS_FAST_NAME` | empty, too long (65+), bad characters or duplicate names |
| `ECS_FAST_CAPACITY`, `_CAPACITY_MEMORY` | capacity below 1 or over the array limit; a table over half the usable memory |
| `ECS_FAST_COLUMN_COUNT` | more than 64 columns in a table |
| `ECS_FAST_INPUT_NOT_FINITE`, `_INPUT_RANGE` | an author value (initial, `Set`, `FastQ32.FromFloat`) is not finite / out of range |
| `ECS_FAST_TABLE_UNKNOWN`, `_COLUMN_UNKNOWN`, `_COLUMN_KIND`, `_COLUMN_TABLE` | unknown table or column, float/int mix-up, another table's column |
| `ECS_FAST_WRITE_TABLE`, `_WRITE_CONFLICT` | writing another table's column; two systems write one column |
| `ECS_FAST_SYSTEM_NULL`, `_CHUNK_ROWS`, `_THREADS`, `_LOG`, `_BUILT` | bad system, chunk size, thread count (1..256), log size, builder reused |
| `ECS_FAST_UNDECLARED_READ`, `_UNDECLARED_WRITE` | a system touched a column it did not declare (the tick is rejected) |
| `ECS_FAST_ENTITY`, `_ROW`, `_TABLE_FULL`, `_IN_STEP` | dead entity, no such row, `Create` on a full table, changing the world inside `Step` |
| `ECS_FAST_INTERNAL_NONFINITE`, `_SYSTEM_FAILED` | the tick was rejected (non-finite written value with table/column/row; a system threw) |
| `ECS_FAST_SAVE_MAGIC`, `_CONTRACT`, `_DEFINITION`, `_CORRUPT`, `_NONFINITE`, `_RANGE`, `_SIZE` | `Load` rejected (nothing changed); Save too large |
| `ECS_BRIDGE_SYNC` | `Write` after the world changed rows without `Sync` (with snapshots: the snapshot and `Sync` saw different rows) |
| `ECS_BRIDGE_WRITE_THREADS` | `WriteThreads` outside 1..64 |
| `ECS_BRIDGE_IN_STEP` | `Write` without snapshots while another thread runs `Step`, or `Snapshot()` inside `Step` (overlap: `Snapshot()` right after `world.Step()`, `Sync()` in `AfterStep`) |
| `ECS_BRIDGE_ATTRIBUTE_NAME`, `_TABLE`, `_SIZE`, `_COUNT`, `_PERIOD` | instance attribute: bad or three.js name, another table's column, 0 or 5+ columns or interpolations not one per column, more than 8, `Cyclic` period not positive finite |
| `ECS_BRIDGE_REQUEST_ARGS`, `_RANGE`, `_NOT_FINITE`, `_TYPE`, `_FORM`, `_OVERRUN` | typed request: bad type letters (i/f, at most 8), bad declared range or a float outside it, a non-finite float, `Int`/`Float` on the other letter, a value count unlike the declaration, too many requests in one tick |

After a rejected tick the tick number, columns, entities and Save bytes stay as before. `FastWorld.Describe()` returns
JSON: tables (rows, capacity, columns, writing system), systems (reads, writes, chunk size), tick, threads, contract,
declaration fingerprint and the last tick's statistics.

## Limits (not supported)

- Adding or removing columns at run time, moving an entity to another table (tables are fixed at `Build`).
- Two systems writing one column in sequence (use another column), queries, sorting, typed cross-table references
  (store an entity as two int columns).
- One look per kind (split tables for different looks; per-row values go to instance attributes). `Prepare` is
  single-threaded. Worker threads are per world.
- Not connected to `EcsWorld`; ARM64 not checked. SoftStep physics runs as a system of a `FastWorld` with
  `SoftFastSession` ([SoftStep physics](softstep.md#softfastsession-softstep-as-a-system-of-a-fastworld)).
