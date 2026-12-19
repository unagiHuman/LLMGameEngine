# Fast edit and delivery

## Deliver

1. Review visuals in the development session only. Leave the product build until the visuals are ready.
2. Close the development window and run `-Deliver` once.
3. Check the first line of `summary.txt`. Return to development if performance falls short.

~~~powershell
$sdk = (Get-Content ./sdk-path.txt -Raw).Trim()
& "$sdk/release-game.ps1" -Project . -Deliver deliverables
~~~

Relative project and output paths use the current PowerShell location, including after `Set-Location`. In this example, `deliverables` is inside the current game directory.

The command builds or reuses NativeAOT, stages a clean product, checks every file and launches the product once with `--stats`. The default is `-Stats 1` (30 seconds on view 1). Choose another view with `-Stats side`. The summary reports GPU frame time (mean and p95, or `n/a` when unavailable) and FPS from measured frames divided by elapsed seconds. See `stats.txt` for the raw output. A failed launch, missing Present or incomplete measurement stops replacement.

Use `-Stats 0` to replace timing with one short product capture. Use `-LaunchCheck` to include the capture alongside timing. The capture uses view 1 at the first `-CaptureSeconds` value (default 0). Specifying `-CheckView side` also enables this check. A matching fixed development image must agree byte for byte. If none exists, a successful capture suffices.

### Include development images

~~~powershell
& "$sdk/release-game.ps1" -Project . -Deliver deliverables -Views '1..3,side' -CaptureSeconds '4,15.5,4,11'
~~~

- Give one time for all views or one per expanded view in order. Use up to 256 distinct IDs. `-Frames` adds ticks after rounding seconds on the game's clock. Development images use the skeleton default of 64 Hz or a literal `CaptureTicksPerSecond` override in `GameRules.cs`. For a custom clock, set the rate explicitly, e.g. `-CaptureTicksPerSecond 60`. A launch check also verifies the observed tick.
- For a reusable 4-second shot at 60 Hz, start `dev-game.ps1` with `-FixedTick 0 -FixedView 1`. Run `update -SessionDirectory $session -Views 1 -CaptureTicks 240 -CaptureFormat Png -Capture <new-folder>`. Keep the image in place. Fixed sessions record the latest path by view, absolute tick and size under `.runs/dev-captures`. The source fingerprint must match. PPMs use the same PNG encoder as the product check. A changed image or a byte difference stops replacement. Recapture from tick zero with matching scene inputs, size and view.
- Delivery fills missing `images/view-<id>.png` files in the latest compatible fixed session. It advances that session by the requested ticks, grouping views at equal times. When no suitable session is available, it starts and stops a temporary one. A batch shares simulation and rendering history. On Windows x64 game-three, fixed sessions use a fresh CoreCLR host with AVX disabled in the child for parity. Real-time and `-ProductPacing` sessions keep normal CPU settings.
- `-Size` defaults to `1920x1080`. For independent product shots from tick zero, add `-ProductCaptures` with `-Views`. Only the requested views are captured unless you also request a launch check or skip timing.
- `-Zip` adds a local ZIP checked against the product files. `-FullCheck` enables standard validation, including declared captures and short stats. Use both for validated packaging or use `-OutputDirectory <new-directory>` for formal distribution. See the [replacement and verification rules](distribution-checklist.md).

## Build a Windows product
<!-- Search terms: build-game product; release-game; NativeAOT package; product folder; game products; SDK build CoreCLR; product verification -->

Use `build-game.ps1 -Project <game>` to compile a CoreCLR product against its pinned SDK. Use the product directory printed by the command for capture, input replay and performance measurements. For custom formal verification, pair `verify-game.ps1 -ReceiptOut <outside-product-path>` with `package-game.ps1 -FullValidationReceipt <path>`.

## Iterate on a scene
<!-- Search terms: dev-game iterate; one command capture; development loop; build capture sheet; 3x3 sheet; contact sheet; save edit capture; reload shader; dev-game present mode; dev start update; capture views -->

`dev-game.ps1 iterate` starts a Windows skeleton session if needed, applies the edit and captures views `1..9` by default. `-View 2` selects one view. `-Views '3,2'` selects views 3 and 2 in that order.

~~~powershell
& "$sdk/dev-game.ps1" iterate -Project $game -SessionDirectory $session -FixedTick 0 -Views '3,2'
~~~

For each requested tick, `iterate` prints one full-resolution PNG path per view in capture order, for example `View 3: C:\shots\tick-00000-view-3.png (changed 12345 px)`. The count includes every pixel whose RGB value differs from the previous `iterate` capture of that view and tick offset in the session. The line ends with `(unchanged)` for zero changes or `(first capture)` if there is no matching image of the same size.

- `-Sheet` adds a grid and a diff against the previous sheet with the same layout, views and ticks, as in `update -Sheet`.
- `-BeforeAfter` adds a 1:1 pair when pixels changed. The frame with the largest sum of absolute RGB differences supplies the most changed 384×384 area (smaller on small images), before on the left and after on the right.
- `-Crop '2:x,y,w,h'` adds a rectangle from view 2 in native pixels measured from the top left.
- `-Review` adds detailed per-view reviews. `-ReviewReference <folder>` includes reference comparisons. `-NoReview` skips reviews, the default for `iterate`.
- `-Json` returns the ordered `frames` array with view, tick, path and changedPixels (null for a first capture). `-BeforeAfter` also returns `nativeChange`.

Files go under `<session>.commands` unless you specify a new `-Capture` directory. A rejected edit leaves the accepted version running. After a failed start or a stop, `iterate` and `update` restart the recorded project at the same session path. Earlier captures remain available. The new host starts at the original fixed tick if one was set. `-FixedTick` and `-PresentMode Immediate` configure a new session.

Starting another interactive session for the same project with the same SDK stops the previous host. Other projects and temporary delivery sessions are independent. The supervisor shuts down its host if the session workspace or its `.commands` directory disappears for 15 seconds.

To run the steps separately, `start` waits for the host by default, `-NoWait` returns during startup, and `update` waits for readiness before applying edits and capturing.

~~~powershell
$game = 'C:/path/MyGame'
$sdk = [IO.Path]::GetFullPath((Get-Content "$game/sdk-path.txt" -Raw).Trim(), $game)
$session = 'C:/path/MyGame-dev-session' # new path outside game and SDK
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session
# Save an edit to GameRules.cs.
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Capture 'C:/path/edit-1.ppm'
& "$sdk/dev-game.ps1" status -SessionDirectory $session
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
# Create a product when needed:
& "$sdk/build-game.ps1" -Project $game
~~~

To apply saves automatically, add `-Watch` to `start`. The watcher debounces source saves, writes a new capture in `<session>.commands/watch-captures`, and records its JSON in `<session>.commands/response-watch-*.json`. Explicit `update` remains available. Inspect those result files for rejected edits.

An SDK administrator may put `dev-session-policy.json` containing exactly `{"inPlaceSwap":false}` at the SDK root. That session builds each changed game, stops the old process and starts a fresh one without transferring state before capture. With no policy file, in-place updates remain enabled. The session JSON reports `reloadPolicy`, `buildMs`, `startMs` and `captureCommandMs` (null when a phase did not run). This policy is SDK-local, not a game setting. For skeleton capture views, pass `-View name` to `update`; `SceneDraw.CaptureView` exposes the name to game drawing. Start with `-FixedTick 0` (or another nonnegative tick) to fix the simulation time.

For newly generated skeletons, `frameStats` in the update result reports the most recent up to 120 presenter intervals from the running session (`frames`, `meanMs`, `p95Ms`, and the selected `presentMode`). Older hosts may omit the mode or return null. For browser-surface use a new `.png` capture path. A session currently supports the existing template-specific scope and rejects unsupported hosts and skeleton shader authoring as described below. See the result and session log for failures; process-external effects are not rolled back.

### Window size and render resolution

Windows skeleton products accept `--width` and `--height`. The product and development session follow the client size when the window is resized, maximized or restored. Read the output pixels from `SceneDraw.Width` and `SceneDraw.Height`, and use `SceneDraw.Aspect` to build the camera projection. A game-three product started without a size, capture, replay or stats is per-monitor DPI aware: its window keeps its on-screen size on a scaled display (1920 × 1080 CSS pixels are 2400 × 1350 device pixels at 125 %) and the output follows `renderer.setSize × setPixelRatio` (see `threejs-differences.md`). Other skeleton games stay DPI unaware, where Windows stretches the window on a scaled display.

