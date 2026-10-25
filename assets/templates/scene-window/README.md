# Scene Window game

Edit `SceneGame.cs` to change the Primitive scene, ECS health and game-owned Logic rules. `Program.cs` connects public InputActionMap, GameWindow, CPU-mesh picking, PointerInteraction, FreeCameraController, InputRecording, LogicInputActions and ForwardWindowPresenter APIs.

From the parent containing EngineSdk and the game:

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template scene-window -Name MyWindow
pwsh -File EngineSdk/build-game.ps1 -Project MyWindow
```

Run the produced DLL with the fixed dotnet host (or run the NativeAOT exe with the same arguments):

```powershell
dotnet path/to/MyWindow.dll EngineSdk/shaders new-run-directory
```

Left click a red/blue/green body to select it, reduce its ECS health and add to Score. Drag the purple cube to edit its SceneGraph transform. RMB drag: look. WASD: move. Q/E: down/up. Shift: fast. Space: add to Score. R: replace the purple cube's draw registration, cancelling an old capture. Esc: close. Focus loss cancels held input. The output directory must be new.

On exit, `session.bin` stores physical bodies and ECS health, `logic.bin` stores the separate game-owned Score world, and `scene-graph.json` stores the purple cube transform. `input.json` stores game-visible Actions, ordered Pointer samples, exact time steps and logical surface sizes. `window.json` records state hashes and resources. These files are not an aggregate full-game checkpoint or load UI: replay reconstructs the same initial game and runs its recorded input from the beginning. Input recording is bounded; on capacity it stops while gameplay continues, and window.json marks recordingComplete=false and the recorded prefix length.

Replay into a fresh process, with live Esc still available to close:

```powershell
dotnet path/to/MyWindow.dll EngineSdk/shaders new-replay-directory --replay previous-run/input.json
```

Replay uses the recorded logical surfaces for picking, so the current presentation window may have another size. Live input is drained and does not drive the replayed game. Camera movement, picking, physics, SceneGraph edits and Logic go through the same update path.

Append `--self-test` for a bounded 28-Present Win32 message test with five native 1920x1080 selected/dragged/near/travel/far diagnostic PNGs. Add `--self-test --replay previous-test/input.json` to verify the same scenario from recording with no test-message injection. The normal interactive run performs no diagnostic image readback. Startup runs nine scene/prefab/save checks, then initializes physical bodies at tick400 and adds the draggable ECS entity at tick401. Every game input frame advances one physical tick and one Logic tick.

The SDK contains the eleven engine IL assemblies, required packages and pre-cooked Material; engine reference sources and shader compilers are not needed to build or run this game. NativeAOT still requires the fixed .NET SDK and Visual Studio C++ prerequisites.

Web, physical Gamepad/Touch verification, aggregate game checkpoints, other camera modes, text HUD and arbitrary render resolution remain separate work. Picking uses owned CPU meshes before GPU deformation/material coverage. This example's fixed GPU render extent is 1920x1080; resizing changes presentation extent. The primitive calibration scene does not certify natural material quality or 60FPS.
