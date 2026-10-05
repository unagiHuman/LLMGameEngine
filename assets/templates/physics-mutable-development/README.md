# PhysicsMutableDevelopment SDK7

The development runner explicitly creates `PhysicsMutableProfile.Authoring`:
`physics-mutable-ecs-authoring-v3`, `DEVHOST1/MUTGAME3/RIGSES14`.
The manifest factory names the public class. Its parameterless constructor and
`new PhysicsMutableGame(true)` retain the v2 Joint profile;
`new PhysicsMutableGame(false)` retains the v1 Body profile. Authoring C# must
select the enum explicitly. Legacy saves retain their original profile through
Load, Save, Replay and Reset. A live Console Restore cannot switch profiles.

```csharp
using Generated.__GAME__;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;

var game = new PhysicsMutableGame(PhysicsMutableProfile.Authoring);
const long s = 4294967296;
var plane = EntityId.Parse("79000000-0000-4000-8000-000000000501");
var mesh = EntityId.Parse("79000000-0000-4000-8000-000000000502");
game.Execute(game.PlanePresetCommand(plane, 501), ReloadGameplay.Step);
game.Execute(game.MeshPresetCommand(mesh, 502, ramp: true), ReloadGameplay.Step);
game.Execute(game.BodyEditCommand(MutableScene.ActorEntity,
    new(RigidGeometryKind.Capsule, new(s / 8, s / 4, 0), 2 * s)), ReloadGameplay.Step);
game.Execute(new DevelopmentCommand("step", []), ReloadGameplay.Step);
byte[] complete = game.Save();
var restored = PhysicsMutableGame.FromSave(complete);
```

Console supplies Wall, Flat/Ramp mesh, terrain lifetime deletion/reuse and raw Body
CAS controls. Body input is a JSON string array `[shape,dx,dy,dz,mass]` in raw
integers. The Console captures the selected UUID, slot/generation and old raw
definition; a disappeared or recreated lifetime clears selection. Pose is excluded
from CAS. Only one edit per current Body lifetime may be pending.

The command editor accepts bounded 256KiB JSON. Each command keeps the public
32-argument / 64KiB-per-argument limit. `CreateMeshCommand` records canonical Cook
bytes in two chunks (first at most 65,536 characters; second empty for short
payloads). External paths are absent from the authoritative tape. Inspector shows
raw definitions, Cook hash, bounds and triangle count rather than all vertices.

The generated project opens through `project open --path <project>` for CoreCLR
or NativeAOT. The runner additionally accepts `--game-profile bodies|joints|authoring`
when a fresh owner is needed; loading a save still preserves the saved profile.
CoreCLR Method update and NativeAOT rebuild/restart use the same complete owner
save. Asset-changing GPU candidates keep an independent Renderer until response
and checkpoint preparation succeeds. Shared capture failures and uncertain IL or
publication failures require restarting the Runner.

This profile supports 64 Bodies, 16 Planes, 16 static Meshes, 96 collider bindings,
64 Joint lifetimes and FIFO64 (63 user pending commands). Mesh Cook supports up to
1024 triangles. Plane collision is infinite; its displayed patch is finite.
FrontOnly describes physics sidedness; it does not promise one-sided rendering.
Moving/rotating terrain, layout migration, other targets and long-term performance
are outside this profile.
