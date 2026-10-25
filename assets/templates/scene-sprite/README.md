# SpriteSceneStarter

公開DLLだけを使う4Compile／0ProjectReferenceのWindows例。1枚のAtlasから4Spriteを表示し、XY移動／回転／scale、Pivot、UV Flip、透過の表示順、Texture frame差替え、alpha付き選択と保存復元を試せる。背景は共有Forward hostの実opaque plane、Spriteはworld XYのunlit layer、HUDはその上に描く。


Generate: `new-game.ps1 -Template scene-sprite -Name MyGame -OutputDirectory MyGame`.
Build: `build-game.ps1 -Project MyGame -Runtime CoreCLR` (or `NativeAOT`).
Run the produced DLL/exe with `EngineSdk/shaders new-output [--self-test]`. Omit `--self-test` for interactive play. Only game C# is compiled; SDK sources are optional reference material. See `sources/spec/scene-g4-sdk-v1.md`.
