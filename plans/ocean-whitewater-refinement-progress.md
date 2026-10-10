# 白波の破断・実形状と水膜境界の制作進捗

2026-10-10、10.88。ユーザー依頼「泡の細かな砕け方・体積と、水膜境界の筋」に対応する。[制作契約](../spec/ocean-whitewater-refinement-v1.md)／[前工程10.87](ocean-water-lighting-progress.md)。

## 実装

- 発生直後と輸送済みの泡をそれぞれ細部処理してからunion。生のcoverageが穴を埋める構造を修正し、22.5cm／2cm程度のatlas細部と年齢・変形・footprintを使う。
- 既存8cm上限の実白波形状へ3方向の丸いlobes、同clock・world勾配・rateと積微分を追加。Sun／Skyには有界な空洞遮蔽近似を接続。
- Reference Filmを`.14/.01/.06m`へ調整し、Geometry／Colorの選択を統一。追加shellの水深supportは`.14〜.34m`へ移す。
- CoastSunの水際・海・青空・太陽の構図、24作者Pass／4Historyと既存予算を維持する。

## 初回候補と修正

初回は19エンジン製品を[受理済み10.87](../artifacts/ocean-water-lighting/stage-v6/freeze.json)から完全再利用し、CoastalRecipe／Pipeline／Moduleの3game入力だけを変更した。[stage-v2](../artifacts/ocean-whitewater-refinement/stage-v2/freeze.json)は24入力を凍結した。[CPU Inspect](../artifacts/ocean-whitewater-refinement/inspect-coastsun-v2.json)はCompile1.299秒、error0、Source SHA`394050034f01279d6283fdb55850675ba7befc23ab6017b20da2804aedfed7f2`でpassed。stage-v1は診断の説明修正前のsnapshotでGPUには渡していない。

[泡の独立数式14項目](../artifacts/ocean-whitewater-refinement/foam-breakup-checks.json)と[実形状の微分v2](../artifacts/ocean-whitewater-refinement/lobe-geometry-checks-v2.json)はpassed。後者は2400空間／時間条件、600正Jの水平map、300の薄膜zero条件で最大有限差分誤差3.60e-9。独立doubleモデルをGPU／f32／画像品質の認証へ読み替えない。形状v1はFilm support変更前の原本として保持する。

[初回実表示](../artifacts/ocean-whitewater-refinement/recording-v2/live.json)は360Present／通常転送0・回収、[集計150項目](../artifacts/ocean-whitewater-refinement/recording-summary-v2/summary.json)はpassed。しかし実frame360に緑の三角wedgeが残ったため、水膜の画質改善を受理していない。Colorでactive=falseのとき未処理のprimary水Materialへ戻る経路を確認し、明示背景選択APIを追加した。既定false／構造診断／eager数値guardを保持する。通常ColorのRGB選択だけで、Depth等を背景へ差し替える処理ではない。

新しい2helperだけを受理済み231 Vulkan SourceからBuildした。初回Build手順v1は3helper前提の件数検査が残っていたため、Compile前に拒否された。失敗receiptとscript原本を保持し、件数を明示authorized集合へ合わせた新v2へ分けた。旧API66項目や旧全suiteは再実行していない。

## 最終Sourceと製品

[Vulkan Build v2](../artifacts/ocean-whitewater-refinement/vulkan-build-receipt-v2.json)は231入力のうちAppearance／Authoringの2helperだけを変更、Compile42.33秒／警告0／error0。他17製品は10.87とhash一致。[stage-v3](../artifacts/ocean-whitewater-refinement/stage-v3/freeze.json)の24game入力は変更3入力、[CPU Inspect](../artifacts/ocean-whitewater-refinement/inspect-coastsun-v3.json)はCompile1.306秒／error0でpassed。Source SHA`8428187377b194cf1e7064ec87e59ff290e185af1f461a8920845ae9cb7b567b`。

[Film独立解析](../artifacts/ocean-whitewater-refinement/film-boundary-checks.json)は同Terrain／97格子・局所平水面の1314ケース／41467共通点。法線と三角面の角度差最大22.37→12.64°、高さ差最大47.37→41.65mm。一方RMS高さ10.76→14.39mm／法線3.91→4.42°は悪化しており、全面の精度向上とはしない。FFT・choppy・実GPUではなくbinary64の解析である。

