# Tidal Cove — 公開C#で組み立てる海の統合Scene

海上の空気は`AirRecipe.cs`で、同Viewの最前面DepthからRGB大気輸送と低い沿岸mistを一つのHDR Color Passへ構成する。`-AirMode Off`は従来の空気なし、`Physical`は同Sky Sourceの短距離大気だけ、既定`Coastal`は明示の湿気層を加える。普通の澄んだ大気を濃く偽装せず、海面の追加mediumとして設定を区別する。太陽方向・照度・Sky由来ambientを共有する。霞の係数は`MarineExtinction`、厚みは`MarineScaleHeight`／`MarineTopStart`／`MarineTopEnd`から変更でき、Source inspectionで値を取得する。水中・影／光学の診断はこの海上Air Passを通さない。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Coastal
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Physical
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Off
pwsh -File assets/showcase/tidal-cove/run.ps1 -ShadowFilter Interpolated
pwsh -File assets/showcase/tidal-cove/run.ps1 -ShadowFilter Nearest -ShadowDiagnostic -View Runup
```

単一散乱・各8step・有限距離の制作近似。上向きの薄い層や、Camera→水面からさらに反射／屈折先へ進む光路、雲と完全同時のmedium積分は別の品質工程。

10.63は[水際・泡の時間品質とQ4光学](../../../plans/water-time-and-optics-progress.md) / [公開C#契約](../../../spec/water-time-and-optics-v1.md)。`WaterFilmAuthoring`で水膜Geometryとcoverageを連続化し、既存Temporalへ`TemporalAppearanceAuthoring`の色差confidenceを渡す。同Viewの水を除外したLayerから`WaterSceneReflectionAuthoring`のSSRを作り、Sky／雲fallbackへ混合。同じshading Normalの屈折方向をfallback光路へ渡し、砂Materialは既存FFT・地形・同Sun Shadowから`WaterCausticsAuthoring`の局所集光を読む。23Pass／4History、32 Native上限を維持。実GPUの[20秒映像](../../../artifacts/water-time-and-optics/optics-video-v4/preview.gif)。水際の固定格子、泡粒子対応、物理的な光束輸送・参照品質は後続。

10.62は[Q3の泡の伸長・分裂・細部](../../../plans/foam-detail-q3-progress.md) / [公開C#契約](../../../spec/foam-detail-v1.md)。`WaterCoastOptions.ExportFlowField`の現在flowを、owned cellular／bubble Data Textureと`WaterFoamDetailAuthoring`へ接続する。二位相移流・流れ方向のstretch、coverage低下による穴の拡大、明示footprint／Mipで近景細部と遠方平均を構成。水Colorへの明示clear背景合成で23Pass／4Historyにする。`-View Runup`で近景の泡を確認できる。実breaking／spray・水際の格子の角・参照品質は後続。

10.61は[色境界とQ2の初回接続](../../../plans/coastal-runup-progress.md) / [制作契約](../../../spec/coastal-runup-v1.md)。signed三角地形を水面／Coastで共有し、遡上・水膜・引き波・接触flowから泡と湿りを更新する。光学fallbackは海底が欠ける箇所のSky透過を明示した地面の輝度・光路近似へ置き換える。`-View Runup`で浜の出入りを近景確認でき、`-WaterDiagnostic FallbackValidity`などで光学を切り分けられる。24Pass／4Historyを維持。格子の水際・薄膜、細泡／砕波、参照映像の品質は後続。

10.60は[Q0・Q1の初回制作](../../../plans/ocean-reference-quality-foundation-progress.md)。RMS.18mの主波、mip付き素材／岩形状、共通densityの雲と代表Cameraを接続した。色境界や岸の運動などの品質残務を維持する。

標準C#のScene／Material／Shader／Pass／Resource／Historyを使うゲーム側の制作例。エンジン内部に海専用の描画分岐を追加しない。

参照動画の品質には未達。機能の有無だけで画質完成とせず、[参照品質ロードマップ](../../../plans/ocean-reference-quality-roadmap.md)の主波・沿岸運動・泡・光学・素材／景観・連続水中視点の制作と動画評価を進める。現在の設定の`MaximumAmplitude`は実際の波高ではなく安全包絡の上限である。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shore
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Offshore
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Runup
pwsh -File assets/showcase/tidal-cove/run.ps1 -Mode Underwater
```

