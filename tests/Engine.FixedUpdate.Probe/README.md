# Engine fixed updates

`Engine.Core.Timing.FixedStepLoop` is the engine-owned scheduling entry point. The host reports its monotonic timestamp once per frame; the engine invokes fixed updates at 50 Hz by default.

```csharp
using Engine.Core.Timing;

var loop = new FixedStepLoop();
// In the host's frame handler:
loop.Advance(System.Diagnostics.Stopwatch.GetTimestamp(), world.FixedTicksPerSecond,
    () => world.Step());
// Render the final accepted state once here.
```

The callback must advance one simulation Tick using the world's fixed timestep. Return `false` from a `Func<bool>` callback to stop a batch normally. Use `Pause`, `Resume`, or `Reset` when starting a new host epoch; wall-clock credit is not saved state. Existing explicit 64 Hz worlds require a loop constructed with their saved rate. See [the contract](../../spec/engine-fixed-update-v1.md).

Run this focused managed CPU integration probe with `dotnet run --project tests/Engine.FixedUpdate.Probe -c Release -- --output <fresh-directory>`. It checks actual GameSession/Browser/Rice integration, save/replay, fixed input edges and old 64 Hz compatibility. It compiles Windows host and the Browser C ABI without opening native windows. The clock's independent integer arithmetic, callback failures and Development atomic batches are covered by `Engine.Development.Probe --fixed-step-only --output <fresh-directory>`.

The cloud verification driver freezes sources in a new private directory and builds/runs serially using SDK 10.0.401 and the existing offline package cache. It deliberately does not update dependency versions or repository lock files. Windows UI, GPU and browser-wasm runtime acceptance require their target environments.

For a fresh cloud run, set `FIXED_UPDATE_ROOT` and `FIXED_UPDATE_RAW` to unused directories, then run `python3 tests/Engine.FixedUpdate.Probe/verify.py freeze`. Run `integration`, `development`, `rice`, `console`, `lab`, `gameplay`, or `native` one at a time with the same environment variables. The native command publishes the Linux shared library; pass that `.so` and a fresh report path to `verify-native.py` to exercise its C ABI. Sandbox MSBuild TaskHost restrictions may require the same offline publish command to run with local IPC allowed; this does not establish browser-wasm support.

The [recorded results](results.json) and [validation notes](../../plans/engine-fixed-update-progress.md) retain the first failed assertion and environment failures separately from the final checks. This verifies update control and compatibility, not sustained 20 ms performance.
