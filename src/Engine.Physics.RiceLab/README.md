# Rice Lab

Dedicated fixed-point grain prototype with a moving spherical-cap bowl. The
rendering adapter reads grain positions/world axes and bowl poses. It sends no
float result back into simulation. The solver calculates in Q16.16 fixed point;
the public pose and penetration values are exported as Q32.32. One unit is one
centimetre. The visual tabletop matches the physical floor at Y = -4 units.

From the physics checkout:

```powershell
pwsh -File eng/physics-rice-lab.ps1 -Grains 1000 -Solver adaptive -Shape sphere -AutoToss
pwsh -File eng/physics-rice-lab.ps1 -Grains 1000 -AutoToss
pwsh -File eng/physics-rice-lab.ps1 -Grains 1000 -Solver persistent -AutoToss
pwsh -File eng/physics-rice-lab.ps1 -Grains 512 -AutoToss -CaptureSeconds 8 -ExitAfterCapture
pwsh -File eng/physics-rice-lab.ps1 -Grains 1000 -Snapshot artifacts/physics-rice/final-1000/before-toss.rice.bin -AutoToss -CaptureSeconds 6 -ExitAfterCapture
```

The wrapper builds Physics/Core and this Lab while reusing the accepted Crowd
`product-v2` rendering DLLs and shaders. Private build intermediates are removed;
the runnable Rice product remains. `-Product <existing product>` avoids rebuilding.
`-BuildOnly` prepares it without opening the window. `-CheckTicks 512` runs only
the numerical prototype; focused physics acceptance belongs to the separate Probe.
`-Snapshot <rice.bin>` (`--load <rice.bin>` on the executable) starts from a saved
state and requires its grain count to match `-Grains`. A before-toss snapshot at
Tick 100 (new 50 Hz Adaptive) or 128 (old 64 Hz) skips initial settling when recording. Reset still creates
a fresh World at Tick 0 and pauses.

Omitting solver and shape now creates an Adaptive/Sphere **50 Hz fixed-step** World (0.02 seconds). `new RiceGrainWorld(1000)` uses the same defaults. The engine's common fixed-update clock runs physics independently of rendering, with at most eight catch-up Ticks and no paused-time debt. See the [engine update contract](../../spec/engine-fixed-update-v1.md).

`-FixedHz 64` selects the previous Adaptive rate. Explicit older solver modes retain their 64 Hz contract. The explicit C# entry is `new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50)`. Q16 time uses rounded absolute boundaries, so 50 Ticks sum to exactly one second. W11 stores the rate, Tick-aligned bowl motion profile, and warm state. W10 preserves the earlier continuous 50 Hz motion; W02–W09 retain 64 Hz. See the [fixed50 contract](../../spec/physics-rice-fixed50-v1.md).

The new bowl motion has nine position/tilt control points at Tick offsets `0, 3, 6, 9, 12, 16, 19, 22, 25`. It keeps the half-second duration and control points, places changes of velocity between fixed updates, and derives each velocity from its three- or four-Tick interval. `-BowlMotion continuous` selects the previous 50 Hz timing; loading a save preserves its profile and Reset retains it. A conflicting explicit motion choice is rejected. See the [50 Hz bowl contract](../../spec/physics-rice-aligned50-v1.md).

The numerical profile defaults to `Compatible`, including every existing C# constructor.
`-AdaptiveProfile refined` (`--adaptive-profile refined`) explicitly selects the separate
experimental contract for Adaptive/Sphere/50 Hz/Tick-aligned motion. Its C# entry is
`new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.TickAligned50, RiceAdaptiveSolverProfile.Refined)`.
W12 records this choice while W02–W11 retain their compatible formats. Loading and Reset
preserve the profile; an explicit conflicting choice is rejected. The Probe's
`--solver adaptive --shape sphere --refined-fixtures` checks the profile and codec boundary.
See the [Refined contract and staged validation](../../spec/physics-rice-refined50-v1.md).

This Adaptive solver uses coarse
support intervals, Tick-owned candidate domains and local preparation of new
impact partners. W09 remains the 64 Hz warm-state format. Explicit conversion from
an older solver validates the source and drops its warm state. See the
[v9 contract](../../spec/physics-rice-sphere-adaptive-v9.md) and
[CPU results](../../plans/physics-rice-adaptive-progress.md). The Linux cloud checks
cover the numerical Probe; this Lab's Windows/Vulkan rendering has not been
verified there. The 50 Hz budget is 20 ms/Tick; changing the rate requires fresh performance and quality measurements.

Space pauses/resumes, N advances one fixed Tick, R resets and pauses, and T starts
an authored toss. A paused toss advances one Tick for inspection. Left/right orbit
and up/down zoom. Auto toss requests are at two and four simulated seconds: Tick 100/200 at 50 Hz, 128/256 at 64 Hz. The bowl ignores a
new request during an active toss according to the physics contract.

The default Lab/Probe uses the explicit `cached` experimental solver. Select
`-Solver legacy` (`--solver legacy` on the executable) for the original v2
trajectory. Loading preserves the saved mode and rate unless an explicit solver conversion is requested. A conflicting explicit `-FixedHz` is rejected. Reset keeps the active mode and rate. Other solvers still use 64 Hz; explicit 50 Hz is supported only by Adaptive/Sphere.
The original `new RiceGrainWorld(count)` API still selects Legacy; use
`new RiceGrainWorld(count, RiceSolverMode.CachedContacts)` for v3.

Select `-Solver persistent` (`--solver persistent`) for the explicit v4
experiment, or construct `new RiceGrainWorld(count, RiceSolverMode.PersistentContacts)`.
Its `RICEW04` snapshot includes the accepted contact anchors, normal and friction
impulses, and their previous substep duration because those values affect the
next Tick. `Load(bytes)` retains that warm state; selecting `legacy` or `cached`
validates and discards it. Loading an older snapshot as `persistent` starts with
no warm state. W04 is bounded to 32,768 contacts and 6 MiB; W02/W03 retain the
100,000-byte limit and their original layouts. The host's clock remains 64 Hz.
An explicit solver choice does not establish that its Tick completes within
the 15.625 ms real-time budget.

The HUD's **Contact work** counts repeated position corrections in v3; in v4
it shows the active contact count at the final substep. **Velocity rows** counts
normal constraint evaluations across substeps and passes. **Rising / above rim** indicates grains above the rim, or rising
faster than 5 units/second without touching the bowl; it is not a complete
airborne-contact classification.

Recording uses actual Vulkan RGBA readbacks and wall-clock timestamps. The small
`summary.json` and PNG sequence work with `eng/encode-physics-crowd-gif.py`; no
animation frames are synthesized. The `physics-rice-lab-v2` host checks UI input
and the recording deadline between each fixed Tick while retaining the maximum
of eight catch-up Ticks. Pause/resume/reset abandon the old update budget. A
recording can overrun its requested deadline by at most one in-progress physics
Tick plus rendering the accepted pose, with small file/finalization overhead;
an expensive Tick is not interrupted midway.

This dedicated prototype is separate from the
general rigid-body World, controller/ECS integration, and a shipping acceptance.

The v4 1,000-grain six-second CPU test averages about 102–116 ms/Tick by phase.
The fixed clock is 64 Hz; real-time 64 Hz requires 15.625 ms/Tick and is still
unmet. See [persistent solver results](../../plans/physics-rice-persistent-progress.md)
and [earlier v3 results](../../plans/physics-rice-contact-progress.md).
