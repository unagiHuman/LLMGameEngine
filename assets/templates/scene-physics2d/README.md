# Physics2DStarter

固定XYのCircle／Box／Capsule、移動床、Trigger、直立Characterを使う独立DLL例。EngineのProjectReferenceは0。`Program.cs`／`Physics2DLabWorld.cs`／`Physics2DSamples.cs`／共有`Png.cs`の4fileで、既存Sprite／Camera2Dと日本語UIへ接続する。契約／検証と進捗。

←／→で移動、SpaceでJump、Pで停止／再開。WASD・右drag・wheel・QEでCamera移動／zoom／回転。F5でPhysics／Sprite／Camera保存、F9で読込、F10で終了。青は平行移動床、黄色と緑はActorだけを対象にする非blocking Trigger、赤は壁。形は32pixel/mの検証用Spriteで、物理寸法と一致させている。


Generate: `new-game.ps1 -Template scene-physics2d -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.