In a foreground GPU1 session, `{"command":"render-resolution","width":2560,"height":1440}` requests an output size independently of the client area. `capture-window` captures those output pixels. `resize` changes the client area and resumes following its size. `AuthorRenderScale` controls the internal size independently of the output.

Explicit requests start at 960×540. Vulkan image, framebuffer and surface limits and the remaining device memory or declared `DeviceBudget` determine their upper bounds. If Windows constrains the client area of a larger output, the window fits it without changing the captured pixel size. The host reports adoption and reset histories as `GAME_RENDER_RESIZE`. A rejected trial keeps the previous output active and reports `GAME_RENDER_RESIZE_REJECTED` for a window resize or returns the diagnostic to the session command.

Current SDKs keep a CoreCLR-only MSBuild process for skeleton development builds. The SDK verification target still runs for each candidate using the session's read-locks and receipt. For the exact supported generated project and SDK profile, the host may reuse a successful locked restore after locking the fixed tool and package files and rechecking the restore inputs and outputs; changes or unavailable proof fall back to ordinary restore. The first proof can take substantial time and holds read locks until the session ends. Older SDKs without the server keep their original build path. The server is stopped with the session and is not part of Release or NativeAOT game products.

Save game rules and `AuthorShaders` edits together and use one `update`. The session prepares the rules and changed shaders in parallel, then validates both on a trial frame before adopting them in the same process. Apply host policy and build-input edits separately. Read `setupDecision` and `setupReason` in the result.

- `affected` means the named change is reachable from `SetupScene`. The session runs Setup again at the current tick.
- `unknown` means the session could not establish independence. It also builds a new scene when the update compiles.
- `unaffected` means the C# edit is outside the observed Setup dependencies, or the update changed only shaders. The session can retain the scene when its construction inputs still match.

`setupSceneRan` records whether the adopter ran `SetupScene`. Use `update -RebuildScene -Capture <new-path>` to force a process replacement from the current checkpoint. A failed compile, checkpoint restore or renderer trial keeps the accepted generation active. Read `reason` and `diagnostic` for the failing input.

Read `setupPath` with `setupPathReason` to see how the session handled the edit.

- `retained` reuses the accepted scene registrations when the construction inputs match.
- `inPlace` applies a method-body delta to the running rules assembly, keeps its initialized static data, and runs `SetupScene` again.
- `newOwner` builds a fresh rules assembly, restores the checkpoint, and initializes the candidate's static data and scene. This includes changes to methods that can feed a static field write, such as `cached ??= Build()`. An unresolved dependency also requires a fresh owner. `setupPathReason` names the static field and the changed method or the unresolved dependency.

For a single fixed-tick capture, `dev-game.ps1 update -Capture shot.ppm` can preview edits to inline vertex and fragment strings in the standard Three host. The `shader-swap` path reuses the scene and returns a provisional image with `verification=checking`. Use `-WaitVerification` to capture only after the full rebuild. The next update waits for verification and reports the previous result on a follow-up capture. A match gives `matched`. A difference gives `replaced` and the rebuilt scene takes over. If verification fails, `rejected` restores the previous pipelines. An image already returned stays provisional. Check the host log for `GAME_DEV_SHADER_VERIFICATION`.

Ambiguous edits, incompatible bindings, external image or model inputs, batch captures and changes outside the literals take the `full` path. The full Three update builds a private logic assembly and repeats setup. Other combined updates use the same `setupPath` decisions as C#-only updates. The session applies any method-body delta after shader preparation, then validates the candidate scene and renderer together. If the trial fails, it restores the previous C# code before resuming the accepted scene. A trial can still have external side effects.

Use `start -FixedTick 0 -FixedView name` and then `update -View name -Capture <new-path>` to use the same view for adoption and capture. `captureTiming.reusedRetainedScene` identifies a fixed capture that used the accepted registrations at the same tick, dimensions and construction inputs. It still initializes History and runs the frame update before rendering. A capture at another view uses that view's scene construction.

Compare `hostTiming.csharpDependencies`, `csharpBuild`, `candidateCheckpoint` and `candidateSceneBuild` when a `newOwner` edit is slow. A scene with physics bindings or an active probe may need private scene construction even on a shader edit. For `-Views` captures, inspect `captureTiming` for the per-view scene and render costs. Setup analysis uses source member names to narrow the writable expressions it binds. It still follows the retained Setup call graph and checks candidate compilation and static state. Set `ENGINE_DEV_DEPENDENCY_TIMING=fast` before start to log the changed-method, Setup and static-state intervals. Use `full` for a comparison that binds all writable expressions. The development rules compiler accepts up to 512 inputs including generated adapter and policy files, within the 16 MiB total and 1 MiB per-file limits.

On restart, the Windows skeleton checks its SDK binding and reuses an eligible generated CoreCLR host when its build inputs match. The CLR can start during the final input scan. Rule compilation starts after that scan succeeds and can overlap the host's own JIT. Shader modules and the first frame still pass their normal checks. With warm caches, the R4 reference timings were roughly 7 seconds for the physics skeleton and 15 seconds for B-4 from `start` to first Present. An empty Cook cache adds Slang compilation. B-4 also spends several seconds in its author `SetupScene`. Register retained geometry in `SetupScene` and update changing values in `UpdateScene`.

The Windows x64 SDK export includes development-only ReadyToRun files when the fixed .NET SDK's Crossgen2 pack is installed locally. The SDK manifest includes their byte hashes. A matching generated development host can use these files, while author rules and shader modules are still JIT-compiled. Set `ENGINE_DEV_READYTORUN_DISABLE=1` before `start` to compare with the IL files, and read `jitMethods` and `jitMs` in `GAME_DEV_MANAGED_STARTUP`. The SDK export uses IL when the local pack is unavailable. The release build and the NativeAOT toolchain use the original SDK libraries.

Stop sessions using the caches before removing their directories. A subsequent start recreates needed entries. `dev-game.ps1 stop` closes the game and the session's MSBuild process. Each session initializes fresh game state. An explicitly prepared host can supply the process for one session.

### Prepare the next development host

For a generated Windows CoreCLR skeleton, run an ordinary session once with the
SDK and launch environment you plan to use. Stop it, then prepare one process
before the next start. Both the SDK's ReadyToRun development images and the IL
host support preparation. Set `ENGINE_DEV_READYTORUN_DISABLE=1` throughout the
sequence if you are comparing IL startup.

~~~powershell
& "$sdk/dev-game.ps1" prepare-host -Project $game
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $nextSession
# Cancel an idle prepared host
& "$sdk/dev-game.ps1" stop-prepared-host -Project $game
~~~

The prepared process belongs to the current Windows user and elevation, and the exact game and
SDK paths. By default it exits after 120 seconds if unused. Pass
`-PreparedHostLifetime` from 1 through 300 seconds to change the wait. Use the
same `ENGINE_DEV_PREWARM_DIRECTORY` override for prepare, start, and stop when
you need a separate endpoint for a trial. A prepared process starts with .NET
and warms Roslyn on synthetic code. `GAME_DEV_PREPARED_HOST_RESOURCES` reports
its CPU time, working set and private bytes once it is ready. The process opens
the game assembly and compiles the
actual rules only after one session has claimed it and rechecked its inputs. Each
session still initializes its own rules, static state, scene, window and GPU.

Preparing needs a verified cached host with matching runtime and compiler inputs.
Both preparation and start verify and lock the SDK. Start also checks the ReadyToRun
input hashes, the generated host product, and the current inputs before allowing
the game to load. SDK or host build input
changes, a missing or expired process and a concurrent claim fall back to
standard startup. A process that dies before attaching is recovered by starting
normally with rechecked inputs. Shader, source and first-frame failures retain
their normal diagnostics. Stop an attached host with the usual session `stop`.
The session log records `GAME_DEV_PREPARED_HOST_CLAIMED` with the process ID
after the supervisor receives the claim acknowledgement.
Use `ENGINE_DEV_PREPARED_HOST_DISABLE=1` for an ordinary start while a process
is waiting. A host with custom packages or startup hooks uses standard startup.

