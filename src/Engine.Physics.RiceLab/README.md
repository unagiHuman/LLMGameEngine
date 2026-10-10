# Rice Lab

Dedicated fixed-point grain prototype with a moving spherical-cap bowl. The
rendering adapter reads grain positions/world axes and bowl poses. It sends no
float result back into simulation. The solver calculates in Q16.16 fixed point;
the public pose and penetration values are exported as Q32.32. One unit is one
centimetre. The visual tabletop matches the physical floor at Y = -4 units.

From the physics checkout:

```powershell
pwsh -File eng/physics-rice-lab.ps1 -Grains 1000 -AutoToss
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
Tick 128 skips the initial settling period when recording. Reset still creates
a fresh World at Tick 0 and pauses.

Space pauses/resumes, N advances one fixed Tick, R resets and pauses, and T starts
an authored toss. A paused toss advances one Tick for inspection. Left/right orbit
and up/down zoom. Auto toss requests are at Tick 128 and 256. The bowl ignores a
new request during an active toss according to the physics contract.

The HUD's **Contact solves** counts repeated contact work across substeps and
iterations. **Rising / above rim** indicates grains above the rim, or rising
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
