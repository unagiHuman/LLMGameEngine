# Isolated administrator reference implementations

These sources are retained only on branch eval/minigame-references. Never merge this branch into engine or expose it to a real evaluation agent.

Each task directory contains MiniGame.cs, GameBase.cs, and Program.cs. The five games share a presentation helper; gameplay state and 64 Hz Step are the same for the visible window and the evaluation adapter. Only CapturePpm creates a hidden renderer when the headless checker requests a GPU capture. GameView releases the presenter/renderer/window and checks GPU live resource counts.

Reproduce using the calibration branch's harness Prepare with Purpose Calibration and the SDK selected by the common artifacts/engine-sdk/current.json. Copy only the three source files into the generated Game directory. Keep its EvaluationContract.cs and generated project/SDK pin unchanged. Build, Check -Gpu, and Finish from the administrator checkout. The generated products use the SDK shaders directory as the first command-line argument for ordinary play.

Published SDK used for calibration: 20261025-042722-d57b31e, manifest SHA256 8a7832334cb9b4d7df4761076271f3f353a91b8f97f14edbef8ed1604883f1cc.

- m1: position-based one-time coin collection, 30-second timer, following camera.
- m2: SDK fixed-point rigid bodies, 8 m/s launch, a 4-row pin rack, angular/height knockdown detection, a sweeper clears counted fallen pins, surviving pin poses persist between throws; binary state includes the physics snapshot. The low-friction lane uses a plane, with the visible lane width 4 m. Ball mass 1, pin mass 4, friction 0.01 and sleep after 16 quiet ticks. SDK's angular-speed bound and 30-second checker timeout remain unchanged.
- m3: gravity/jump/contact/fall-retry with moving platform carry and a following camera.
- m4: moving enemies, moving bullets and spatial hits, health, delayed wave spawning.
- m5: independently timed steak sides, click selection, edge-triggered flipping, cooked removal and progressive top-face color.

WASD moves; Space performs the task action; R resets; the BBQ selects by click. Close the window to exit. These are minimal calibration games, not visual-quality or performance baselines.
