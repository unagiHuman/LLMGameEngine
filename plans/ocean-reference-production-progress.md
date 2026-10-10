# 水平線・沿岸波頭・波頭泡の制作進捗

2026-10-10、10.85。ユーザーの「優先順位の高いものから順に実装」に対応する。[参照差分レビュー](ocean-reference-gap-review-2026-10-10.md)の1〜3を先行し、[制作契約](../spec/ocean-reference-production-v1.md)へ接続する。既存10.84の泡History・物質座標・変形を再利用し、ゲーム側の公開C#だけを変更した。エンジンDLLは10.84で受理済みのProduct-live-v2を再利用し、全root Buildや成功済みsuiteは繰り返していない。

## 実装

1. 既存のSky／Cloud Color Passへ、同current FFT・Sky／Sunを使う遠景海面を追加。近景の有限外周の先にも海を表示する。現在はclear背景のray近似で、実Geometry／Depth／SSR／Motion／水中の広域化ではない。既存7島instanceはReferenceだけ左の岬5piece＋右2島へ組み替え、中心の海を開けた。Mesh／Material／Textureとinstance数は増やしていない。
2. 沿岸のhard clipを滑らかなcrest／trough非対称profileへ変更。同じ高さ・勾配・固定world時間微分をcontact、Film、Geometry、Motion、実頂点参照の集光へ接続した。FFT方向軸は岸法線寄りへ調整するが、一方向進行・前傾・overturning solverは追加していない。
3. 新profileの正の高さ・傾き・浅い水厚・contactから泡源を追加。従来の圧縮／水際／event源と合成し、既存Material foamの蓄積・年齢・輸送・伸長／穴／消散へ渡す。固定泡RGBの照明はB3の残務。

`run.ps1 -CoastalQuality Reference|Legacy`と`TIDAL_COAST_QUALITY`で選ぶ。ReferenceはSurfaceの既定、Legacyは旧recipeを残す。Underwaterは既存の平均平面構成を使う。高い・広いRunup Camera、ClearDay青空、既存の24作者Pass／4History、上限と保存schemaを維持する。

## 候補と失敗原本

- workspace初回CPU Compileは遠景のFloat2 Dot型不一致で拒否。既存Float3 Dotへ修正した。
- [stage-v2](../artifacts/ocean-reference-production/stage-v2/freeze.json)／[preview-v2](../artifacts/ocean-reference-production/preview-v2/live.json)は座標semanticの暗黙混在で受理0／描画0。distance計算を宣言したNative内へ移し、Color実行のCompute Stageへ合わせた。Review途中の「ColorはFragment」という指摘は誤りで撤回済み。
- [stage-v5](../artifacts/ocean-reference-production/stage-v5/freeze.json)／[preview-v5](../artifacts/ocean-reference-production/preview-v5/live.json)は実120Present成功。最初の遠景はbilinear cell微分による反射の筋が目立ったため、制作品質の最終候補にしない。
- [stage-v6](../artifacts/ocean-reference-production/stage-v6/freeze.json)／[recording-v6](../artifacts/ocean-reference-production/recording-v6/live.json)は追加のprefilter Cubeを使った候補。Cook24は成立したが、統合Deferred Render Graphで`GRAPH_BOUNDS`となり受理0／描画0。個別Shaderの資源上限だけでは統合Graphの成立を保証できない。Discovery76/76、cleanupFailureなし、未回収報告なし。失敗constructorのproducer回収台帳は空であり、全Native回収件数の認証へ読み替えない。
- [stage-v7](../artifacts/ocean-reference-production/stage-v7/freeze.json)は周期近傍12tapから連続した法線を補間し、40〜160mで平坦化する。追加Cubeを取り除き、既存Skyの5方向・正重みfilterへ交換した。16FFT readsとSky5sampleは背景評価時だけ。GGXの厳密な畳み込みや実Geometry微分とは区別する。720frameは受理したが、表示泡の模様が大きく弱いためさらに制作した。
- [stage-v8](../artifacts/ocean-reference-production/stage-v8/freeze.json)は泡表示を強めたが、白い塊が大きすぎるため最終の制作品質にしない。[stage-v9](../artifacts/ocean-reference-production/stage-v9/freeze.json)でpatch tile1.2m／bubble tile.6m、柔らかいcoverage応答`1-(1-c)^1.7`へ変更した。v7／v8／v9／最終v10の末尾泡atlasは全byte同じSHAで、蓄積量や寿命を変えて白くした変更ではない。
- 最終は[stage-v10](../artifacts/ocean-reference-production/stage-v10/freeze.json)／[recording-v10](../artifacts/ocean-reference-production/recording-v10/live.json)。左の岬と右2島を同7instanceの通常Scene Geometryで制作した。Legacyの旧7島の配置と順序は残す。