Set `ENGINE_DEV_PREPARED_HOST_AUTO=1` before your first `start` to prepare one
process after a successful `stop` or window close. Keep the same setting for
the next start. Automatic preparation is off by default and uses the same
120-second expiry as explicit preparation.

The time to prepare is separate from the next start-to-first-Present interval.
The warm restart targets are 5 seconds for the physics skeleton and 10 seconds
for the B-4 reference scene. Compare the `first-present` stage in `timing.tsv`
with the time you issued `start` to check your game.
An empty cache uses ordinary startup and includes Cook. For warm restart
comparisons keep the game, SDK, cache roots, fixed tick and view the same.
`ENGINE_DEV_HOST_JIT=pgo-quick` enables Quick JIT for loops with tiered PGO in
development. `quick` tests the same loop setting with PGO disabled. Omit the
variable for the runtime defaults used by the normal development path.

| Restart cache | Default folder | Absolute path override |
| --- | --- | --- |
| SDK verification | `.cache/dev-sdk-verification-v1/` in the game | `ENGINE_DEV_SDK_VERIFICATION_CACHE_DIRECTORY` |
| Generated host | `.cache/dev-host-v1/` in the game | `ENGINE_DEV_HOST_CACHE_DIRECTORY` |
| Static texels | `.cache/dev-data-texture-v1/` in the game | `ENGINE_DEV_DATA_TEXTURE_CACHE_DIRECTORY` |

A long update is not cut off while the host keeps working. A cold Cook of every material can take several minutes; the session log then shows `GAME_DEV_PROGRESS` lines. Progress is Cook and compile work, each tick a capture advances, and each stage of installing a combined update. `GAME_DEV_COMMAND_TIMEOUT` means the host showed none of this progress for 90 seconds (the outer client waits 300 seconds without any session log output). The host may still finish that command: the next command waits for it, discards its answer and logs `GAME_DEV_STALE_RESPONSE_DISCARDED`, so it is not rejected as `GAME_DEV_COMMAND_PENDING`. `GAME_DEV_COMMAND_STALLED` means the earlier command still shows no progress; run `stop`, then `start`.

The `.cache/` folder in the game holds all default development caches. Remove it only while no session uses the game.

SDK verification reuse requires matching paths, lengths, Windows file identities and timestamps, including change time. SDK files remain read-locked during the session. A mismatch or unavailable file-version data triggers full verification. Direct `--verify-binary-sdk` and release verification retain the full byte check. Customized MSBuild projects use the ordinary build. Startup static texel reuse requires a matching declaration, factory dependency hash and SDK. The session publishes new texels after successful startup and regenerates corrupt entries.

The game owns `.cache/dev-shader-cook-v1/<SDK manifest SHA-256>/` and `.cache/dev-pipeline/`. Stop all sessions using these directories before removing them. For isolated trials, set `ENGINE_DEV_COOK_CACHE_DIRECTORY` and `ENGINE_DEV_PIPELINE_CACHE_DIRECTORY` to absolute paths outside the SDK before `start`. The Cook limit is 256 MiB and 256 entries per module cache, with up to 32 MiB per entry and a per-file bound derived from the shader's declared budget. The compatibility Vulkan cache accepts up to eight entries of 64 MiB each. New entries beyond these limits may go uncached. These directories can be retained between launches and are separate from the graphics driver's own disk cache.

On startup the development material cooker may reuse a saved dependency
descriptor whose hash covers the generator versions, the current IR and Cook
options. The cooker verifies each product file and checks its material
validation receipt and the current request. A missing or damaged descriptor or
product takes the ordinary generation path.

Set `ENGINE_BUILD_TIMING=1` before `start`. In `<session>.commands/session.log`, look for `GAME_DEV_STARTUP_SHADER` and `GAME_DEV_STARTUP_COOK_STAGE` for compiler starts, disk hits and validation time. `GAME_DEV_MANAGED_STARTUP` shows process CPU, JIT and assembly counts, and `GAME_DEV_STARTUP_DATA_TEXTURE` reports startup texel hits and factory time. `GAME_DEV_STARTUP_CACHE` identifies rejected or unwritable Cook entries. `GAME_DEV_STARTUP_PIPELINE_CACHE` reports Vulkan bytes loaded or saved and the driver's rejection reason. A missing or damaged entry falls back to ordinary compilation or pipeline creation. Development Cook saves a validation receipt with a successfully validated material package and checks every cached file's bytes on load. Set `ENGINE_DEV_COOK_FULL_PACKAGE_VALIDATION=1` to repeat the material source and reflection checks on every disk hit. `GAME_DEV_TIMING` reports supervisor and input-validation intervals, and `GAME_DEV_STARTUP_SCENE` separates the author Setup, frame binding and physics work. `timing.tsv`, `renderer-timing.tsv` and `startup-gpu-timing.tsv` in the session control directory record the first Present, renderer preparation and initial Vulkan work. The draw intervals can overlap. Run the same game, SDK and fixed tick with warm and empty caches to compare them.

In newly generated skeletons, the `SKELETON_HOT_PROGRAM_BEGIN` / `END` region in `Program.cs` contains `SkeletonProgramPolicy.MapInput`; the `SKELETON_HOT_SHELL_BEGIN` / `END` region in `GameShell.cs` contains `SkeletonShellPolicy.Accumulate` and `Edges`. Editing these input policies uses a tier 2 candidate and the same Save/Load and first-frame trial as other logic. Normal products compile the same policy code. Everything outside these regions must still match the standard generated host, and older generated hosts retain their original restrictions. The markers must be unique; directives and lexical constructs that could escape their enclosing region are rejected.

## Measure development frame cost
<!-- Search terms: dev-game stats; product pacing; frame time; pause resume -->

Windows GPU1 skeleton sessions overlap up to two ordinary Forward frames. Captures, fixed-step stops, candidate adoption and checks that read GPU results still wait for completion. Use `stats 10` to measure the active session with its development checks, or `stats 10 -ProductPacing` to compare product rendering settings. Start with `-PresentMode Immediate` for a product comparison. The default FIFO mode follows display refresh and can pin a faster frame to about 16.67 ms on a 60 Hz display.

Both commands use the product's one-second warmup and report submission intervals (`meanMs`, `p95Ms`), intervals between consecutive producer GPU completions (`gpuIntervalMeanMs`, `gpuIntervalP95Ms`) and producer GPU duration (`gpuMeanMs`, `gpuP95Ms`). GPU values are null when timestamps are unavailable. Check `framePacing.fallbackReason` for restrictions. The ordinary command now returns pass timings in a separate `gpuProfile` frame. With an external GPU profiler active, ordinary `stats` keeps the synchronous diagnostic format (`measurement=synchronous-profile`).

```powershell
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session -PresentMode Immediate
& "$sdk/dev-game.ps1" stats 10 -ProductPacing -Views 1,3,6 -SessionDirectory $session -Json
```

Each view warms up for one second and samples for the requested duration. Supply up to eight distinct IDs from `ViewNames` and a total sample duration of at most 60 seconds. Omit `-Views` to sample the active view. Keep the window visible. Read `stats.meanMs`, `stats.p95Ms` and `stats.framePacing`, or `samples[].stats` for a batch. The command uses product submission and, on eligible Windows Forward graphs, the fused scale and UI pack. The development session resumes its ordinary rendering and nonfinite markers in the same process. For diagnostics of that path, use `stats` by itself.

The separate synchronous frame in `gpuProfile` returns per-pass and per-view GPU times in `gpuPasses` and `gpuViews`, draw timestamps in `detailTimestamps`, and shadow and color pipeline statistics where supported. Its synchronization and queries are outside the reported frame intervals. Compare matching views, render and window sizes, present mode and warmup. With the current view, `-ProductStatsLog <file>` compares a matching product `GAME_STATS` or `DISTRIBUTION_STATS` line and flags whether both mean and p95 are within 3%. The response also lists differences that can affect parity, including CoreCLR development code, iteration shaders, development pipeline layout and any single-frame fallback.

