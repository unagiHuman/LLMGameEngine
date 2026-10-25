# Shared Scene / Windows and Web

Generate with `new-game.ps1 -Template browser-scene -Name MyGame`. Use `build-game.ps1 -Project MyGame -Runtime CoreCLR|NativeAOT|Wasm`; WASM additionally requires the fixed Emscripten root via `-EmsdkRoot`.

The same SceneGraph, PrimitiveFactory, RenderSceneBuilder and ForwardScene are executed by Windows Vulkan and the existing WebGPU material shaders. Web publication is in `site/`. Input and audio use the common Browser Game Host. Click the canvas, right drag to look, WASD/QE to move, Space to play a sound. Near/far buttons and save/restore are provided.

CoreCLR/NativeAOT accept a new verification JSON path. `--window <SDK/shaders/scene> <new-output> [--self-test]` opens the same Scene on Windows. The self-test submits deterministic mouse/keyboard samples through InputActionMap; it is distinct from a person's physical device input.

This profile supports the opaque default ForwardScene contract, static mesh/material resources and changing transforms/cameras. New resources require a new owner; unsupported custom plans, transparent materials, independent texture samplers, shadows and motion pipelines are rejected. Other Scene gameplay templates, hot reload, 60 FPS and visual quality certification are separate work.