Spaceで停止／再開、Cで1920×1080の明示Capture、Escで終了。C#ファイルを保存すると完全候補をCompile／検査して交換する。失敗した候補は旧Sceneを保持する。通常表示は別processのGPU共有画像を使う。ウィンドウは1440×810へ縮小表示し、Captureとproducerの描画は1920×1080。

`Scene.cs`で地形・岩・桟橋・Camera・同SourceのSky／Sunを定義し、`Pipeline.cs`でFFT、深度による波減衰、有限wake、world泡、屈折・水深の色、反射、旧頂点Motion、packed Surface／HDR Temporalを接続する。`Module.cs`が公開Live契約を実装する。

10.58はFFT64、Sky／Specular16、Diffuse8、疎密と消散のある岸泡、8方向の細波法線と太陽のきらめき、confidence付き屈折を使う。細波は反射・屈折・Fresnelで同じ関数と時刻を共用する。雲は同じ密度から作る再利用照明LUT、半解像度16stepの可視輸送、反射の8step評価。太陽の2048 Shadowを岩／桟橋等へ接続する。[公開水面制作の契約](../../../spec/water-surface-appearance-v1.md)を参照する。

10.59の海上構成は、泡と湿りを128×128の同じworld field／Historyへ保存する。`BuildCoast`の接触源から濡れを保持・乾燥し、公開Compute→Material bindingで砂の色とRoughnessを両Layerの描画前に変える。24Pass／4Historyを維持する。接触源は現在の波と解析地形の近似で、十分な遡上／引き波は後続。水中構成は従来の材質を使う。[制作契約](../../../spec/material-fields-and-coast-v1.md)と[確認結果・性能の優先順](../../../plans/material-fields-and-coast-progress.md)を参照する。

波／泡／interactionの時刻は`IRenderLiveParameters`から宣言済みPassへ更新する。IR・sample資源・HistoryClockUniform宣言を変更するには完全候補が必要。フレームごとにCookせず、SceneBuilderを保持してObjectのMotionIdentityを維持する。

海上と水中は同じSceneの別制作構成。水中はwaterを除外した同ViewのColor／Depthと平均水面のRGB輸送を使う。海上の砂Materialへ局所causticsを追加したが、変形水面の出口、TIR、水中光路の完全集光、breaking、透明spray、広域clipmapは後続。Cloud独自のTemporal Historyは追加せず、既存4History上限を維持する。

短い計測は次の入口を使う。Profileのログはこの出力directoryにだけ保存し、通常の起動ではProfilerを無効にする。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -Profile -Frames 180 -AnimationStep 0.016666667
```

`live.json`に候補・Pass・History・Camera・host時間・回収、`consumer/aureole-*.png`に明示Capture、Profile時の`profiles/`にGPU時間を保存する。時間計測からCaptureフレームと初期warmupを外す。Present replyはhostが応答を読んだ時刻であり、物理scanoutや長期60FPSの保証ではない。

`-CaptureEvery 3 -Frames 180 -AnimationStep 0.016666667` は3frameごとの診断画像を出力し、波とCameraの短い映像比較に使う。既定は連続Captureなし。録画の画像転送・PNG保存を通常表示の費用と分ける。

owned宣言の保存は `-SavePipeline` の明示要求時だけ行う。保存extentは256×144で、1920×1080表示とは分ける。512KiBの旧上限を維持するため、16step雲などを含む現在の高品質Scene全体はDPVへ収まらず保存要求を拒否する。sourceとCook cacheからのLive起動は可能。大きなShader／Assetを所有するbundleへの保存・compiler-free復元は後続の制作基盤課題であり、保存用に通常Sceneの画質を固定しない。

開発時に既存Buildを明示使用する場合だけ`-ProductDirectory`と対応する`-ShaderDirectory`を指定する。既定起動は現在のworkspaceのエンジンを必要時Buildする。現状・結果は[統合Scene進捗](../../../plans/tidal-cove-progress.md)を参照する。

固定Sourceの比較には`-SourceDirectory <directory>`で、同じ6つのC#とview manifestを持つsnapshotを明示選択できる。条件は`run-conditions.json`、実際のSource hash・表示・回収は`live.json`へ記録する。

CPUだけの波診断は `pwsh -File assets/showcase/tidal-cove/inspect-waves.ps1 -ProductDirectory <current-product> -View Beach -OutputPath <new.json>`。同じ公開Sourceを.NET製品のCompilerで生成し、Compose／Cook／GPUなしでensemble RMS・安全包絡・単位・Source hashを取得する。PowerShell内のRoslynは使わない。未減衰RMS／4σ目安と沿岸の実測波高を区別する。
