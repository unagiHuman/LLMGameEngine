# Camera 追従多段格子の制作進捗

2026-10-10、10.90。[10.89 の矩形 Camera lattice](ocean-followthrough-progress.md)に続き、B4の非一様多段cell、同じ連結三角形、現在world readerと前成功Motionを制作した。[公開契約](../spec/camera-heightfield-multiresolution-v1.md)／[六工程ロードマップ](ocean-brushup-roadmap.md)。[completion](../artifacts/ocean-lod/completion.json)はverified。限定Windows CoreCLR／GPU1の結果であり、一般LODや参考映像品質の完成とは区別する。

## 今回の単位

一つの97×97 indexed rectangleを非一様な多段cellへ拡張した。extent64×56mを保ち、最細cellは従来の半分の約 `.333×.292m`、middleは従来基準の約 `.667×.583m`、farは2倍の約 `1.333×1.167m`。parameter UVの境界 `.125/.25/.75/.875` で密度を切り替え、隣接cellは同じ端点を共有する。独立ringやT-junction stitchではない。Position／Normal／UVの32byte ABI、単一Geometry producer、同じ1 NumericHistoryとMotion producerを保つ。

公開 `CameraHeightfieldLatticeDefinition.Lod = new CameraHeightfieldLatticeLod()` で `.5/1/2` の3密度を選ぶ。`ParameterToWorldOffset`／`WorldOffsetToParameter` は同じ piecewise-affine layout の forward／inverse、`CellSize` は最小cellかつ world snap step。`Width-1`／`Height-1` は8の倍数を要求する。旧一様配置は `Lod=null` を維持する。

現在world-rest readerと前成功Motionに同じ非一様layoutを使う。集光source／receiver atlas、terrain、泡の物質座標はworld固定。現在accepted streamのcornerを使い、格子移動をfieldの移動へ混ぜない。新露出stripはMotion Invalidとする。可動corner `[-40,-48]..[-24,-32]`、SnapAnchor `(-32,-40)`、CameraOffset `(0,-14)`を使う有界HeightOnly構成で、floating originやchoppy inverseではない。

## 明示 CameraLod の波面

旧Fixed／CameraHeightfieldと別の明示 `CameraLod` を追加した。Reference Surface／Spectral time／HeightOnlyを選び、Choppiness0。今回の主FFT最小波長は4m、最長24m、同じseed／風／RMS校正を使う。Height／正確なRate／同じcontact・event consumerに同設定を使い、最大cellの軸Nyquist margin1.25に必要な波長約3.333mを満たす線形bandとする。

Geometry detailは明示Virtual。固定格子の1.85m解析detailを粗い外周へ追加せず、Normal／反射／屈折／集光には同じ有限Bands spectrumの要求Pを残す。Geometry detail追加と `A*G` の残余差引きを共に止め、BRDFのlost powerはfull−P²の既存契約を保つ。白波lobes・瞬間shellと現在Coast reliefの実高さは維持する。近景2m FFTと解析heightを局所filterで復活する工程は後続。

[実表示時のInspect](../artifacts/ocean-lod/inspect-lod-v3.json)は選択・cell／extent／cutoff／境界政策を返す。最終実Geometry IRには `tidalGeometryRippleTemporal` が無く、`tidalWhitewaterLobeMode` とCoast relief Nativeを保持しており、Virtualの高さ分離を実Cook結果でも確認した。

その旧Inspectの`whitewaterLobeModeCount=0`はGeometryDetail条件による誤表示だった。別の[CPU診断修正](../artifacts/ocean-lod/metadata-fix-v1.json)と[Inspect-v5](../artifacts/ocean-lod/inspect-lod-v5.json)はpassed、Compile1207ms。countを0→3へ修正し、FFT4〜24m、Virtualでも白波shell／Coast reliefの実高さを保持する説明を追加した。他scalar／metadataは全一致。現在診断Sourceは[frozen stage-v5](../artifacts/ocean-lod/stage-v5/freeze.json)、実表示Sourceはstage-v3／live-v4のまま区別する。差分はModule.cs内`SourceInspection.Describe`だけで、他23game入力とFrame／Compose／Parametersの描画コードは不変。追加GPU runを行わず、既存実IR／current streamの証拠を保持した。

## Source・製品と失敗原本

[Build-v2](../artifacts/ocean-lod/vulkan-build-receipt-v2.json)は受理済み10.89の233 Vulkan Sourceから公開helper1本だけを変更し、232 Sourceを再利用した。Compile24.37秒／警告0／error0。19製品のうちCore／Rendering／Live等17製品を再利用し、全root Buildは行っていない。[最終stage-v3](../artifacts/ocean-lod/stage-v3/freeze.json)は24game入力／16C#、旧stage-v6から6入力を変更した。

初期engine-v1のnested Native式は既存64括弧上限でGPU前に拒否された。[live-v2原本](../artifacts/ocean-lod/live-v2/live.json)を保持し、v2でtyped graphのforward／inverse callへ分けた。Geometry／world readerは各1、Motionは2 Native増、追加Pass／History0で既存容量内へ収め、上限を変更していない。

