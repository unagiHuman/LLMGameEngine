# TweenSceneStarter

公開DLLだけを使うWindows例。青いBoxの移動・回転・scale、緑の棒のQuaternion回転、橙の球のHermite Curve、数値HUDとバーを共通Tweenで更新する。3Compile／0ProjectReference／11engine assembly。


Generate: `new-game.ps1 -Template scene-tween -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.
