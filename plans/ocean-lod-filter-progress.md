# 局所波面 filter・Camera格子連続配置の制作進捗

2026-10-10、10.91。[10.90 の三段密度LOD](ocean-lod-progress.md)に続き、B4の近景解析heightとsigned残余、Camera配置の平滑化を制作した。[公開C#・数値契約](../spec/ocean-lod-local-filter-v1.md)／[六工程ロードマップ](ocean-brushup-roadmap.md)。限定Windows CoreCLR／GPU1のCPU19・小GPU18・実1080p共有360Presentを確認し、一般LOD／参考映像品質の完成とは区別する。

## 今回の単位

単一97×97・64×56mの三段密度矩形は保持する。FFTは全域4〜24mのまま、既存Bandsの有限8解析waveから近景3／中景1／外0modeをGeometryへ配分する。近・中のGaussian／軸Nyquist margin1.25と、現在accepted cornerを中心とする入れ子C2 windowを共有する。

`B=gM*WM+(gN−gM)*WN` からheight・world勾配・固定placementrateを組み、岸envelopeの積微分を含める。producer／Normal／反射／屈折／Coarse・Near集光の残余は同じ `P−A*G` を符号付きで使う。BRDF lost powerはfull−P²を維持し、Geometryと残余を独立powerとして加算しない。既存Film・白波shell・Coast reliefは別の実高さ成分として保持する。

公開 `Tracking=SmoothCell` は最小cellを通過するCamera要求cornerにC1 cubicを適用し、同じindexed rectangleを連続平行移動する。旧整数cellの `Snapped` は独立した旧経路を保つ。world位相・clock・泡物質座標は固定し、現在readerは実vertexcorner、Motionは前成功streamの同world三角形を使う。独立ringやclipmap topologyのmorphではない。

公開Buildに `factory(builder, worldRest, worldCorner)` overloadを追加し、guard済みFloat3／WorldPositionのcornerを作者factoryへ渡す。既存Nativeのparameter-zero callを再利用し、旧二引数factoryのIRを変えない。Geometryは渡されたcorner、Normal・集光readerは現在Retained streamの先頭texelを使い、第二のCPUcorner Uniformを足さない。既存同frame Normal／Footprint共有からReflection／Compositeへ接続する。

`GeometryDetail=Auto` は既存Bands／Renderedの適合条件でGrid、`GeometryTracking=Auto` は明示CameraLodでSmoothCellへ解決する。Virtual・Snappedは明示比較として残す。旧Fixed／CameraHeightfieldの既定TrackingはSnapped。

## SourceとBuild

[最終Vulkan Build-v2](../artifacts/ocean-lod-filter/vulkan-build-receipt-v2.json)は受理済み10.90の233入力からCamera lattice helper1本を変更し、232 Sourceを再利用した。Compile43.45秒／警告0／error0。19runtime製品中Core／Rendering／Live等17製品を完全再利用した。context factory overloadとSmoothCellの宣言・検査を追加し、Backend／ABI／保存schemaと予算を保つ。全root Build／SDK／NativeAOT／他Targetの認証へ読み替えない。

[最終stage-v3](../artifacts/ocean-lod-filter/stage-v3/freeze.json)は24game入力／16C#、10.90の診断修正済みstage-v5から5入力を変更した。最終実表示もこのsource／Vulkan Product-v2を使い、現在の選択描画sourceは実表示後も変更していない。初期stage-v1／v2のCompile失敗とVulkan-v1を最終受理製品へ読み替えない。

## 変更した契約の限定確認

- [CPU19](../artifacts/ocean-lod-filter/cpu-v2.json)：2049 Camera queryの単調・有界SmoothCell、C1endpoint、fractional配置と前成功triangle、近3／中1／外0の独立gain、実9409共有vertexの最大隣接cellに対する支持、局所height／gradient／Hessianのoracle・有限差分、岸積微分、固定placementrate、signed残余閉包、乾いた岸／外支持の正確な0、C2endpointの縮小差分を確認した。9409vertexの確認は非ゼロ線形modeの軸Nyquistであり、window側帯や非線形coast aliasの証明ではない。
- [小GPU18](../artifacts/ocean-lod-filter/gpu-v1/report.json)：64×48 View・17×17矩形の全289実vertexと3密度、fractional current／previouscorner、現在world7queryと実triangleの最大差 `2.384185791015625e-7` を確認した。前成功実GPUtriangle＋previousCameraを独立inverseで対応する896 Motion画素の最大差 `5.960464477539063e-8`、新strip101画素Invalidを確認した。
- 同小GPU18のcold／warm、旧null Geometry／Motion CanonicalJsonとSlangの完全一致、finiteでもbounds外height candidateの旧save／image／revision保持、owned coldと全owner回収を確認した。過去null GPUを再実行していない。

CPU19とGPU18は別scope。実Sceneの[summary154監査](../artifacts/ocean-lod-filter/summary-v1/summary.json)も別scopeであり、合算して大きな受理件数にしない。GPU18は局所海filterの全時間・全画質認証ではない。

## 最終実表示と費用

最終stage-v3／Vulkan Product-v2、CoastSun＋青空CoastalDay、[live-v1](../artifacts/ocean-lod-filter/live-v1/live.json)／[run条件](../artifacts/ocean-lod-filter/live-v1/run-conditions.json)／[集計](../artifacts/ocean-lod-filter/summary-v1/summary.json)を固定した。

| 対象 | 最終結果 |
|---|---:|
| producer／共有Swapchain | 1920×1080／1440×810 scaled |
| 実GPU／共有Present | 360 |
| Camera変更 | 359 |
| 通常画像readback／CPU画像転送 | 各0bytes |
| 作者Pass／History | 24／4 |
| 末尾History世代／Frames | 全1／各361 |
| Native／nodes／resources上限 | 32／4096／8 |
| 実node最大 | 3256 |
| warmup・Capture frameを除くquery | 302 |
| GPU stage中央値／p95 | 18.998432／20.008192ms |
| Draw wall中央値／p95 | 22.4378／27.9276ms |
| native allocation | 859,699,984bytes |
| 初回Present | 120.2171383秒 |

GPU stageは共有publication copy／Presentを含まず、Drawはhost wall。Capture近傍の影響が残る。10.90の記録からnative量は名目304bytes増だが、局所波面・試行条件が異なるため公平な速度pair比較にしない。安定60FPSは未達。producer／consumer／共有handleを正常回収し、mainのerror0／末尾teardownのlive・allocation0を確認した。

[実録画](../artifacts/ocean-lod-filter/summary-v1/preview.gif)は6秒分のclock、5fps／実PNG30枚／frame補間なし。表示FPS・60fpsのflicker／ghosting解消の認証ではない。末尾実画面は青空・太陽・海岸・海・岩・pierを映すが、泡networkと遠方の水平aliasが残る。参考動画品質の受理とはしない。

## 失敗原本

初期stage-v1／v2のゲームCompileは、Float2に対するDot／Composeを現在のtyped APIと誤って組んだため失敗した。最終stage-v3はFloat3worldCornerを渡すpublic context overloadと、実際のFloat3／Float4演算へ修正した。[初期Inspect-v1](../artifacts/ocean-lod-filter/inspect-v1.json)とCompile原本を保持する。最終Vulkan-v2はcontext overloadを含む製品であり、先行Vulkan-v1のBuild成功を最終GPU受理へ合算しない。

[CPU-v1失敗](../artifacts/ocean-lod-filter/cpu-v1.json)は有限幅の左右値の差をwindow discontinuityと誤判定した。engine／game描画Sourceを変更せずfixtureだけを修正し、三つの半減間隔の0幅外挿・有限step反例でC2endpointを確認した。最終CPU-v2は19passed。失敗原本を消さず、raw差と収束を区別する。

最終小GPUとmain表示は一回ずつ必要な契約を確認した。成功済み旧suiteや後発Sourceの全追跡を追加GPUrunへ拡張していない。

## 再現入口

workspaceの[`run.ps1`](../assets/showcase/tidal-cove/run.ps1)から `ProductDirectory=artifacts/ocean-lod-filter/build/product-live-v2`、`SourceDirectory=artifacts/ocean-lod-filter/stage-v3/source`、`ShaderDirectory=artifacts/ocean-quality-q1/fixed-shaders/a` を明示する。`GeometryGrid=CameraLod`／`GeometryDetail=Grid`／`GeometryTracking=SmoothCell`／`SurfaceTimeModel=Spectral`／`CausticSurface=Rendered`と、新しい出力先を指定する。他の条件は[最終run-conditions](../artifacts/ocean-lod-filter/live-v1/run-conditions.json)へ固定する。凍結wrapperを移動先から直接起動せず、workspace wrapperを使う。

## 受理範囲と残務

今回の局所mode係数は解析値の `Geometry+residual=P` を閉じるが、任意地点の解析Gと実triangle interpolationの差は残る。独立reader／Motion oracleは実triangleとの照合であり、一般海の解析G補間誤差の全域評価へ読み替えない。全pixel・全時間の完全な波面一致やalias除去は認証しない。rateは固定world／固定placement。描画filterのCamera追従をphysical contact／foam flowへ入れず、実frame間変化は前成功vertexMotionで扱う。

10.91実装時は次のB4として局所FFT2〜4mと遠景Depth／Motionの接続を挙げた。その後のユーザーの画質指摘を受け、[白波と泡→空と雲→太陽反射の制作](ocean-reference-appearance-plan.md)を優先する。局所FFT2〜4mは反射の制作に必要な範囲へ接続する。広域choppy格子、clipmap stitch／morph、泡・Filmの時間品質、参考映像品質、owned8MiB、初回Cook待ち、安定60FPS、SDK／Native／他Targetは残る。実画面に残る水平alias・泡networkと費用を判断材料にし、一般UE相当品質を今回の機械受理から推測しない。
