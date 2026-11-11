# Generic game skeleton

Edit **GameRules.cs** only: StateData properties are automatically source-generated into Save/Load; Step receives exactly 1/64 second of game time, held buttons and press edges. Describe builds the visible scene from that state; Hud supplies fitted text; Inspect supplies named JSON values. There are no game rules in this template.

Build with the pinned SDK build-game.ps1. Run using its run-game.ps1 (supports -Smoke and -Script). The window defaults to GPU2 with FIFO presentation; to use synchronous GPU1 explicitly, run the built product with `shaders new-output --gpu1`. F5 writes a checkpoint, F9 restores it, Escape closes. WASD/arrows, Space, R and mouse reach Input. GameShell.Create works headless; CapturePpm uses an offscreen real renderer without a window. Run the built product with --self-test for checkpoint/rejection checks.

Generate with **new-game.ps1 -Physics** to own a PrimitiveScene rigid World. Edit CreatePhysics in GameRules, apply inputs in Step, and use Physics.Session for commands. The shell runs a 64-tick production PhysicsPreview on an owned clone before adoption, then steps once per game tick, synchronizes poses for rendering and includes the session bytes in checkpoints. The preview covers initial no-input evolution, not every future force. Existing physics limits apply. Avoid drawing the same floor twice in Describe when physics supplies it.

Presentation uses float coordinates; authoritative simulation remains authored state / fixed physics. Keep physics definitions stable across restore. Save version/size/hash/schema and session checks reject invalid candidates before adoption. HUD overflow reports Fit advice; no clipping or check relaxation. Windows CoreCLR / NativeAOT; no Web profile.
