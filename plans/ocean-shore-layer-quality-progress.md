# 水際の白板の切り分けと輸送泡の表示密度

2026-10-10、10.94。[制作契約](../spec/ocean-shore-layer-quality-v1.md)／[参照画質の制作順](ocean-reference-appearance-plan.md)。10.93の広い白い面を、泡・水膜・反射へ切り分け、輸送泡の表示をGeometryの密度・年齢coreに合わせた。公開C#の制作変更で、Engine Buildは行わない。参考品質と第1工程全体は未完成。

## 実画面から選んだ修正

公開Color／Buffer／Depthから同View・同clockの診断を組み立てた。`-ShoreLayerDiagnostic Layers`はRに最終Signalの泡coverage、Gに現在描画位置と正確な地形によるFilm coverage、Bにsurface coverage・非泡率・IOR1.333 Fresnelを掛けた反射luminanceの`L/(1+L)`を表示する。MotionがSignalをaliasする前に読む。診断はAir／Temporal／Lensを省き、実19Pass／2History。通常Noneは既存24Pass／4Historyを維持する。表示PNGにはTargetのTone／FXAAが含まれるためraw tensorや光量の定量測定ではない。

[12秒の診断](../artifacts/ocean-shore-layer-quality/diagnostic-v2/consumer/aureole-720.png)では手前の広い流線状の白板が泡channelと重なり、中央のglintには反射も見える。水膜反射だけを薄くする候補は採用せず、stored泡のappearanceを変更した。全白画素の寄与率をPNGから計算したわけではない。

stored coverageを`q`、保存mean ageを`a`とし、既存tail Geometryと共通の`F=1-S(1.5,8,a)`を使って、detailに渡すcoverageを`(q*F)^2`へ変更する。Gradient／Meanの両経路で公開recordの`with`と型付き演算を使う。侵食閾値もこの有効coverageに従うため、薄い尾部が密な白いsheetとして残りにくくなる。Geometry側のcontact envelopeと画素側の表示depthは別で、頂点／画素の同値や全支持一致の証明ではない。

History・source・fresh瞬間泡・物質座標・deformation metrics／confidence・旧age opacity・表示depth・Geometry・Reflectionを維持する。濃い出生泡を一律に消す調整ではなく、現在stored stateから作る見た目の政策である。Legacyの制作経路へ適用しない。

[同sequence比較GIF](../artifacts/ocean-shore-layer-quality/comparison-v1/comparison.gif)は左10.93／右10.94、sequence12〜720の実PNG60組、5fps／12秒。[通常→診断→修正の12秒比較](../artifacts/ocean-shore-layer-quality/comparison-v1/layer-comparison-720.png)も保存した。大きい白板は薄く欠けた尾部へ変わり、Sun glintは残る。輪郭の自然な破断とFilmの横筋は残り、泡の完全立体化や参考映像への到達とはしない。時間方向の生成・補間はなく、5fps録画を表示FPSや60fpsのちらつき解消へ読み替えない。

## 凍結と狭い確認

最終[stage-v4](../artifacts/ocean-shore-layer-quality/stage-v4/freeze.json)は24game入力／16C#、10.93基準からPipeline／Module／run.ps1の3file変更。受理済み10.91 Engine／Live全19製品を完全再利用した。旧成功CPU／GPU suiteの再実行や全root Buildは行わない。[通常Inspect](../artifacts/ocean-shore-layer-quality/inspect-shore-v4.json)はCompile1281.5571ms・error0、[Legacy Inspect](../artifacts/ocean-shore-layer-quality/inspect-legacy-v4.json)もerror0。LegacyのGPU画素同値を今回再認証していない。

診断初回stage-v1はRenderColorへ存在しない`.Value`を使いCS1061でCompile失敗した。[失敗原本](../artifacts/ocean-shore-layer-quality/inspect-diagnostic-v1.json)を保持し、参照型のhandleをそのまま渡してstage-v2で修正。最終制作はその診断と別のstage-v4である。旧原本・凍結入力を上書きしない。

[Cook差分](../artifacts/ocean-shore-layer-quality/cook-delta.json)は実変更が`waterSignalMain`だけであることを確認した。nodes978→993、Native32／resources7、静的Sample読取30を維持。resource宣言・Native定義と読取種別／resource別回数が一致し、他IR・生成Source／SPIR-Vは一致。最大nodes3256／Native32／resources8を維持する。これは静的照合で、実GPUの動的fetch数や高速化の証明ではない。

| 実行 | 診断stage-v2 | 通常stage-v4 |
|---|---:|---:|
| GPU完了／共有Present | 720／720 | 720／720 |
| Camera変更 | 719 | 719 |
| producer／Swapchain | 1920×1080／1440×810 scaled FIFO | 同左 |
| 通常画像readback／CPU転送 | 各0bytes | 各0bytes |
| Pass／History | 19／2 | 24／4・世代1 |
| 明示PNG | sequence8／360／720 | sequence8と12刻み |

[診断summary](../artifacts/ocean-shore-layer-quality/summary-diagnostic-v2/summary.json)／[通常summary](../artifacts/ocean-shore-layer-quality/summary-shore-v4/summary.json)はpassed。summaryやCookの内部照合件数を機能テスト数へ合算しない。終了時の各producer／consumer／共有handleは回収済み、未回収0。通常native peak859,700,048bytesは10.93と同じ。両runはNoProfileで、新GPU時間・60FPSを主張しない。既存10.93の約20msと初回Cook待ちの残務を維持する。

[completion](../artifacts/ocean-shore-layer-quality/completion.json)に選択入力と19製品、実run・Cook差分・比較を限定照合する。並行VFXや全workspace sourceと凍結Engineの一致、SDK／NativeAOT／他Targetはこの照合に含めない。

## 再現と次

workspaceの`assets/showcase/tidal-cove/run.ps1`へfresh OutputDirectory、SourceDirectory=`artifacts/ocean-shore-layer-quality/stage-v4/source`、ProductDirectory=`artifacts/ocean-lod-filter/build/product-live-v2`、ShaderDirectory=`artifacts/ocean-quality-q1/fixed-shaders/a`を渡す。その他は[通常run条件](../artifacts/ocean-shore-layer-quality/shore-v4/run-conditions.json)。診断原本はstage-v2 SourceDirectoryと`-ShoreLayerDiagnostic Layers`、CaptureEvery360を使う。凍結wrapperを移動先で直接実行しない。

白板の原因切り分けとstored tailの表示修正は一区切り。次の主制作は空・雲の積分帯と輪郭、Sunに向いた縁の照明を優先し、その後に太陽反射を仕上げる。泡の自然な崩れ、Filmとterrainの異なる三角による境界筋、薄い先端のbirth／relief支持差、複数遡上周期の品質は第1工程の残務として保持する。参考品質、一般砕波／cohort、遠景Depth／Motion、完全owned8MiB、安定60、初回Cook待ちと他Targetを完了扱いしない。