For a 1920×1080 comparison, size the development window's client area to 1920×1080 and use the same render settings in both runs. Run the Windows product with `--stats 10 --view 1 --width 1920 --height 1080 --gpu1 --present immediate`. Confirm `presentMode=IMMEDIATE` in `GAME_STATS` and `IMMEDIATE` in each development sample. Explicit mode selection requires support on the active device and surface. Record two alternating repetitions before judging the mean and p95. Run `release-game` when preparing delivery.

In two B-5 comparisons at 1920×1080 and IMMEDIATE on an RTX 4070 Laptop GPU, the mean after three combined updates was within 1.3% of the NativeAOT product across views 1, 3 and 6. The p95 comparison exceeded 3% on at least one repeat of each view. The largest difference was 7.2% at view 1.

Run `dev-game.ps1 pause -SessionDirectory $session` before measuring or capturing a separate product. A successful response confirms that the session drained its pending GPU frames. After the product exits, run `dev-game.ps1 resume -SessionDirectory $session` to continue in the same window.

## Custom product hosts

The Windows skeleton development session checks `Program.cs` and `GameShell.cs` against the supported host pair so it can transfer state and reload safely. The shader-type check also covers other C# files, including CLI helpers such as `ProductCli.cs`. The rejection names the file and, for that check, the matched source token. See `<session>.commands/session.log` if a background start fails.

To use a development session, generate a fresh game-skeleton with the pinned SDK. Confirm that its standard host starts. Move scene and game logic into `GameRules.cs` and move shader declarations into `AuthorShaders/MaterialModule.cs.txt` and `AuthorShaders/PostModule.cs.txt`. Express camera and capture options through the documented skeleton interfaces. Leave the supported host pair and its shader adapter in place.

To keep a custom host, use `build-game.ps1 -Project <game> -OutputDirectory <new-directory>` and run its product. Use the host's own capture, launch and restart options for iteration.

## Command output

`build-game.ps1` prints the product path, elapsed time and warnings. The full log is alongside the product directory. Use `-DetailedOutput` to also print it on success. `new-game.ps1` stores its generator log in the game's `.cache/new-game.log`.

By default, `dev-game.ps1 start` waits for readiness or reports the first startup failure. Use `-NoWait` to return after dispatch. Updates summarize the applied tier, diagnostics, capture, review and result file on success and rejection. `stats`, `pause` and `resume` each print one line. Pass `-Json` when parsing these commands in a script. `-Summary` is still accepted. The result file includes renderer initialization details. Timing fields are available on the result and under `hostTiming`, `captureTiming`, `inputTiming` and `sessionTiming`.

## Capture scene views and frames

Use the generated Windows skeleton host. Read `SceneDraw.CaptureView` in `SetupScene` or `UpdateScene` and choose a camera for each ID. Keep the standard host so the session can apply eligible edits in the running process.

~~~powershell
# A running development session, after saving a GLSL or C# edit
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Capture 'C:/path/edit-2' -Views '1..9'

# A built product, with the same view IDs
& "$product/MyGame.exe" --capture-views 'C:/path/product-views' '1..9' "$sdk/shaders" 'C:/path/product-run'

# Four consecutive ticks from two named cameras
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Capture 'C:/path/motion-1' -Views 'wide,near' -CaptureTicks '0..3'
& "$product/MyGame.exe" --capture-views 'C:/path/product-motion' 'wide,near' "$sdk/shaders" 'C:/path/product-motion-run' --capture-ticks '0..3'
~~~

Add `-Sheet` to a `-Views` update to get one PNG of all captured views: `update -SessionDirectory $session -Capture 'C:/path/edit-2' -Views '1..9' -Sheet [-SheetColumns 3] [-SheetTileWidth 480]` writes `edit-2-sheet.png` next to the directory. Each tile is the area-averaged reduction of that view's capture, labeled above the tile. `edit-2-sheet-diff.png` shows the per-pixel difference from the latest sheet with the same layout, views and ticks (gain 8). `-Crop '<view>:<x>,<y>,<width>,<height>'` saves that rectangle of the view at native resolution as `edit-2-crop-<view>.png`; without `-Views` use `-Crop '<x>,<y>,<width>,<height>'`.

Use a new directory for each capture. Views accept comma-separated IDs and increasing numeric ranges. Ticks accept increasing lists or ranges from 0 through 38,400 at 64 ticks per second. Defaults capture every requested view at tick 0. Each call captures at most 256 images, in view order at each requested tick. The completed `captures.tsv` lists the PPM filenames. Inspect the command result and receipt before using the images.

Product ticks start at launch. Session offsets start at the current tick, which can be selected at session start with `-FixedTick`. A positive offset advances the open session with empty input. Both hosts render intervening ticks on the same timeline, so History follows the order of views and ticks. Use the product for long sequences that exceed the development command timeout. The existing per-view product command starts an independent renderer and timeline for each image.

Use `-View name -Capture <new.ppm>` or `--capture-view` for the existing single-image workflows. For the foreground development protocol, send `{"command":"update","capture":"C:/path/edit-2","views":"1..9","captureTicks":"0..3"}`. Discover this workflow with `find-api.ps1 -Code scene-capture`.

## Evaluation and distribution launch options
<!-- Search terms: --view; --stats; --capture; --width; --height; setSize; resolution; window size; product launch options; product stats; fps-cap; present immediate; GAME_STATS; GPU completion interval; GPU frame time; gpuIntervalMeanMs; gpuIntervalP95Ms; gpuMeanMs; gpuP95Ms -->

Run the generated Windows skeleton executable directly. With automatic paths, the standard shaders are in `shaders` beside the EXE. Each launch creates a new directory under `runs` beside the product directory. The existing `<shaders> <new-output>` positionals can also precede the new options.

~~~powershell
& "$product/MyGame.exe" --view 1 --capture 5 --out 'C:/path/view1.png'
& "$product/MyGame.exe" --view 1 --capture 5 --frames 2 --out 'C:/path/view1-f2.ppm' --width 1024 --height 768
& "$product/MyGame.exe" --view 1 --stats 30 --width 1280 --height 720
~~~

| Requirement | Product and authoring contract |
| --- | --- |
| Named camera | Implement `ISkeletonProductOptions` on `GameRules` and declare `public IReadOnlyList<string> ViewNames => ["1", "2", "3"];`. In `SetupScene` or `UpdateScene`, use `SceneDraw.CaptureView` to select its camera. Names are case-sensitive. Use the same names with development `-View` and `-Views`. |
| Fixed steps | The host renders tick 0, then every tick through `round(seconds × 64) + frames`. It uses empty input and advances History each frame. It writes the final image as PNG or PPM by extension with the same RGB values. The path must be new. |
| Hide UI | The fixed capture suppresses the host HUD. Use `SceneDraw.IsCapturing` to bypass game-owned UI when describing a fixed capture. |
| Match pixels | Width 960–1920 and height 540–1080 are independent. The automatic launch defaults to 1920×1080. Output, depth, post, History, and relative-sized targets use the active extent. Absolute targets keep their dimensions. The product fixes the client size for this launch. Restart with new dimensions to resize. |
| Frame time | `--stats [seconds]` defaults to 30 seconds, with 1–120 accepted. After the first completed Present and at least one second of warmup, the host reports submission intervals as `meanMs` and `p95Ms`, along with the actual present mode and peak unfinished frames in `GAME_STATS`. `gpuIntervalMeanMs` and `gpuIntervalP95Ms` measure the time between successive producer GPU frame ends. `gpuMeanMs` and `gpuP95Ms` measure producer GPU frame time from start to end. The host reads timestamps after the existing fences complete and reports `n/a` for unavailable samples. GPU completion estimates rendering cadence before swapchain presentation and display scanout. All p95 fields use nearest rank. A configured HUD displays the running and final submission results. |

With `--stats`, `GAME_GC` covers the same submission window as `GAME_STATS`. It reports collection counts by generation, total GC pause time in milliseconds, managed bytes allocated across all threads, bytes per frame, the longest submission interval and the count strictly above twice the mean. A long interval alone does not establish that a GC occurred during it.

