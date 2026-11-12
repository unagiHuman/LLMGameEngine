# CameraRigStarter

公開DLLだけを参照するWindows例。Follow／FPS／TPS／Orbit／Top-downと既存Free Cameraを切り替え、SceneGraphのtarget、mouse操作、球ShapeCastによる壁の押し戻し、Camera Rigの保存復元を試せる。3Compile／0ProjectReference／11engine assembly。


Generate: `new-game.ps1 -Template scene-camera -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.

For an input-driven camera, start with `Program.cs.template`: mode 0 uses `FreeCameraController.Update` with WASD/QE and pointer input; the other modes use `CameraRigController.Update` and a `CameraTargetPose`. For a moving scene object, `SceneGame.cs.template` updates the avatar with `SceneGraph.SetLocalTransform`, then synchronizes its renderer instance. Display transforms are presentation state, not authoritative physics. The bounded `--self-test` exercises the modes, movement, save/restore, loss and reacquisition; it does not certify arbitrary input devices or scene quality. Use `find-api.ps1 -Type Engine.Gameplay.Scene.FreeCameraController`, `-Type Engine.Gameplay.Scene.CameraRigController`, or `-Type Engine.Gameplay.SceneGraph` for exact signatures.
