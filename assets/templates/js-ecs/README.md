# js-ecs

C# owns the game: `GameWorld.cs` is an `EcsWorld` stepped at 60 Hz (`Program.cs`). The page (`src/index.js`, three.js)
only draws it: `ecs.define(kind, ...)` says how each kind looks, `ecs.update()` in the animation loop places every entity
from the matrices C# wrote for this frame (interpolated between the last two ticks).

```powershell
& "$sdk/dev-game.ps1" start                      # saving src/*.js or *.html reloads the page; the world keeps running
& "$sdk/dev-game.ps1" update                     # after a C# change: rebuild and restart
& "$sdk/dev-game.ps1" iterate -Capture shot.png
& "$sdk/check-game.ps1" -Gpu
```

Add a kind: give entities a new look value in C#, add `EcsRenderKind.WhereField(...)` in `GameWorld.Bridge`, and
`ecs.define(<index>, ...)` in the page. The bridge and its limits: the SDK's `docs/js-backend.md`.
