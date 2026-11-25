# Three.js G7 のビュー描画

## 区切り 1

`ForwardScene.Views`、`RenderSceneFrame.WithViews` と `SceneDraw.Views` から `RenderViews` を宣言する。ビューは宣言順に独立したカメラ定数とアタッチメントで描き、主ビューと影を共有する。既定の出力は線形 RGBA16F。標準材質の色マップ、GLSL の名前付き色・深度、および `ColorSampleBinding.RenderViewInput` に接続できる。詳細は [SDK の作例](../eng/binary-sdk/examples/render-views/README.md) を参照。

Scene JSON の追加ビューは schema 17。既定の追加ビュー予算は4ビュー、各辺2048、論理容量128 MiB。Windows HDR Forward の同期経路で実行し、循環、予算超過と WebGPU を診断する。GPU2、MSAA、Deferred、現在の SceneColor／SceneDepth に依存するラスターパスとの併用は対象外。

検証画像、既存画像のバイト比較、計測、統合と公開情報は共通ルートの `artifacts/threejs-render-views/report.md` に記録する。平面鏡、GPU cube と prefilter、viewport 合成の進捗も同じ報告を参照。

## 区切り 2

`RenderPlanarReflector.View` が追加ビューを作り、反射カメラの三角形の向きと斜めの近クリップ面を設定する。`TextureProjection` は鏡面で使う同次 UV を返す。鏡面と自身の読み手は対象ビューから外れ、背面と画面外の理由は `InspectRenderViews()` に出る。鏡を含む Scene JSON は schema 18。

## 区切り 3

`RenderViews.ForCube` で GPU に6面を撮影し、GLSL の `samplerCube` に接続する。`ForwardEnvironment.FromScene` は同じ cube を GPU で畳み込み、標準材質の拡散環境光と粗さ別の反射に使う。既定で1面128、明示 DeviceBudget で512まで。`Update: false` は最後に完了した同じ大きさと設定の cube を読む。保存は schema 19、GPU 画像の取得は `ReadRenderCube()` の診断から行う。

## 区切り 4

`RenderViews.ForOutput` の追加カメラを、出力のピクセル viewport と scissor へ宣言順に描く。色の後処理と UI は共有し、撮影した深度・ObjectId は出力の最前面に対応する。`InspectOutputViews()` が各矩形、カリングと GPU 確保量を返す。保存は schema 20。
