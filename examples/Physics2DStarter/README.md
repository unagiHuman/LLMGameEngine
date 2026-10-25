# Physics2DStarter

固定XYのCircle／Box／Capsule、移動床、Trigger、直立Characterを使う独立DLL例。EngineのProjectReferenceは0。`Program.cs`／`Physics2DLabWorld.cs`／`Physics2DSamples.cs`／共有`Png.cs`の4fileで、既存Sprite／Camera2Dと日本語UIへ接続する。[契約](../../spec/physics2d-scene-v1.md)／[検証と進捗](../../plans/instant-game-physics2d-progress.md)。

←／→で移動、SpaceでJump、Pで停止／再開。WASD・右drag・wheel・QEでCamera移動／zoom／回転。F5でPhysics／Sprite／Camera保存、F9で読込、F10で終了。青は平行移動床、黄色と緑はActorだけを対象にする非blocking Trigger、赤は壁。形は32pixel/mの検証用Spriteで、物理寸法と一致させている。

```powershell
eng/verify-physics2d-window.ps1 `
  -EngineProductRoot artifacts/instant-game-physics2d-20261019/runtime-v4 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-physics2d-window
```

`-Runtime NativeAOT`も使用できる。Wrapperは既定で180Presentの自己検査を行い、近遠・Camera移動を含む実1920×1080 PNGを保存する。出力先は未作成のdirectoryを指定する。

試遊は生成productの`Physics2DStarter.dll`をdotnetで、またはNativeAOTのexeを、引数`shaders new-output`で起動する。`--self-test`を外すと実入力と実経過時間から1/64秒固定tickを進める。描画dtをそのまま物理stepへ渡さない。

1Character／64Colliderまでの静的・平行移動Sceneに限定する。動的2D剛体、複数Character、Polygon、実行中の構造編集は未実装。公開ShapeCastは既存の近接witnessを保持し、厳密なTOI／面Normalを保証しない。自然画質や60FPSの合格例ではない。