[live-v3](../artifacts/ocean-lod/live-v3/live.json)はmechanical auditがpassedでも、泡clockの存在でVirtual構成へ固定格子の解析heightが入ったためreviewで受理しなかった。最終game stage-v3は `usesGeometryDetail && clock` を条件にして高さ追加を止め、白波／泡用clockを保持した。[live-v4](../artifacts/ocean-lod/live-v4/live.json)だけを最終受理runとして選んだ。[実製品比較](../artifacts/ocean-lod/detail-fix-product-comparison.json)では実IR21製品のうちGeometry cook-0008だけが変更され、残り20と末尾Coast field binaryは完全hash一致。fixtureのnullable Compile失敗、relocated wrapperのGPU前path失敗もcompletionへ保存し、成功結果へ合算しない。

## 変更した契約の限定確認

- [CPU15](../artifacts/ocean-lod/cpu-v1.json)：3段軸の単調性、forward／inverse、cell境界／Bounds、Camera snapと前成功対応を確認した。GPU17と別scope。
- [GPU17](../artifacts/ocean-lod/gpu-v1/report.json)：17×17の独立fixture。全289頂点のworld-XZ／曲面高さ／world勾配Normal／固定UV、実3段pitchと共有端点を確認した。現在world7queryの実三角形／補間Normalとの差最大2.384185791015625e-7。
- 同GPU17の前成功855画素は独立layout inverse、実旧GPU三角形と前Camera oracleを使い、最大差4.470348358154297e-8。新strip141画素は全Invalid、corner＋clock後も同じNumericHistory世代を維持した。
- 同GPU17にcold Motion、owned cold restore、有限でも高さBounds外candidateの旧save／画面／revision保持、全owner回収を含む。
- 旧 `Lod=null` の実Geometry／Motion CanonicalJsonと生成function.slangは10.89の凍結原本へbyte完全一致。GPU17の内訳であり、旧GPU／過去全suiteを再実行していない。

233 Sourceの選択と製品再利用、CPU15／GPU17、実Sceneの証拠を区別する。全root／SDK／NativeAOT／他Targetの認証へ読み替えず、並行workspaceの全Source一致も主張しない。

## 最終実表示と費用

最終stage-v3／Product-v2、CoastSun＋青空CoastalDay、[live-v4条件](../artifacts/ocean-lod/live-v4/run-conditions.json)／[集計](../artifacts/ocean-lod/summary-v4/summary.json)で確認した。

| 対象 | 最終結果 |
|---|---:|
| producer／共有Swapchain | 1920×1080／1440×810 scaled |
| 実GPU／共有Present | 720 |
| Camera変更 | 719 |
| 通常画像readback／CPU画像転送 | 各0bytes |
| 作者Pass／History | 24／4 |
| 末尾History世代／Frames | 全1／各721 |
| Native／nodes／resources上限 | 32／4096／8 |
| 今回の実node最大 | 3256 |
| warmup・Capture frameを除くquery | 632 |
| GPU stage中央値／p95 | 18.795984／20.004288ms |
| Draw wall中央値／p95 | 22.41445／33.0352ms |
| native allocation | 859,699,680bytes |
| 初回Present | 114.6985581秒 |

GPU stageは共有publication copy／Presentを含まず、Drawはhost wall。Capture近傍の影響が残る。旧runとは波面設定と条件が異なり、速度pair比較にしない。安定60FPSは未達。producer／consumer／共有handleの正常回収を確認した。

[実録画](../artifacts/ocean-lod/summary-v4/preview.gif)は12秒分のclock、5fps／実PNG60枚／frame補間なしの確認用。表示FPS・60fpsのflicker／ghosting解消や参考品質の受理を示さない。[末尾集光map](../artifacts/ocean-lod/map-summary-v4.json)はactive10,710／16,384 cell、最大残差6.105216cellで既存8cell包絡内。[末尾Coast](../artifacts/ocean-lod/tensor-summary-v4/tensor-summary.json)は全float finite、16,384 foam state、coverage最大約.84448。末尾tensorを全frameの有限性proofへ読み替えず、mapの除外光束保存も認証しない。

## 再現入口

workspaceの[`run.ps1`](../assets/showcase/tidal-cove/run.ps1)を使い、`ProductDirectory=artifacts/ocean-lod/build/product-live-v2`、`SourceDirectory=artifacts/ocean-lod/stage-v3/source`、`ShaderDirectory=artifacts/ocean-quality-q1/fixed-shaders/a`を明示する。`GeometryGrid=CameraLod`／`SurfaceTimeModel=Spectral`／`CausticSurface=Rendered`と新しい出力先を指定し、短い試行はFrames8等へ限定する。凍結run.ps1を移動先から直接起動すると相対rootがartifactsへ変わるため使わない。他の最終条件は[live-v4/run-conditions.json](../artifacts/ocean-lod/live-v4/run-conditions.json)を参照する。成功済みmainを再runして後発Sourceを追い続ける工程ではない。

## 次の制作

局所spectral filterと近景細波heightを復活し、producer・全readerのsigned残余と勾配product ruleを共有する。続いてsnap morph、その後に遠景Depth／Motionの連続接続と広域choppy格子へ進む。単一rectangleの密度LODを独立ring stitch／morphや一般clipmapへ読み替えない。

非線形coast／Film／whitewater／reliefのalias、泡の自然な破断、Film三角筋と小型Spray時間品質、参考映像品質、owned8MiB、初回Cook待ち、安定60、SDK／Native／他Targetの残務を維持する。