* `callbackBytes` includes everything called synchronously inside the Three animation callback, including calls to the renderer.
* `preparationBytes` covers the remaining window-thread work from scene construction through submission. `GAME_PREPARATION` splits it into `sceneBytes`, `applyBytes` and `submitBytes`. Draw plan, frame values, builder and instance packing counters are inclusive details. The draw plan includes the callback. Do not add these details to the totals.
* `otherBytes` is the remainder, including work on other threads. Byte counts are interval totals except for `bytesPerFrame`. Development `stats -ProductPacing -Json` includes the same allocation breakdown under `stats.cpu`.

The simulation ticks at 64 Hz. To author the capture for a 60 Hz scene clock, declare `public int CaptureTicksPerSecond => 60;` on the same options interface and derive animated scene time from your rule tick divided by `60.0` when `draw.IsCapturing` is true. The requested 5 seconds then selects tick 300, and `--frames 2` selects tick 302. The engine still runs each simulation step at 1/64 second. Clock rates from 1 through 64 are supported, with a total cap of 38,400 capture ticks.

### Seek captures
<!-- Search terms: capture seek; jump to capture time; CaptureSeekFrames; slow capture; seek(t); capture without drawing every frame -->

By default a capture draws and presents every tick from the start, so `--capture 22` at 60 Hz draws 1,320 frames. A scene whose image depends only on its clock (the `setAnimationLoop` time and the rule tick) can declare `public int CaptureSeekFrames => 1;` on `ISkeletonProductOptions`. The product `--capture`, `--capture-views` with ticks and the development `-CaptureTicks` then step the rules with empty input but skip the scene update and drawing, and draw only the last N frames up to each shot. The product prints `GAME_CAPTURE_SEEK view=… tick=… skippedTicks=… drawnFrames=…`; development `captureTiming` reports `seekFrames` and `skippedTicks`. Input replay always steps and draws every frame.

The skipped ticks do not run the animation callback or any GPU pass. Choose N from what the image reads from earlier frames:

* Clock-only pose, no History, ping-pong or callback state: `1`.
* A ping-pong or History pass that reads the frame k frames back: `k + 1`.
* An exponential blend with weight `a` on the previous result (feedback, trails, temporal smoothing): `ceil(ln(0.01) / ln(a))` frames to come within 1 % of the converged value, e.g. 44 for `a = 0.9`. The image is then close to, not byte-identical with, the image drawn every tick.
* Physics, particles stepped in the callback, or any state accumulated per drawn frame: keep `0`.

With `N > 1` the first drawn frame starts from the History state the host gives a fresh capture; compare one capture with `0` and with your `N` before relying on it.

`--capture <seconds>` uses an invariant numeric operand and requires `--out`. The two-argument `--capture <file>` keeps the offscreen PPM path when the operand is nonnumeric. Prefix a numeric filename with a directory component to use that form. The `--capture-views` command also prints review paths by default. Pass `--no-review` to skip that step. The original `captures.tsv` and capture pixels use the same format.

Closing the product window before the final requested shot exits with code 1 and `GAME_CAPTURE_INCOMPLETE`. Keep the window open until capture finishes. A partial batch can contain earlier shots, so retry with a new destination.

Product stats prefer Immediate and fall back to Fifo if the surface does not support it. Set `--present fifo|mailbox|immediate` to select an exact mode, `--fps-cap off|display|<Hz>` to control the cap, and `--gpu1` or `--gpu2` to select the existing presenter. HDR and authored shader products require GPU1. The usual window and capture default is Fifo with no extra cap. The authored DisplaySrgb `GameShell.AuthorRenderScale` can still reconstruct a smaller internal render into the selected output.

## Inspect a pixel
<!-- Search terms: dev-game inspect; inspect pixel; pixel source; object ID; world position; 画素; 描画元 -->

`dev-game.ps1 inspect -SessionDirectory $session -Pixel '480,270;500,300' [-View name]` returns one Windows game-three frame at the session tick. Each of 1–8 output coordinates (top left is 0,0) has a short summary and JSON. `-Json` returns JSON alone and `-Summary` returns text alone.

The last main raster ID identifies the object (name or type and scene index), material, shader and vertex count. Depth is in [0,1]. World coordinates come from inverse camera projection. The inclusive rectangle, pixel count and world bounds cover matching raster pixels across the object's instances. The result includes output and raster sizes and later fullscreen pass IDs. Missing IDs and unavailable positions are null. Transparent, UI and post contributions at the final pixel are unknown.

## Inspect captures
<!-- Search terms: capture-image; capture png; crop screenshot; zoom capture; image diff; frame difference; compare screenshots; screenshot review; compare with reference; color check; capture review -->

Development `update -Capture` and product `--capture-views` return review paths by default in a sibling directory ending in `.review`. The review includes `overview.png` and native-resolution `crop-*.png` files. `-NoReview` or `--no-review` skips review. For `iterate`, `-Review` enables it.

Use `capture-image.ps1 review` for an existing capture or add `-Review` to a development update for the detailed color and previous-frame difference report. `-ReviewReference <folder>` also enables the detailed report.

~~~powershell
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Views '1,3' -Capture 'C:/captures/edit-4' -ReviewReference 'C:/captures/reference-views'
& "$sdk/capture-image.ps1" review -InputPath 'C:/captures/current.png' -Previous 'C:/captures/previous.ppm' -Reference 'C:/captures/reference.png' -Regions '680,510,160,90;100,110,240,160' -Output 'C:/captures/review-4'
& "$sdk/capture-image.ps1" review -InputPath 'C:/captures/product-views' -Output 'C:/captures/product-review'
~~~

`review` takes PNG or P6 PPM images. In the detailed report, omit `-Regions` to divide the current image into a 3×3 grid (fewer cells on very small images). It takes the center cell, then the unused cell with the highest mean RGB difference to adjacent pixels, the highest mean RGB difference from the previous capture if it fits, and the largest absolute difference in mean saturation from the reference if present. The detail and previous scores sample every fourth pixel in each direction. Ties use top-to-bottom, left-to-right order. Specify up to 16 rectangles in source pixels to inspect the same crop across edits. The detailed overview puts those original-size crops beneath the reduced full view.

`overview.png` shows the selected crops. `diff.png` shows per-channel differences from the previous capture at the same extent. The JSON records the bounding rectangle in current-image pixels, the pixel count that strictly exceeds `-Threshold` in any channel, and the mean absolute RGB difference over all pixels. If previous dimensions differ, the JSON records the extent mismatch. `reference.png` uses equal-size panels and fits the reference with its aspect ratio preserved. A reference crop covers the same normalized coordinates in its own image, independent of letterboxing. Use similarly composed views for numerical comparisons.

`review.json` lists files, whole-image and crop measurements, and reference deltas (current minus reference). Luma is rounded Rec. 709-weighted RGB on the stored 0–255 scale with nearest-rank p05, p50 and p95. Mean RGB uses that same scale. Saturation is mean HSV saturation on 0–1. Flags identify any luma percentile difference of at least 24, any mean channel difference of at least 25, or a mean saturation difference of at least 0.08 with the larger mean more than 1.5 times the smaller. Flags point to areas to inspect visually. They carry no pass/fail judgment.

Pass the output folder from product `--capture-views` or development `-Views` directly to `review`. The tool reads `captures.tsv`, writes one review per tick and view, and lists them in the folder's `review.json`. For a batch, provide a previous capture folder via `-Previous` and a reference folder via `-Reference`. A reference folder can contain `<view-id>.png` or `<view-id>.ppm` (PNG takes precedence), or a capture batch with `captures.tsv`. Batch matching prefers the same tick within a view, then the latest tick for that view. New output paths keep the originals available.

Development updates can use an earlier capture of the same view, including an update made with `-NoReview`. They prefer a matching tick in the latest available earlier capture. Use `default.png` for a single capture with no explicit view. Use `update -Json` or open the result file for the review files and `reviewMs`. Keep the capture files on disk to compare with them on later updates. A review error appears in `reviewError` and the capture remains available.

The pattern review reports a representative 32×32 patch per region. It tests high-frequency luma strength, spectral concentration and spatial coverage before flagging a periodic pattern. With comparable frames it also requires same-pixel correlation. A batch compares adjacent ticks of the same view, and `-PatternFrame <image>` supplies a separate temporal comparison for one existing image. A single image can flag a spatial candidate. Check every flagged patch in its listed original-size crop. Pattern flags are inspection cues, since stable scene textures can also be periodic.

