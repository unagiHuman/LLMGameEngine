# G5 scene-skeletal

Generate with EngineSdk/new-game.ps1 -Template scene-skeletal -Name MyGame.
Build with EngineSdk/build-game.ps1 -Project MyGame [-Runtime NativeAOT].
Run the product with: EngineSdk/shaders new-run-directory [--self-test].
The owned model and its licenses are in Content and are copied beside the product.
RMB drag: free view; WASD/QE: camera; Shift: faster; F5/F9: save/restore; F10: exit.
See Content/README.md and Content/UPSTREAM.md for model attribution.
See EngineSdk/sources/spec/scene-g5-sdk-v1.md for feature-specific controls and limits.
The binary game uses SDK DLLs; sources/ is reference material and is not compiled.

Space pause/play; R restart; C cancel; J seek; 1/2/3 speed 0.5/1/2.
Self-test requires an interactive Windows desktop and temporarily acquires foreground focus for its own window. Normal play preserves focus-loss input cancellation.
