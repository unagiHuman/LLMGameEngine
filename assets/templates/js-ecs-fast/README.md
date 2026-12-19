# js-ecs-fast

C# owns the game on the ECS fast path: `Swarm.cs` is a `FastWorld` (float32 columns, systems that run on several threads,
same bits on any thread count) stepped at 64 Hz (`Program.cs`). The page (`src/index.js`, three.js) draws every particle
with one `InstancedMesh` whose instance matrices are the array `FastRenderBridge` writes for this frame (interpolated
between the last two ticks).

```powershell
& "$sdk/dev-game.ps1" start                      # saving src/*.js or *.html reloads the page; the world keeps running
& "$sdk/dev-game.ps1" update                     # after a C# change (Count, Threads, the system): rebuild and restart
& "$sdk/dev-game.ps1" iterate -Capture shot.png
& "$sdk/check-game.ps1" -Gpu
```

Change `Swarm.Count` / `Swarm.Threads`, or add columns and systems in `Swarm`. The product's `--stats out.json` gives the
tick time and allocation. The fast path, its number rules and limits: the SDK's `docs/ecs-fast.md`. SoftStep physics
(`SoftWorld`) is referenced too: `docs/softstep.md`.

`Boxes.cs` is a second, smaller example: SoftStep boxes falling onto the floor, the physics running as a system of a
`FastWorld` (`SoftFastSession`, no allocation per tick). Run the product with `--boxes`; to work on it with
`dev-game.ps1`, make `Program.cs` call `Boxes.Run(args)`. See `docs/softstep.md`, "SoftFastSession".