For a single capture after a save, `update` shows the time from the latest edited file's write to the image's last write and the three longest measured operations. Parallel operations can overlap. With `-Json`, open the file at `resultPath` for `saveDetectionMs`, `hostTiming`, `captureTiming` and `sessionTiming`. The host stages include relative start times. Compiler time includes SPIR-V generation and finalization and can sum parallel jobs.

On a combined Three edit, the stock Post and Material adapters can use the same private rules scene. The host checks both compiled source sets, including helper files, and rechecks the files at installation. A new save gets a new declaration. Custom adapters and decoded asset replay can require separate construction. Check `hostTiming.materialModule.sharedDeclaration`, `sharedThreeSetup` and `registrations` for reuse. Each module's `stageCacheHits` counts compiler stages reused within this session after a package miss.

With no debugger attached, the host optimizes the private Three assembly for procedural scene generation. The first subsequent logic edit replaces that assembly (tier 2) and initializes its static fields again. Later eligible edits can use method-body deltas. An inline capture still rebuilds the view at its requested size. `hostTiming.captureGeometryReused` counts meshes borrowed from that update after comparing their packed data.

`timings.candidateFirstFrame` reports the connection, mesh and texture uploads, graphics and compute pipeline creation, target allocation, History, validation, queue submission and fence wait. Each entry gives CPU wall milliseconds and a count. An upload can include native allocation, submission and waiting, so the entries overlap. `host.candidateReuse` records same-device reuse and the History IDs copied into the candidate or initialized for its new declaration.

For fixed-tick comparisons, use identical source, camera order, extent and initial tick. A fixed-tick development capture starts its batch from initialized History, as the product capture does at launch. Later ticks in the batch advance History in order. Windows skeleton development Cook uses the same Slang optimization as the product. With deterministic game inputs, matching fixed-tick captures should have identical RGB values. Use the same encoding when comparing file bytes.

~~~powershell
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Views '1,4,9' -CaptureTicks '0..1' -CaptureFormat Png -Capture 'C:/captures/edit-3'
& "$sdk/capture-image.ps1" crop -InputPath 'C:/captures/edit-3/tick-00000-view-1.png' -Output 'C:/captures/shore-crop.png' -X 680 -Y 510 -Width 160 -Height 90 -Scale 4
& "$sdk/capture-image.ps1" diff -InputPath 'C:/captures/edit-3/tick-00000-view-1.png' -Second 'C:/captures/edit-3/tick-00001-view-1.png' -Output 'C:/captures/tick-diff.png' -Threshold 3 -Gain 8
~~~

The diff reports mean absolute difference, maximum and pixels strictly above the threshold for R, G and B on the 0–255 scale. The PNG displays the amplified differences in their corresponding channels. The same tool reads product PPMs and can convert one image with `convert` or a batch with `convert-batch`. Use a new output path for each operation. Find these commands with `find-api.ps1 -Query 'image diff'`.

### Reload assets in a Windows skeleton

Generate a fresh `game-skeleton` to use the asset host. Put files under `assets/` in the game directory. `draw.Assets.Image("tiles.png")` returns a mipmapped PNG or JPEG texture. Pass `TextureColorSpace.Data` for normal, metallic-roughness and occlusion images. `draw.Assets.Gltf("robot.glb")` imports glTF/GLB, including local dependencies, skins and clips. `draw.Assets.Hdr("studio.hdr")` cooks Radiance RGBE using the standard filtered environment cache. Paths are relative to `assets/`. Development reads the game directory. CoreCLR and NativeAOT products both copy and read those assets from their product directory.

`dev-game.ps1 update` and `start -Watch` use the `asset` tier when only files inside `assets/` change. An asset candidate is checked before its first Present in the same process and window. The new renderer connection resets GPU History for an accepted asset candidate. A rejection reports `failedFile`, `code` and `retainedPrevious`. Save a corrected file and update again. The result includes the changed paths and renderer resource counts. Files outside `assets/` follow the ordinary development rules. A change to assets together with C#, shader modules or other game inputs uses tier 3 with `GAME_DEV_ASSET_MIXED_TIER3`.

For a static model, call `draw.Gltf("robot.glb", "robot", placement, firstObjectId: 100)` once in `SetupScene`. Use a stable instance ID and a unique object ID range. For a supported animated model, register `GltfAnimatedInstance` in `SetupScene` and call `ApplyClip(clipIndex, seconds)` in `UpdateScene` with the author-owned absolute clip time. On asset reload, setup runs against the new asset candidate. The glTF importer validates scene and asset dependencies, and unchanged source hashes reuse the accepted imports and textures.

In `SetupScene`, assign `draw.Environment = new(lighting, Intensity: .8f, WorldToEnvironmentYaw: .25f)` and `draw.EnvironmentBackground = new(lighting.SpecularCube, Blurriness: .2f)` after reading `lighting` with `draw.Assets.Hdr(...)`. Update these values when they change and assign `null` to clear them. For standard Forward with environment and no author modules, put `hdr-forward` in `skeleton-render-profile.txt` at the game root. The host reads this file at startup. Changing it uses tier 3. Existing author modules already select HDR Forward. The ordinary default renderer stays in use when neither selection is present.

Set base color, roughness, metallic and PBR map factors when registering the material in `GameRules.SetupScene`, then update the C# through tier 1 or tier 2. In `MaterialModule.cs.txt`, return named programs through `ISkeletonMaterialPrograms` and build a lit surface with `CompileLitMaterial`. For GLSL that uses the current environment, obtain its compiler through `RenderShaderBuilder.GlslMaterialWithSceneEnvironment`. The GLSL uniforms are `sceneEnvironmentDiffuse`, `sceneEnvironmentSpecular`, `sceneEnvironmentSpecularMipCount`, `sceneEnvironmentIntensity` and `sceneEnvironmentYaw`. They come from the same frame as standard lighting. Clearing the environment supplies black cubes and zero intensity.

See [the studio example](../examples/skeleton-asset-reload/README.md) and search with `find-api.ps1 -Code "asset reload"`.

For a skeleton development session, `{"command":"add-package","id":"Package.Id","version":"1.2.3","archives":["C:/packages/package.id.1.2.3.nupkg"],"capture":"C:/captures/package.ppm"}` adds a supported managed NuGet package in process. The optional `archives` array supplies the package and its transitive packages when they are not in the SDK feed. The game retains copies in its `packages` directory and its project adds that exact local source, so the unchanged normal build can restore from an empty cache. The session checks the lock, archive identity and hashes, managed DLLs and dependency closure under read locks before committing. If a NativeAOT lock already exists, it also retains its existing versions and content hashes, verifies a candidate with a NativeAOT locked restore, and updates that lock before adoption; a mismatch is rejected. Native and RID-specific assets, build/analyzer assets, changes to an already shared dependency version, and package removal are not supported by this shortcut.

For a browser-surface game, use `build-game.ps1 -Project <game> -Runtime CoreCLR -PreviousCookedDirectory <accepted-render-generation>` for daily edits, then run/capture the new product. The SDK re-exports current authoring declarations before checking the previous generation; a mismatch, unrecognized generation, SDK/tool/device change or damaged product runs a new Cook. Its sibling `.cook-reuse.json` is an acceleration receipt, not a release receipt. Use a new output directory every time. `-CookedDirectory` is a distinct explicit pre-cooked input and cannot be combined with `-PreviousCookedDirectory`.

For a shader/scene-only change use `cook-game.ps1 -Project <game> -OutputDirectory <new-generation> -PreviousCookedDirectory <accepted-generation>`. `--reload <generation>` / R is implemented by the browser-surface Windows host; a custom host must implement the same contract. Scene/device budgets and diagnostic entry: `examples/device-budget/README.md` and `find-api.ps1 -Type Engine.Rendering.RenderBudgetPolicy`. A `GAME_COOK_REUSE_MISS` is a safe re-Cook, while `SHADER_OUTPUT_EXISTS` asks for a new generation path.

