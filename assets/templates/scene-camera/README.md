# CameraRigStarter

公開DLLだけを参照するWindows例。Follow／FPS／TPS／Orbit／Top-downと既存Free Cameraを切り替え、SceneGraphのtarget、mouse操作、球ShapeCastによる壁の押し戻し、Camera Rigの保存復元を試せる。3Compile／0ProjectReference／11engine assembly。


Generate: `new-game.ps1 -Template scene-camera -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.
