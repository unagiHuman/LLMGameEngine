# 泡の平均年齢・物質座標の進捗

2026-10-09着手、10-10確認。海制作10.83の作業記録。[公開契約](../spec/foam-material-transport-v1.md)／[海制作ロードマップ](ocean-brushup-roadmap.md)。限定Windows CoreCLR／GPU1の結果を記し、全B2・参照画質・全Targetの完成とは区別する。

ユーザーの「次よろしく。カメラはもうちょい引きで、広い範囲が映るようにして」に従い、B2の年齢・発生地点の輸送とRunup Cameraの後退を対象にする。既存の青空を維持し、Eyeを(-2,4.5,8.5)から(-2,6,15)mへ移す。俯角約16°、FOV54.43°を維持し、Clearwater比較Cameraは別の既存配置を使う。

## 実装範囲

- 公開`BuildCoastMaterial`で2tileのcoverage／clock／wetnessとpremultiplied age／materialを一つのHistoryに保存する。
- 新しい出生と過去の泡を同じmassから混合し、flow停止・反転・source変更に対応する。
- 公開`SampleMaterialCoverage`で運ばれた座標の細部と平均年齢の見た目の消散を制作する。
- EventのCompute readerを6→2 Nativeへ整理して制作予算を確保する。Fragmentは既存経路を維持する。
- Tidal CoveのMaterial／Legacy選択、Inspect、wetness／caustic clock、same-IR clock updateへ接続する。

## 確認

2026-10-10、限定Vulkan v3は229凍結source、警告0／エラー0でBuild。Core／Rendering／Liveは前工程の受理済みDLLを使い、変更したVulkan closureだけを確認した。他の同時作業の追加sourceを混ぜて全root Build合格とはしない。

`artifacts/foam-material-transport/verified-v2/report.json`は104確認（CPU21＋GPU経路83）passed。独立double oracleとの最大差はfield2.59875e-7、material reader1.19209e-7、detail平均5.14225e-8、compact event4.51828e-8。停止／反転／source変更、birth age0／mean moment混合／age cap、同clockの両tile全bit保持、rewind／gap／Camera／epoch／expiry、動的source／flow／detail拒否と旧状態保持を確認した。通常Draw11回のColorRgba／HostMapped／Copiesはいずれも0。5回収観測はcreated==destroyed、live0／allocation0で、同じ観測を重複加算しない。

最初の`verified-v1`はNative式の括弧数67が64上限を超えてCompose失敗。検査をBool Nativeへ分割し、全新式最大57にした。checker-v1の入力拒否4件はBuild後の`SHADER_GRAPH_FROZEN`を拾っており、意図した検査として無効。checker-v2ではfresh Builderと期待する診断コードの厳密照合へ修正し、16拒否すべて一致、FROZEN0を確認した。失敗原本は保持する。

Scene-v1／v2は水ColorのNative32上限でCompose拒否。成分抽出とFilmの高さを型付き演算へ移し、上限を拡大せずSource-v4／Product-live-v3で再確認した。`scene-v3/live.json`は実1920×1080 producer／1440×810 scaled Swapchain、120共有Present／Camera119変更、通常image readback／CPU画像転送0、正常Close。producer802／802、consumer25／25、NT9／9、export9／9、live0／allocation0／outstanding0を確認した。初期RendererまでのShader Cookを含む初回Presentは約92.67秒で、C# Compile約1.063秒と分ける。

実Cook IRはGeometry Native28／448node、Coast31／1023node、反射32／2747node／8resource、水Color32／670node／8resource。24作者Pass／4History、Buffer上限24、Native32／node4096／resource8を維持する。Coastのread／write History、Field、Flowは各524,288bytesで合計2MiB。旧R×R構成に対する論理増は1MiB、追加Pass／Historyは0。

同runのsequence31〜120、90frameのquery合計中央値16.580416ms／p95 18.601696ms、Draw wall中央値19.92595ms、Coast pass中央値.180224ms。native allocationは859,699,392bytes。queryには共有copy／Presentを含めず、Profiling有効・末尾に明示Capture1回の短いrunである。B1とはCameraと構成が異なるため改善率を計算せず、安定60FPSや時間品質の完成とはしない。成功済みB1の全suiteは繰り返していない。

[引いたCameraの実GPU画面](../artifacts/foam-material-transport/scene-v3/consumer/aureole-120.png)。青空、海岸、岩、桟橋を広く映す。現水面の有限格子外周もこの構図では見えるため、B4の広域Geometry／LODは残る。

最終照合は`artifacts/foam-material-transport/completion.json`。229 engine sourceと23 game入力（16 C#、6manifest、wrapper）、凍結Source、実Product、checker、GPU原本をhashで照合した。`source-inspection-v4.json`のSource hashは実Sceneと一致し、Material／field幅256／Eye(-2,6,15)mを確認した。他の同時作業や正式SDKへの反映、NativeAOT／他Target／全旧回帰／CI、全Scene owned8MiB保存はこの認証に含めない。

## 起動と参照

受理済みProductと凍結Sourceを使う入口。`-Frames 0`はCloseまで継続する。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 `
  -View Runup -LightingPreset ClearDay -FoamTransport Material `
  -SurfaceTimeModel Spectral -GeometryDetail Grid -CausticQuality Sharp `
  -CausticSurface Rendered -RefractionBoundary SurfaceMatched `
  -WaterTemporal Reflection -RefractionHeight Baked `
  -ProductDirectory artifacts/foam-material-transport/build/product-live-v3 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -SourceDirectory artifacts/foam-material-transport/source-v4
```

`-FoamTransport Legacy`は同じ制作入口の比較用旧方式。Inspect Sourceは`foamTransport`／`foamFieldWidth`を公開する。現在の全面Catalog追加とLLM制作成功率は別の評価工程。

## 次

B2の残りは速度勾配に応じたstrain・伸長・分裂、material footprintと時間品質の調整。B3の水照明、広域LOD、連続水中、spray／航跡／CPU浮力、完全owned保存8MiB、安定60FPSは既存ロードマップへ継続する。
