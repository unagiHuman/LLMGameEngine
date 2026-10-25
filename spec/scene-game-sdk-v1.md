# Scene用binary SDK profile v1

2026-10-19。[制作基盤49カテゴリ](../plans/instant-game-capability-roadmap.md)で追加したScene／Asset／Primitiveを、従来の[binary SDK契約](binary-game-sdk-v1.md)へ接続する。

## 配布境界

従来のGravity／Physicsに`scene` familyを追加する。直接参照はEngine.Gameplay.Scene／Engine.Rendering.Vulkanの二つに固定し、推移閉包はCore／Contracts／Gameplay／Assets／Gameplay.Scene／Simulation／Physics／Physics.Session／Rendering／Rendering.Vulkanの10 assembly。新しい二つのmoduleを受け入れるのはScene profileだけで、既存profileの固定参照・package検査は維持する。

CoreCLR／NativeAOT用のIL製品、Silk.NET依存、固定package feed、Shader、生成tool、参照Source snapshotを通常の`eng/engine.ps1 sdk build`から出力する。Scene profileはCoreCLRのcode-reload provider／Roslynを要求しない。Source snapshotはBuild入力ではなく、削除された配布物からもゲームを生成・Buildできる。

Sampler version2の既定MaterialをSDK生成時にCookし、`shaders/material-default/`へ保存する。ゲーム実行時はその所有packageをLoadし、元のengine SourceとShader compilerを必要としない。Cook済み物のSource／product／reflection／CacheKey検査は既存MaterialShaderPackageを使う。

## 生成

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template scene-game -Name MyScene
pwsh -File EngineSdk/build-game.ps1 -Project MyScene
pwsh -File EngineSdk/build-game.ps1 -Project MyScene -Runtime NativeAOT
```

templateIdは`scene-game-v1`、template schema10、SDK manifestは従来のschema1。ゲームは10 DLLの閉包をSDK propsから参照し、engine ProjectReferenceを持たない。固定.NET 10.0.401、win-x64、package hash、Native用Windows SDK／既存C++工具という前提は変更しない。

編集するのは生成した`SceneGame.cs`の固定寸法・UUID・Component・姿勢など。PrimitiveSceneは既存の一般剛体とECSを使い、描画はRenderSceneBuilderへ明示同期する。Scene Graph／PrefabとPNG／JPEG／静的glTFの公開APIも同じDLLから使用できる。

## 実行・保存・描画

```powershell
dotnet MyScene.dll --output run1 --steps 256
dotnet MyScene.dll --output run2 --load run1/session.bin --steps 64
dotnet MyScene.dll --output gpu --capture --shaders EngineSdk/shaders --model model.gltf
```

NativeAOTでは同じ引数をexeへ渡す。出力は新規directoryを要求する。ゲームのCPU検査後、既存Sessionを指定tickだけ進め、`MutableRigidSession.Save`のsession.binと状態hashを保存する。Loadは同じ初期lineageのRestoreで、別の独自Solver／保存codecを作らない。保存対象はこのSessionの物理／ECSであり、外部素材・Cameraや任意ゲーム全体の保存を保証しない。

Captureは同じ時刻・素材・光・露出で近遠＋Camera移動12枚を実GPUから取得する。Modelは追加の静的描画で、Colliderを暗黙生成しない。通常起動にShader compileはない。画像はnative256pの診断で、参考画質・1080p・60FPSの認証とは分ける。

## 対応と残務

このtemplateはCLIとGPU Captureの公開入口。汎用の操作Window／Inputは別の[scene-window profile](scene-window-sdk-v1.md)で提供する。Web game host、階層物理Prefab、一般材質map／alpha、任意素材のPhysics binding、全ゲーム状態のScene保存／切替は残る。既存の固定ゲームWindowやWindows専用profileの成功を、Web共通Hostの完了へ拡張しない。

検証は`eng/verify-scene-sdk.ps1`。SDKの非Source payloadだけをcheckout外の短い一時directoryへコピーし、空のconsumer NuGet cache・SDK内feed・engine ProjectReference 0で生成／CoreCLR／NativeAOT Build、保存継続、Compile item、任意の実GPUを確認する。結果と実製品は[進捗](../plans/instant-game-sdk-progress.md)へ記録する。
