# SpriteFlipbookStarter

公開DLLだけを使う4Compile／0ProjectReferenceのWindows例。1枚の4frame Atlasから、可変時間の通常Loop、1.5倍速Ping-pong、0.5倍速の有限逆再生を独立して表示する。pixel robotの手足とbobが変化し、隅の色マーカーで実GPUの選択frameを検査する。


Generate: `new-game.ps1 -Template scene-flipbook -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.
