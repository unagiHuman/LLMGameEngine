# Browser Host game

Generate with `new-game.ps1 -Template browser-host -Name MyGame` from the binary SDK.
Build with `build-game.ps1 -Project MyGame -Runtime CoreCLR|NativeAOT|Wasm`.
Wasm additionally needs `-EmsdkRoot <pinned Emscripten 3.1.56>`; fixed .NET 10.0.401, Node.js and (for Windows NativeAOT) installed MSVC remain external tools. All dependency packages come from the SDK local feed.

Run CoreCLR with `dotnet <product>/MyGame.dll <new-verification.json>` or the NativeAOT exe with the same result path. Run `node <sdk>/tools/browser-host/verify-game.cjs <Wasm product> MyGame <CoreCLR verification.json> <new-output>` to execute the actual WASM and compare state/save/PCM bytes.

The Wasm build also emits a `site/` containing HTML/JS/WASM. Serve it with `node <sdk>/tools/browser-host/preview.cjs <site> <new-evidence-directory> 8787`, and open http://127.0.0.1:8787/ . The preview binds only localhost and accepts bounded same-origin diagnostics; use separate hosting for external publication.

Click the canvas; RMB drag looks, WASD/QE moves, Space fires. Buttons select near/far, pause, save/restore in localStorage, verify, dispose and restart. Verification uses explicit time and synthetic DOM input; physical speaker audibility and frame performance are separate. The client owns a small WebGPU renderer, not the full engine Scene API. Engine sources and ProjectReferences are absent from the binary game.
