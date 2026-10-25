# Scene game

Edit `SceneGame.cs` to author primitive dimensions, Entity UUIDs, gameplay components and fixed physical poses. Engine Scene Graph, Prefab, image/3D asset APIs and Render binding are available from the same SDK. Physics and gameplay save through the existing MutableRigidSession codec.

Generate with `new-game.ps1 -Template scene-game -Name MyScene`. Build with the SDK's `build-game.ps1 -Project MyScene`, or add `-Runtime NativeAOT`. The generated project references engine DLLs, not engine Source projects. SDK reference sources can be read or removed without entering game compilation.

Run the game with `--output <new-directory> --steps 256`. It performs CPU checks and writes `session.bin` and `game.json`. Continue from a save with `--load <session.bin> --steps 64`.

Add `--capture --shaders <SDK/shaders>` for actual GPU near/far and 12 camera-travel captures. `--model <model.gltf|glb>` additionally imports and displays a static model. The SDK includes the versioned default Material; no Shader compiler or engine Source is required to run this example.

This template is a CLI and GPU capture starting point. Interactive Window/Input, Web hosting, general material adapters and imported-mesh physics binding remain separate integration tasks. GPU captures are native 256p checks, not a claim of photo quality or 60 FPS.