集計器初回の[preview-summary-v5](../artifacts/ocean-reference-production/preview-summary-v5/summary.json)は空resources keyを異常とした誤判定6件。実IRの省略契約に合わせて修正し、[別名の再集計](../artifacts/ocean-reference-production/preview-summary-v5-corrected/summary.json)を保存した。既存失敗原本を上書きせず、Native32／nodes4096／resources8を維持する。

## 実描画と容量

[実1920×1080画面](../artifacts/ocean-reference-production/recording-v10/consumer/aureole-720.png)／[12秒の実録画](../artifacts/ocean-reference-production/recording-summary-v10/preview.gif)／[最終集計](../artifacts/ocean-reference-production/recording-summary-v10/summary.json)／[泡の明示診断](../artifacts/ocean-reference-production/tensor-summary-v10/tensor-summary.json)。GIFは実PNG60枚を960×540／200msで符号化し、補間していない。5fpsのCaptureは表示FPSの測定値ではなく、loopの境目を連続する波として認証しない。

| 項目 | 最終結果 |
|---|---|
| 製品と入力 | 10.84の受理済み19製品をhash照合し再利用。16C#＋6manifest＋wrapperの23入力を凍結、Source SHA `f385577a15c289113d5c93dc45dd85db7750437478cb57b303e2d7b08c157adf` |
| CPUと影範囲 | stage-v10 Reference／Legacy Inspect passed。岬追加前Referenceの79.2705×68.2357×52.8152mから79.8231×67.7951×52.8152mへ。幅約0.70%増、Camera初期Eye(-2,6,15)mを保持 |
| CookとGraph | 作者24Pass／4History。遠景Composite Native24／nodes329／resource6、全Shader最大32／3256／8、統合Graph受理 |
| Presentと転送 | producer1920×1080、共有Swapchain1440×810へscaleし720実Present、Camera719変更。通常画像readback0／CPU画像転送0 |
| 明示readback | 最終720後のみ256×128×RGBA32Fの泡atlas524,288bytes、全float finite。coverage最大.776225、平均.103444。これは最後のstate診断で、全frame／全GPU fieldの有限性認証ではない |
| 回収 | producer800/800、Discovery76/76、consumer25/25、NT／export9/9、outstanding0／ALC0。failure／cleanupFailureなし |
| 黒画素と見た目 | 選択8／360／720の全画面・ROIのmaxRGB≤5は0。海の連続表示、左岬、波頭／泡の変化を目視。pixel黒0を参照画質の合格へ置き換えない |
| 初回待ち | 84.195秒、うちC# Compile約1.093秒。Cook／asset／Renderer準備は残る。瞬時の起動としない |
| 最終性能 | NoProfile。warm30後、Capture以外632frameのDraw wall中央値20.5686ms／p95 25.6467ms。Capture隣接の影響を除去した比較ではなく、安定60未達 |
| native容量 | 診断込みpeak860,223,744bytes（約820.37MiB）。末尾tensor用readbackを含む。保存8MiB／全Scene ownedは再認証していない |

中間preview-v5のProfileではwarm非Capture89frameのGPU stage合計中央値15.33552ms、Draw wall19.1329ms。最終のfilter・泡表示・岬は異なるので、最終GPU時間や改善率へ読み替えない。GPU spansは共有copy／Presentを含まない。

実画面では外周の板は目立たなくなったが、水平線付近の広い灰色帯、岬の丸い岩形状と単調な素材、泡の固定色と薄い形、崩れる波頭の弱さは残る。今回の成果を参照映像の同等品質と扱わない。水際3周期の厳密なcountや低いCameraの比較は今回行っていない。

再実行はcanonical `assets/showcase/tidal-cove/run.ps1`を使い、`-SourceDirectory artifacts/ocean-reference-production/stage-v10/source`、受理済みProduct／ShaderDirectoryと、[run-conditions.json](../artifacts/ocean-reference-production/recording-v10/run-conditions.json)の明示設定を渡す。凍結wrapperは出所保存用で、artifact内から直接起動しない。継続制作は通常のゲームSourceを編集し、比較用の凍結Sourceは編集しない。`Reference|Legacy`はwrapperの`-CoastalQuality`とSource Inspectに接続済み。

## 次と品質の残り

この工程は参照差分1〜3の限定制作で、項目全体の品質受入ではない。低い視点の比較、3周期を含む水際の時間評価、波の前傾とまとまった砕波、岬・岩壁の制作は継続する。遠景のDepth／first-hit／反射ray Cloud／Motionや一般Camera追従LODも別工程。

次は低いCameraで波頭と水際を評価し、前傾・白波の輪郭を整える。今回泡の状態は存在するが固定RGBのmixが質感を制約するため、B3の共通光学profile、同Sun／Sky／Shadowを受ける泡radiance、波頭厚さを明示した透過光へ接続する。岬・浅瀬素材・集光、空と雲の品質、連続水中、sprayを順に進める。24Pass／4History、既存8MiB保存・256MiB各予算を維持し、保存失敗の上限を今回完成扱いしない。一般参照品質、長期安定60FPS、SDK／NativeAOT／他Targetは未認証。
