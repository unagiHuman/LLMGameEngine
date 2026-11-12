# One state, display, Inspect and checkpoint

This generic moving marker and activation counter uses the same StateCheckpoint.Step state for its transform, label, Inspect and Save/Load. It contains no game objectives or task solutions.

Generate a scene-window game with the SDK new-game.ps1. Copy StateCheckpoint.cs and Program.cs from this directory into that game (Program.cs replaces the generated entry point). Build with the same SDK build-game.ps1 -Project <game>, and launch with run-game.ps1 -Project <game>. Space increments the activation counter, P toggles pause, F5 writes a checkpoint and F9 restores it. The console label and Inspect read the same state that drives the marker.

The example executes one Step per pump to isolate the state contract; use GameHost for a fixed-clock / interpolation production loop. The label is a console projection; use Engine.Gameplay.Scene.UiDocument / Engine.Assets text for a window label. Camera, physical devices, UI focus and GPU history are not checkpoint state owners in this example.

PreviousActionDown and PreviousPauseDown are saved, so restoring while a key is held does not manufacture another press. Phase and MotionTicks are saved together. TryLoad parses / validates a complete candidate before replacing State; rejection keeps the old bytes. float presentation transforms never return to the authoritative state. Source-generated JSON also works with NativeAOT.

Minimal connection (copy StateCheckpoint.cs into the generated game):

```csharp
var game = new SdkExamples.StateCheckpoint();
game.Step(actionDown: true, pauseDown: false);
var frame = game.BuildFrame(); // display projection for Capture or Present
Console.WriteLine(game.DisplayLabel);
Console.WriteLine(game.Inspect());
byte[] saved = game.Save();
if (!game.TryLoad(saved)) throw new InvalidOperationException("Old state retained.");
```

F5/F9 bindings use GameWindow's actual virtual-key fallback names key-74/key-78. They work for physical input; -Keys does not support key-* or f1..f24. See ../../docs/getting-started.md#smoke-keys-and-failures. Offscreen capture without window/input construction is in ../offscreen-capture/README.md.

A bounded launch, including a held key spanning multiple frames:
run-game.ps1 -Project <game> -Smoke -Frames 32 -Keys '0:space;8:-;12:p;13:-;20:p;21:-'
The smoke receipt proves the requested event-pump bound; final.json and inspect.json contain the same state.

Existing generic API/template discovery: scene-spawn-wave (Spawn / Wave), scene-physics2d and physics-walk (Character), scene-camera (Camera). See ../../docs/api-index.md and ../../docs/profiles.json for exact namespaces, signatures and runtime support. These remain their existing examples, with no evaluation-answer additions.

For an input-driven moving object and camera together, the distributed `templates/scene-camera/README.md` points to `SceneGame.cs.template` (`SceneGraph.SetLocalTransform` and renderer synchronization) and `Program.cs.template` (`FreeCameraController` / `CameraRigController`). The checkpoint example above moves its marker from its own authoritative counter; do not treat display transforms as physics state.

## Preflight at the authoring boundary

StateCheckpoint.CreateMarker validates raw Box half extents with Engine.Physics.RigidGeometry.ValidatePrimitiveDimensions before PrimitiveFactory creates a mesh. Then Engine.Gameplay.Scene.PrimitivePhysics.ValidateBodyDimensions checks the retained PrimitiveAsset before any optional CreateBody. The static marker is authored once, before BuildFrame consumes it; rendering floats never define its physics dimensions.

Program.cs calls Engine.Gameplay.InputActionMap.ValidateBindingCount on the complete proposed binding array before constructing the map and GameWindow. In the renderer lifetime's try block it calls QueryExtentLimits before creating the presenter or choosing UI/capture dimensions, recording the actual device/profile/output in extent.txt. The window client size does not change the renderer's fixed output. The offscreen example queries the same API before Capture.

These are existing production preflight APIs, not duplicate validators. Dimension success does not certify future body/profile/contact behavior; count success does not validate individual bindings. Read the original diagnostics and preserve the accepted owner when replacing a candidate.
