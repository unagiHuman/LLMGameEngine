# 波・泡・光学の公開Shader部品ライブラリ

2026-10-12。[共通海面データと型付き部品の前工程](ocean-surface-components-progress.md)を受け、Tidal Coveの既存式を再利用できる4種の標準C#部品へ移した。[公開API・最小例・制約](../spec/ocean-shader-components-v1.md)を参照する。差分反映・比較Sessionと海の参考画質は、それぞれの進捗を維持する。

## 制作APIとTidal接続

`OceanShaderComponents.CreateDepthEnvelope`は浅水域の高さ・勾配と地形勾配の積微分、`CreateCoverageCore`は泡coverageとそのDerivative、`CreateResidualNormal`は可視Normalの残余勾配、`CreateOpticalMicroSurface`は集光用の仮想位置・signed-Y Normalを生成する。入力・出力は型付きC# recordであり、同じport契約の作者部品へ明示的に交換できる。

Tidalの`ApplyGeometryEnvelope`、`TailCoverageCore`、`DetailNormal`、`CausticSurface`へ接続した。FFT・泡History・clock・footprint・resource読取りは呼出し側が組み立てる。部品内に暗黙のUniform、Input、clock、Native、sampled resourceを追加しない。返された式の再利用と`InspectComponents`による構造確認を使える。定義の再Composeは別の式を生成し、暗黙CSE・DCEは行わない。

旧式の演算順・float32定数・符号方針とDerivative生成を維持する。可視Normalの正Ygateと光学面のsigned-Yを区別する。packed値は固定world X/Z勾配、terrain heightは海面datum0であり、光学面はworld-Y残余の仮想面である。fold接線変形や実ray intersectionへ拡張したものではない。型とsemanticが同じ入力の意味の取り違えはport検査だけでは検出できない。

Catalog v88の水API詳細へ4 factoryと仕様書を追加した。既存の32KiB出力上限、4096node／32Native／8resource、128部品receiptを維持する。公開部品はCompute／Vertex／Fragmentの純算術宣言を受けるが、任意の実Target経路の認証は別に行う。

## 固定製品と新CPU確認

成果物は`artifacts/ocean-component-library-20261012`。Windows CoreCLR Releaseの対象Live製品は`build-v1/products`。Build35.98秒、警告0／error0。全SDK／AOT／他Targetの受入とは分ける。

`cpu-v1/report.json`は新部品だけの46確認passed。移行前helperのnode順・演算・float bits・引数IDと生成Shader Source、独立double参照、signed／正Yの区別、返却式と複数Graphの再利用、明示部品交換、depth／enum／owner／semantic／Stageの拒否を確認した。Caller情報が移動するためSourceSpanを比較から除き、canonical IRやCook keyの同一性とは呼ばない。default Catalog出力は32,662／32,768bytes。旧21／25などの成功済みsuiteは反復・合算していない。

## GPU統合

最終`gpu-v1`／[summary原本](../artifacts/ocean-component-library-20261012/gpu-v1/summary.json)は17確認passed。条件はContinuous／CoastalParametric／Virtual／Spectral／Material、CoastalDay、Sharp／Rendered／Baked／SurfaceMatched、Reflection Temporal。閉泡のCPU変形Motionに必要な完了ownerを維持し、GPU1の描画スレッド、Profile無効を使う。

1920×1080 producer／1440×810共有608Present、Camera607変更、24作者Pass／4Historyを確認した。WorldNormal portへWorldPositionを渡した私有候補は`SHADER_COMPONENT_PORT_TYPE`で拒否し、旧revision1の表示を継続する。元のSourceへ戻したrevision2は`LIVE_DELTA_NO_CHANGE`でRendererを再利用した。復元候補のCook／Compiler起動0、準備中の旧版116frame、Total4009.89ms、Main切替74.18ms。Totalは準備を含み、Main切替は全停止時間を表さない。初回候補68.64秒のうちRenderer準備62.11秒は残る。

通常表示の画像readback／CPU画像転送0。定期Captureは別の診断であり、最後の実PNGは`gpu-v1/live/consumer/aureole-600.png`。producer863／863、consumer25／25、export／NT9／9、process1／1、native live0／allocation0、collectible context残留0を確認した。最終Historyは4本とも世代2。Profile無効なので新GPU時間、速度改善、安定60FPSは主張しない。

使用6runtime製品・16C#入力のhashは`products.json`、GPU入力一致と最終確認は`completion.json`へ保存する。新CPU fixture、公開部品と対象接続Sourceは`fixed-checks`に凍結した。この確認は部品移行と候補拒否／復旧に限定し、海の参考画質・全時刻・全Targetを認証しない。

## 残る工程

今回移したのはresourceを持たない4つの算術部品である。波帯域・泡source／輸送・屈折・雲などの大きな部品への展開、clock／generationの一般snapshot、Consoleの部品診断と比較UI・Session永続復元、実LLM制作課題での成功率・修正回数・完成時間評価は後続。Near集光と低Sunの包絡、泡の密集・孔縁・参照動画品質、GPU負荷と安定60FPSは別の残務として維持する。