[背景選択のfocused v3](../artifacts/ocean-whitewater-refinement/boundary-verified-v3/report.json)は14項目（CPU8を含む）がpassed。[実旧baseline v2](../artifacts/ocean-whitewater-refinement/boundary-baseline-cpu-v2/report.json)のordinary／shared・既定／falseの4構成とSignal／Color IR・HLSL・Uniformが完全一致。trueでもSignalと有効水面を保持し、診断true／falseのIRも一致。小GPUの1056画素でfalseの元water RGB、trueの実water-excluded背景を全RGBAで1e-5以内に照合した。背景は960bottom／96clear画素であり、一定底色だけを期待しない。不正NaN coverageをinactiveでも厳密にCOLOR_PASS_NONFINITE_RESULTで拒否、旧save／画像／revisionを保持。通常転送0、Discovery76/76・5owner各201/201、live0／allocation0。旧API66項目は繰り返していない。

検査fixture v1はshared callbackの既存OutlineComputeValidation漏れでschema拒否、v2は底のgeometryがfootprint全域を覆うという誤った一定色oracleで失敗した。fixtureだけを直し、実除外背景のtensorを同画素で比較するv3と失敗原本を区別する。エンジン／game Source／製品は変更していない。

## 最終実表示

[実run v3](../artifacts/ocean-whitewater-refinement/recording-v3/live.json)／[条件](../artifacts/ocean-whitewater-refinement/recording-v3/run-conditions.json)／[集計153項目](../artifacts/ocean-whitewater-refinement/recording-summary-v3/summary.json)はpassed。最終stage-v3とproduct-live-v2を使い、1080p producer／共有1440×810 scaled360Present、Camera359変更、通常画像readback／CPU画像転送0、正常回収を確認した。24作者Pass／4History、Native32／nodes4096／resources8の既存上限を維持する。

[frame180](../artifacts/ocean-whitewater-refinement/recording-v3/consumer/aureole-180.png)と[frame360](../artifacts/ocean-whitewater-refinement/recording-v3/consumer/aureole-360.png)で、拒否された水面に元water Materialが露出する緑の三角wedgeの解消を確認した。水際・海・青空・太陽の構図を保持する。一方、粗い三角格子とFilmの境界には細い灰色／砂色の筋が残り、広い視点の白波もまだ斑点状に見える。微細な穴と8cm以内の実lobesを追加したことを、連続した砕け波や参照品質の完成へ読み替えない。[6秒の実録画](../artifacts/ocean-whitewater-refinement/recording-summary-v3/preview.gif)は実PNG30枚、5fps、960×540で、frame補間は行っていない。

warm30とCapture frameを除いた302件のGPU stage中央値18.383376ms／p95 19.371264ms、Draw wall中央値22.45575ms／p95 28.1485ms。GPU queryは共有publication copy／Presentを含まず、Capture近傍の影響は残る。安定60FPSは未達。前工程10.87の別runは17.795232ms／21.48555msであり、今回の費用増加を単一変更に帰属する厳密pair比較ではない。初回Presentまで107.840秒かかっており、初回候補準備の待ち時間も継続する。

[末尾泡field](../artifacts/ocean-whitewater-refinement/tensor-summary-v3/tensor-summary.json)の131072 floatと[末尾集光map](../artifacts/ocean-whitewater-refinement/map-summary-v3.json)の65536 floatは全finite。泡coverage最大.848527、集光の有効点10703／16384・残差最大7.688224cellで既存8cell未満。これは末尾fieldの確認であり、全frame有限性や除外光束の保存を証明しない。[completion](../artifacts/ocean-whitewater-refinement/completion.json)へ今回の限定Source／製品／結果を照合して保存する。

## 限界

今回の体積表現は実頂点の厚みと多孔質照明の近似。輸送した泡尾部の体積、内部ray march、離れたspray、保存型砕波solverは未実装。背景選択はColorだけで、Depth／Normal／ObjectId／Motionのgeometry除去ではない。水際の法線・三角面の不一致と屈折fallbackの色差は実画像から区別する。次は泡尾部の厚み・より自然な破断とspray・複数周期の時間品質、その後B4の一般格子／LOD。参考品質、安定60、遠景Depth・Motion、完全owned8MiB、全root／SDK／NativeAOT／他Targetは継続する。
