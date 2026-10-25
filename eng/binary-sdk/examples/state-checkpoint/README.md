# One state, display, Inspect and checkpoint

This generic moving marker and activation counter uses the same StateCheckpoint.Step state for its transform, label, Inspect and Save/Load. It contains no game objectives or task solutions.

Generate a scene-window game with the SDK new-game.ps1. Copy StateCheckpoint.cs and Program.cs from this directory into that game (Program.cs replaces the generated entry point). Build with the same SDK build-game.ps1 -Project <game>, and launch with run-game.ps1 -Project <game>. Space increments the activation counter, P toggles pause, F5 writes a checkpoint and F9 restores it. The console label and Inspect read the same state that drives the marker.

The example executes one Step per pump to isolate the state contract; use GameHost for a fixed-clock / interpolation production loop. The label is a console projection; use Engine.Gameplay.Scene.UiDocument / Engine.Assets text for a window label. Camera, physical devices, UI focus and GPU history are not checkpoint state owners in this example.

PreviousActionDown and PreviousPauseDown are saved, so restoring while a key is held does not manufacture another press. Phase and MotionTicks are saved together. TryLoad parses / validates a complete candidate before replacing State; rejection keeps the old bytes. float presentation transforms never return to the authoritative state. Source-generated JSON also works with NativeAOT.

A bounded launch, including a held key spanning multiple frames:
run-game.ps1 -Project <game> -Smoke -Frames 32 -Keys '0:space;8:-;12:p;13:-;20:p;21:-'
The smoke receipt proves the requested event-pump bound; final.json and inspect.json contain the same state.

Existing generic API/template discovery: scene-spawn-wave (Spawn / Wave), scene-physics2d and physics-walk (Character), scene-camera (Camera). See ../../docs/api-index.md and ../../docs/profiles.json for exact namespaces, signatures and runtime support. These remain their existing examples, with no evaluation-answer additions.
