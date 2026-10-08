# Tidal Cove — 公開C#で組み立てる海の統合Scene

標準C#のScene／Material／Shader／Pass／Resource／Historyを使うゲーム側の制作例。エンジン内部に海専用の描画分岐を追加しない。

参照動画の品質には未達。機能の有無だけで画質完成とせず、[参照品質ロードマップ](../../../plans/ocean-reference-quality-roadmap.md)の主波・沿岸運動・泡・光学・素材／景観・連続水中視点の制作と動画評価を進める。現在の設定の`MaximumAmplitude`は実際の波高ではなく安全包絡の上限である。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1
pwsh -File assets/showcase/tidal-cove/run.ps1 -Mode Underwater
```

Spaceで停止／再開、Cで1920×1080の明示Capture、Escで終了。C#ファイルを保存すると完全候補をCompile／検査して交換する。失敗した候補は旧Sceneを保持する。通常表示は別processのGPU共有画像を使う。ウィンドウは1440×810へ縮小表示し、Captureとproducerの描画は1920×1080。

`Scene.cs`で地形・岩・桟橋・Camera・同SourceのSky／Sunを定義し、`Pipeline.cs`でFFT、深度による波減衰、有限wake、world泡、屈折・水深の色、反射、旧頂点Motion、packed Surface／HDR Temporalを接続する。`Module.cs`が公開Live契約を実装する。

10.58はFFT64、Sky／Specular16、Diffuse8、疎密と消散のある岸泡、8方向の細波法線と太陽のきらめき、confidence付き屈折を使う。細波は反射・屈折・Fresnelで同じ関数と時刻を共用する。雲は同じ密度から作る再利用照明LUT、半解像度16stepの可視輸送、反射の8step評価。太陽の2048 Shadowを岩／桟橋等へ接続する。[公開水面制作の契約](../../../spec/water-surface-appearance-v1.md)を参照する。

10.59の海上構成は、泡と湿りを128×128の同じworld field／Historyへ保存する。`BuildCoast`の接触源から濡れを保持・乾燥し、公開Compute→Material bindingで砂の色とRoughnessを両Layerの描画前に変える。24Pass／4Historyを維持する。接触源は現在の波と解析地形の近似で、十分な遡上／引き波は後続。水中構成は従来の材質を使う。[制作契約](../../../spec/material-fields-and-coast-v1.md)と[確認結果・性能の優先順](../../../plans/material-fields-and-coast-progress.md)を参照する。

波／泡／interactionの時刻は`IRenderLiveParameters`から宣言済みPassへ更新する。IR・sample資源・HistoryClockUniform宣言を変更するには完全候補が必要。フレームごとにCookせず、SceneBuilderを保持してObjectのMotionIdentityを維持する。

海上と水中は同じSceneの別制作構成。水中はwaterを除外した同ViewのColor／Depthと平均水面のRGB輸送を使う。変形水面の出口、TIR、caustics、breaking、透明spray、広域clipmapは後続。Cloud独自のTemporal Historyは追加せず、既存4History上限を維持する。

短い計測は次の入口を使う。Profileのログはこの出力directoryにだけ保存し、通常の起動ではProfilerを無効にする。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -Profile -Frames 180 -AnimationStep 0.016666667
```

`live.json`に候補・Pass・History・Camera・host時間・回収、`consumer/aureole-*.png`に明示Capture、Profile時の`profiles/`にGPU時間を保存する。時間計測からCaptureフレームと初期warmupを外す。Present replyはhostが応答を読んだ時刻であり、物理scanoutや長期60FPSの保証ではない。

`-CaptureEvery 3 -Frames 180 -AnimationStep 0.016666667` は3frameごとの診断画像を出力し、波とCameraの短い映像比較に使う。既定は連続Captureなし。録画の画像転送・PNG保存を通常表示の費用と分ける。

owned宣言の保存は `-SavePipeline` の明示要求時だけ行う。保存extentは256×144で、1920×1080表示とは分ける。512KiBの旧上限を維持するため、16step雲などを含む現在の高品質Scene全体はDPVへ収まらず保存要求を拒否する。sourceとCook cacheからのLive起動は可能。大きなShader／Assetを所有するbundleへの保存・compiler-free復元は後続の制作基盤課題であり、保存用に通常Sceneの画質を固定しない。

開発時に既存Buildを明示使用する場合だけ`-ProductDirectory`と対応する`-ShaderDirectory`を指定する。既定起動は現在のworkspaceのエンジンを必要時Buildする。現状・結果は[統合Scene進捗](../../../plans/tidal-cove-progress.md)を参照する。