The browser-surface template also has an explicit local trial host: `dev-game.ps1 -Project <game> -SessionDirectory <new-directory>`. Send one JSON line on stdin, for example `{"command":"update","capture":"C:/path/new.png"}`; `{"command":"stop"}` ends the session. The foreground protocol does not watch files. The trial Cook uses iteration shaders. A matching change to the emission literal in the otherwise unmodified generated `SurfaceRecipe.cs`, or a change to `plan.json` / `scene.json` in an explicit `-AuthoringDirectory`, is cooked and passed to the existing candidate Reload. A generated Cook contains a `plan.json` and `scene.json` that can be copied to a separate authoring directory. The live host owns its camera and sphere LOD; changing those fields in the document is refused with `GAME_DEV_REBUILD_REQUIRED` instead of silently ignoring them. `-FixedTick 10` fixes the draw tick for repeatable local captures. All other source changes produce `GAME_DEV_REBUILD_REQUIRED`, rebuild, and restart. The generated desktop restart restores its camera, tick and desktop scene switches; it does not restore arbitrary game state or GPU History. A custom game's host needs its own integration. Failed candidates leave the accepted generation in use. Development products omit the product receipt and cannot be used through `run-game.ps1` as release products. This local workflow does not replace Release, NativeAOT, verification or packaging.

The default `game-skeleton`, including `-Physics`, accepts the same `dev-game.ps1` entry for C# edits. Use an absolute new `.ppm` capture path. In the development CoreCLR host, an eligible method-body delta is applied in process (tier 1); other logic assembly changes use a collectible candidate (tier 2). Bodies with lambdas, method groups, local functions, await or yield currently use tier 2 because the delta path does not yet have the complete debug and syntax map needed for their safe sequential updates. Tier 2 retains the old shell through Load and the first frame trial. Tier 1 takes a `GameShell.Save` checkpoint immediately before applying and restores the previous successful source in a new collectible context if the updated generation throws. **Files, network operations and other external side effects are not rolled back.** Result JSON identifies the tier, outcome, source hashes and this limitation. The resident path transfers Tick, Rules.State, previous and pending Input and Physics, preserves the renderer, and queues input during an update. Save validation checks format compatibility, not semantic compatibility of unchanged bytes. `GAME_DEV_STATE_INCOMPATIBLE` reports a rejected Load; send `{"command":"reset","capture":"C:/path/new.ppm"}` to explicitly restart from initial state. Older skeletons and changes outside the logic assembly use the process exchange, which discards GPU History and does not queue input during its pause. The documented `AuthorShaders` modules below are compiled and exchanged by the development session. Other render-plan formats are diagnosed separately; the conservative source-token check can also reject matching comments or unrelated identifiers. Where supported, the session holds SDK read locks and checks the SDK file versions before reusing full verification. Build steps use the session receipt or perform full verification. The fixed SDK shader package is covered by this verification. The build and release commands Cook author modules with the Standard profile and bind the cooked packages in the product. Dev products have no release receipt and the development components are excluded from Release and NativeAOT products.

The skeleton reserves root `work/` and `reference/` for working and reference files that game execution, Build and Cook must not read. The session excludes those folders from its input hash and reports changes as `GAME_DEV_IGNORED_INPUTS`; other files, including images outside them, remain inputs.

When a complete generation cannot be reused, browser-surface Cook uses the game's `.cache/shader/native` persistent shader cache and `.cache/shader/web` with the existing WebGPU cache policy. With no explicit cache budget, native legacy products retain the 1 MiB file limit; each `DeviceBudget` product uses its declared product input budget, capped at 32 MiB and the entry limit. The compatibility memory and disk totals and entry counts do not change. `GAME_SHADER_CACHE_NATIVE` and `GAME_SHADER_CACHE_WEB` report validated hits, misses, rejected entries and compiler starts. Corrupt entries are rejected and recompiled; the previous accepted render generation is not replaced. For an uncached comparison, use `cook-game.ps1 -NoShaderCache` without `-PreviousCookedDirectory`. The WebGPU cache retains its existing per-artifact checks but currently has no aggregate retention budget or automatic eviction; its game-owned cache directory can grow as shader content changes.

For skeleton shader experiments, copy `templates/game-skeleton/AuthorShaders` from the SDK into the game. The MaterialModule and PostModule implement `IShaderDevelopmentModule` and start with `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput)`. To locate intermediate NaN, replace the builder expression with `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode)`. Start a session normally, edit one or both modules and run `update` with a new capture path. Compatible changes are prepared and validated before any exchange; compile and validation errors retain both accepted versions. The session can apply mixed shader and C# edits together. If the host cannot exchange them in process, the result identifies the reason for tier 3. Logic changes continue to use tiers 1 and 2. With author modules present, captures read the running window at its presentation extent; without them the existing fixed offscreen capture is unchanged. Resolution changes during this shader session require a restart.

In `ConfigurePost`, use `targets.StaticDataTexture(id, width, height, constructionInputs, build)` for an immutable procedural numeric texture. Make the ordinal string key include every input used by the factory, including its algorithm version. Increment that version when the generator changes. The session can reuse texels from its last accepted post plan when the declaration and the factory's C# dependencies match. A changed or unresolved factory dependency rebuilds the texture even with the same key. Product Cook evaluates the factory. A development startup may load and hash-check texels saved by an earlier successful session. The texture has the same saved representation as `DataTexture`. Inspect `hostTiming.postModule.reusedStaticDataTextures`, `rebuiltStaticDataTextures` (texture IDs and reasons), and `configurePostMilliseconds` in the update result.

Both modules are compiled and Cooked with Standard by `build-game.ps1` and `release-game.ps1`; products contain only validated cooked packages, never the development compiler, worker or Cook tool. Hosts generated by older SDKs must be regenerated with the new SDK; they retain `GAME_SHADER_RELEASE_COOK_REQUIRED`. Other authoring formats and external render plans require an appropriate host.

Use the standard delivery command above for the generated Windows host. Daily checks and capture summaries cannot certify distribution. Keep any additional game-specific audits, input and archive comparisons in the declaration, hook or custom adapters.

`package-game.ps1 -ProductDirectory <product> -Receipt <receipt> -OutputZip <new-zip> -FullValidationScript <adapter.ps1> -PackageVerificationScript <adapter.ps1>` is a distribution entry. It rejects daily receipts before either adapter runs. It requires a game-owned receipt with `receiptKind: distribution-validation`, `distributionValidated: true`, `status: passed` and the matching absolute `productDirectory`, followed by both mandatory game-owned adapters. The full-validation adapter receives `-ProductDirectory`; the package adapter receives `-ProductDirectory` and `-OutputZip`. Each adapter must exit nonzero for every failed original audit, input, archive or post-ZIP test. Existing game scripts may need adapters that inspect their result JSON as well as exit codes; a script that writes pass fields cannot be treated as passing solely on its exit code. Receipt fields are not a security signature or a substitute for those checks; the SDK does not create a general distribution receipt.

For local Shader trials, `cook-game.ps1 -ShaderIteration` selects Slang `-O0` for browser-surface. `build-game.ps1 -ShaderIteration` performs a local CoreCLR Debug build and Cook. For Windows skeleton author modules it uses `ShaderCookProfile.ProductParityIteration`, which keeps the Standard Cook's `-O2` optimization. C# authoring can select `ShaderCookProfile.Iteration` for `-O0`. Iteration Shader bytes carry a marker, use separate cache keys, and report `GAME_SHADER_ITERATION_ACTIVE` when read by Vulkan or WebGPU. `GAME_SHADER_ITERATION_NOT_RELEASABLE` rejects marked Shader products at Release/NativeAOT build, full verification and distribution/archive entry points. Use `verify-game.ps1 -ProductDirectory <product> -FullValidationScript <adapter.ps1>` to run the supplied game verification with this guard. These scans identify SPIR-V, marked WGSL, DPV and TPB bytes in the checked directory or ZIP even when a custom game renames the file.

Browser-surface Cook keeps its exporter compiler intermediates under the game's `.cache/render.work/exporter`. The exporter still executes for every generation and remains the authority for Plan and Scene. Its input file bytes are hashed before and after Build; changed inputs force a rebuild even when their modification time is unchanged. `ENGINE_BUILD_TIMING=1` prints optional Build and Cook stage durations for diagnosis.

