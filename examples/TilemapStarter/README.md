# TilemapStarter

Atlasを参照する800セル・3LayerのTilemapと、fixed gridから生成した床・壁・Triggerを操作する独立DLL例。通常は主領域の約30quadを表示し、離れた768セルの領域へ移動すると最大350quadを表示する。[公開契約](../../spec/tilemap-v1.md)／[検証・残務](../../plans/instant-game-tilemap-progress.md)。

←／→で移動、SpaceでJump、Pで停止。WASD・右drag・wheel・QEでCamera移動・zoom・回転。左clickで現在Layerへ配置し、Xで消去切替、1〜4で素材、Rで90°、Fで左右反転、LでLayerを選択、Vで装飾表示を切り替える。

Gは主壁の右にcellを追加・削除する。Collision設定を変えたときは自動で物理stepを止める。Bで衝突を再生成し、Playerを開始位置へ戻す。開始位置の埋まり・Collider数の超過は拒否するため、配置を修正して再試行する。移動中のPlayer状態を維持する差分交換ではない。

F5でMap／Physics／Cameraを保存、F9で復元、F10で終了。説明・HUD・Input保持は一般checkpointに含めない。

```powershell
eng/verify-tilemap-window.ps1 `
  -EngineProductRoot artifacts/instant-game-tilemap-20261020/runtime-v3 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-tilemap-window
```

`-Runtime NativeAOT`も利用できる。Wrapperは270Presentの自己検査を実行し、実1920×1080の近遠・Camera移動・離れた領域をPNGへ保存する。出力先は新規directory。生成productのDLLをdotnetで、またはNativeAOT exeを、引数`shaders new-output`で起動すると実操作できる。`--self-test`を外す。物理は実経過時間を1/64秒固定tickへ蓄積する。

Sourceは`Program.cs`、`TilemapLabWorld.cs`、`TilemapSamples.cs`、共有`Png.cs`の4file。EngineのProjectReference0、11engine assembly＋Silk2を参照する。新SDKのtemplateにはまだ入っていない。ArtworkはUV／alpha・cell境界を調べるpixel artで、自然画質や60FPSの合格例ではない。
