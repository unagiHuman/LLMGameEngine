# GLSL vertex water

The runnable source example links the same [scene and shaders](../../eng/binary-sdk/examples/glsl-vertex-water/WaterScene.cs) shipped with the SDK. It builds a terrain mesh and a tessellated water grid, then displaces the water in the Forward vertex and shadow stages. GLSL writes an analytic normal and a smooth wave-height varying. The fragment uses the varying as lit base color.

Build with the fixed .NET SDK, the repository's `win-x64` development lock files and `-p:EnableGameDevelopment=true`. Use a compatible published SDK's `shaders` directory for the fixed Vulkan shaders. Pass the source root, that shader directory and a new output directory after the mode.

- `capture` writes the 1920×1080 PNGs at 0 and 1.15 seconds using a fixed camera.
- `verify` compares the animated shadow maps to CPU-displaced reference meshes, checks view-edge culling and exercises a complete GPU material swap with one successful and one rejected candidate.
- `stats` presents the animated scene for 30 seconds at 1920×1080 and records per-pass Vulkan timestamps in the producer's `profile` directory.