The wrapper keeps compatibility, explicit-budget, iteration, and iteration-with-budget Shader caches in separate directories. If an older SDK left budget namespaces under the compatibility cache, `GAME_SHADER_CACHE_NAMESPACE_SPLIT` reports a one-time cold compatibility cache in a separate directory; the old cache is retained. This avoids repeated cache publication rejection without changing any cache budget or validation.

Cook diagnostics: `ShaderDevelopmentCooker.CacheHits` counts in-process memory hits; `PersistentCacheHits`, `PersistentCacheMisses`, `PersistentCacheWriteFailures` and `PersistentCacheLastDiagnostic` report the separate disk cache. `InspectCpuWork()` also reports compiler starts and time. An explicit C# or flow budget overrides the per-product default. `ShaderCookCacheBudget.Compatibility` itself remains unchanged. Cache reads still check the selected limit, every file hash and the product's request identity.

A cache write exceeding its file limit reports `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` once per process. `RenderAuthoringJob.Build` and `VulkanRenderAuthoring.Compile` return that warning in `result.Diagnostics`: its subject is the file, `Actual` is required bytes, `Expected` is the selected byte limit, and `Hint` explains the explicit C# and applicable SDK flow budgets. A direct cooker call reports the warning on stderr. The successfully cooked product remains owned by the caller; cache publication is best effort. The 1 MiB compatibility default and all entry and total limits remain unchanged. `invoke-verified-sdk.ps1 -ShaderCacheFileBytes <bytes>` is available for a compatible game-owned Cook and `cook-game.ps1` supports its own flow; an explicit C# budget wins. Split a product that cannot fit the existing entry bound.

The [custom Cook example](../examples/custom-cook-diagnostics/README.md) prints a job's diagnostics and separates memory from disk hits.

The standard browser-surface exporter builds `SurfaceRecipe.cs` and `SceneDemo.cs` with its generated exporter, so their dependencies on other game-owned files can fail with `GAME_EXPORTER_DEPENDENCY_HINT`. Candidate: the game exports compatible `plan.json` and `scene.json` using its own authoring code, passes their directory to `cook-game.ps1 -AuthoringDirectory`, and supplies the resulting generation to `build-game.ps1 -CookedDirectory`. A custom host must actually consume that generation; otherwise keep the game-owned Cook. This guidance does not add source files to the standard exporter or change its input validation.

For `cook-game.ps1`, select an explicit per-file native cache budget with `-ShaderCacheFileBytes 2097152`; the entry, memory and persistent budgets remain the compatibility values. Invalid combinations fail with `AUTHORING_CACHE_BUDGET_POLICY`. A file larger than the selected budget produces `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` with its required bytes and an example; the successfully cooked product remains owned even when cache publication fails. `GAME_SHADER_CACHE_NATIVE` distinguishes in-memory hits, persistent hits/misses and oversize writes. `CacheHits` on an authoring result retains its existing in-memory meaning; `PersistentCacheHits`, `PersistentCacheMisses`, `PersistentCacheOversizeWrites`, and `PersistentCacheOversizeDiagnostic` report the separate disk activity for that job.

In a skeleton, ordinary `build-game.ps1` shares `.cache/shader/author-standard` across product builds. A GLSL graph using `ShaderCapacity.DeviceBudget` already allows the cache to store products up to that program's declared budget, subject to the existing entry and cache limits. Set `ENGINE_BUILD_TIMING=1` to see compiler starts and persistent hits per authoring module in `GAME_AUTHOR_SHADER_CACHE`.

For example, a game that explicitly accepts up to 2 MiB per cache file can opt in without changing the compatibility default:

```csharp
var cacheBudget = new ShaderCookCacheBudget(
    fileBytes: 2 * 1024 * 1024, entryBytes: 32L << 20,
    memoryBytes: 64L << 20, persistentBytes: 256L << 20,
    memoryEntries: 32, persistentEntries: 256);
using var cooker = new ShaderDevelopmentCooker(engineRoot, newCookDirectory,
    persistentCacheDirectory, ShaderCookReflectionEncoding.CompilerJson, cacheBudget);
```

Use a new Cook output directory for each generation and a persistent cache directory owned by the game. Explicit budgets can retire old cache entries; returned products keep their ownership. The file, entry, memory and disk budgets must satisfy `ShaderCookCacheBudget`'s validation, and this only allows caching a larger product; it does not change Shader input or device limits.

`GAME_COOK_REUSE_KEY` reports the previous and current component hashes (not their underlying values). Receipts from before component diagnostics have no component hashes and conservatively cause a new Cook.


## SDK verification sharing and game-owned Cook budget

For a game-owned PowerShell build script that invokes several SDK-bound `dotnet` builds in one flow, `invoke-verified-sdk.ps1 -Project <game> -Script <script.ps1> -ScriptArgumentsJson <json-string-array>` can share the SDK verification within that one invocation. On Windows it first holds read-only handles for every SDK payload file and manifest, performs the existing complete SDK hash and inventory verification, and keeps the handles until the child script exits. Existing inner SDK receipt checks still enumerate the SDK and fall back to complete verification for an added, removed or otherwise changed input. The handles prevent writes, deletion and replacement of the verified files during this flow, including a same-size, same-mtime modification. If the handles cannot be obtained, the wrapper still performs a full verification at entry, clears its receipt and runs the child with the original per-build full checks. It never reuses a receipt across invocations. This only shares SDK verification; it does not reuse or skip the game's validation, GPU audit, product hashes, ZIP checks or distribution receipt. Scripts that already use `build-game.ps1` get its own one-build verification and do not benefit from wrapping that single build.

For a game-owned persistent Shader Cook whose existing C# constructor uses the compatibility budget, `invoke-verified-sdk.ps1 -ShaderCacheFileBytes 2097152` explicitly selects a 2 MiB per-file cache budget for that child process. The wrapper explicitly directs it to the game's separate `.cache/sdk-flow-shader` directory, preserving the game's original cache root, and the cooker uses a budget-qualified namespace there. Entry, memory and persistent totals and all content/ABI checks remain unchanged. An explicitly constructed `ShaderCookCacheBudget` still takes precedence; without the option the per-product default above applies. The child reports `GAME_SHADER_CACHE_EXPLICIT_BUDGET`; invalid values are rejected with `AUTHORING_CACHE_BUDGET_POLICY`. This option does not change the chosen Shader profile or make iteration products releasable.

The flow option preserves the compatibility constructor's cache-capacity behavior: exceeding its memory limits is rejected, and reaching its persistent cache capacity reports the original failure instead of silently retiring cache entries. An explicit C# budget retains its existing retirement behavior.

## Non-finite shader output

Windows skeleton `dev-game` and `build-game -Development` mark a non-finite shader output in magenta. The engine contains the bad elements before downstream color processing and applies the marker at display output. The first affected frame logs `PIPELINE_NONFINITE_RESULT` with the producer and pixel or element location. The renderer does not promote the frame’s History write slot. Use `ENGINE_DEV_NONFINITE=reject` before starting development to select strict candidate rejection. Release products continue to report `GAME_SHADER_AUTHOR_NONFINITE` on rejection.

Run `find-api.ps1 -Code PIPELINE_NONFINITE_RESULT` for GLSL domain repairs and the authoring APIs.

## Custom DisplaySrgb with a lower render resolution

For an author post pass declared as `DisplaySrgb`, set `GameShell.AuthorRenderScale` to `0.67f`. The default is `1f`. The renderer reconstructs the primary linear HDR color with bilinear sampling before the custom pass runs at the display extent. FXAA and UI also use the display extent. Use normalized scene-depth sampling in the post shader. The scale is a skeleton host setting, so restart the session after editing it.

## Larger material fields

Use `ISkeletonRenderBudget` on `PostModule` to select a `RenderBudgetPolicy`, then declare and bind the fixed `DataTexture` or `GlslTarget` as usual. A 1024×1024 field costs 16 MiB at RGBA32F or 8 MiB at RGBA16F before mip levels and staging. Count CPU data, retained GPU buffers and upload staging in the owning plan’s budgets. The same plan budget is required when the cooked library is restored. The shader cache and saved container limits keep their existing contracts.
