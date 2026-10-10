# 近景集光と反射方向Temporal（10.78、限定実装・代表表示確認済み）

2026-10-09。10.77の凍結製品の確認済み397件を新結果へ合算せず、残務の近景集光解像度と視線変化への時間応答を扱う。Product-v3／Source-v3の静止比較と限定契約を確認した。移動時のNear／Reflection品質、最終採用判断と任意の8MiB Save確認は進行中であり、本工程全体の完了とはしない。

## 公開C#の実装範囲

|入口|契約と限界|
|---|---|
|[`ShaderGraphBuilder.FoldRange<T>`](../spec/compute-fold-range-v1.md)|ComputeのFloat／2／3／4、None、同型seed／step、静的1〜2048回。callback1回から非展開GPU loopを生成。index／accumulator／内部値のescape、nested Fold、foreign owner、失敗後のbuilder再利用を拒否。When両方向、保存Scope・SourceMap・finite検査、明示Target能力を維持。使用時のみIR29。|
|[`GridSplatAuthoring.BuildTiled`](../spec/grid-tiled-splat-v1.md)|同extentのCoarse／Nearを横並びmapping／density atlasへ生成。callback1回へlocal UV・tile・world origin／size／cell areaを渡し、同FFT・terrain・clockを共有する。2Compute／2Buffer、排他的When＋Fold gather。|
|`GridTiledComposition.Bind(...).SampleBlended(...)`|同density bindingから両local UVを検査して採取。Nearへ置換するblendで、両解像度の加算はしない。実際に読んだinactive側もfinite・density・予約成分を検査する。一般のworld積分保存は保証しない。|
|[`RenderPreviousViewShader.IncidentDirectionAtUv`](../spec/temporal-reflection-appearance-v1.md)|同Motion contextの明示donor UVから前View incident ray／Valid。使用時のみIR30・`previous-view-ray-v1`。Cold／cut／有限off-viewはゼロ／false。Depthや前回流体形状を推測しない。|
|`TemporalAppearanceAuthoring.ReflectionConfidence / EvaluateReflectionConfidence`|現在／前回の選択Normalとunit incident ray、前回Valid、**現在のfiltered perceptual roughness**から0〜1係数。GGX NDF半値に基づくappearance政策であり、完全BRDF・反射先対応・previous roughnessの追跡ではない。|

Fold・前View rayは確認対象`slang-2026.19 / spirv / spirv_1_3`以外を`SHADER_TARGET_UNSUPPORTED`で拒否する。Fold＋rayを同graphへ明示した場合はIR30で保存し、各能力・Scope検査を独立に保持する。未使用の旧IR／生成Source経路を変えない。

## Tidal Coveの明示制作選択

`-CausticQuality Legacy|Sharp|Near`／`TIDAL_CAUSTIC_QUALITY`のNearだけが新atlasを使う。Coarseはorigin `(-10,-10)`・16m×16m・128²・R8、Nearは`(-7,-10)`・8m×8m・128²・R16。同じworld残差1mを維持し、Nearのpixelは6.25cm、Coarseは12.5cm。Nearは固定領域で、Camera追従LODではない。現wrapperの通常Shallows選択はSharpのまま、Nearを暗黙に採用しない。

densityはCoarse361／Near1225候補をそれぞれ順次加算する。非展開化でnode数を抑えても実read費用は残る。両RGBA32Fの256×128 atlasは各524,288bytes、合計1,048,576bytes。旧128²の2枚に対して**追加524,288bytes（512KiB）**の論理Buffer容量であり、native VRAM・GPU時間・性能の実測値ではない。Pass／Bufferの枚数とHistory枠は増やさない。

細波height／gradientへtileのcell面積から`cellSize/sqrt(12)`のfootprintを渡し、各軸Nyquist外の波を明示除外する。現Coherent8本ではCoarse5本・Near6本がこの条件へ収まる。最短約6cmの帯域全体や連続caustic loopを復元したとは扱わない。Mass1は同tileのsource cell flux単位であり、Nearを4倍に増光しない。Domain外の光束は破棄し、boundary再正規化・clamp複製で回復しない。

Nearの置換幅は修正済みの**`max(abs(nominalWorldOffset)) + 17*nearCellSize`**。17cellはR16の変位包絡＋filter支持1cell、今回1.0625mであり、nominal Sun ray offsetを別に加える。完全Nearへ置換する内部ROIと端bandを分けて比較する。この幅は有限domain欠損を避けるための制作宣言で、一般の全時刻包絡・receiver品質・光束保存のproofではない。従来のsource深度band／投影4march・6refinement／4m ray／不正record拒否を保つ。

`-WaterTemporal Legacy|FineWave|Reflection`／`TIDAL_WATER_TEMPORAL`のReflectionは、FineWaveのColor×Normal応答へ水identity1だけの反射方向応答を掛ける。非水の旧Color応答、HistoryWeight `.56`、Depth／identity／Motion donor拒否を維持する。同clock・同footprintのdetail Normalを既存Pack／Resolveで使い、返却Float4経由でScopeを保持してcurrent filtered roughnessを取得する。前回roughnessの保存や追跡は追加しない。

前View rayのMotion tableは旧44float header＋20float/objectをそのまま残し、使用Planだけにinverse previous VP＋orthographic flagの17float tailを追加する。**1 tableあたり追加68bytes**。新画像／Historyではない。GPU2は既存FIFO内の先行scheduled frameを依存先として使い、成功Fence後のcompleted観測と区別する。失敗Frameを成功baselineとして公開しない。

`-RefractionBoundary SurfaceMatched`、`-FineWaveQuality Coherent`、`-RefractionHeight Exact`、`-LensMode Psf -LensQuality Low`は前工程からの明示選択を再利用する。Near／Reflectionの比較ではこれら、Camera経路、時刻step、Sun／素材、解像度を固定する。Static Cameraでもwaveclockを進め、時間品質ではFixedTimeを用いない。

## 変更しない上限

24作者Pass／4History／Graph96resource・48pass／4096node／Native32／Shader Resource8／SPIR-V product1MiB／storage256MiB／完全owned展開8MiBを維持する。候補失敗旧owner保持、保存・cold復元、通常表示時の転送0は既存契約を使う。容量を満たすことを速度や画質の保証へ置き換えない。

親工程がBuildと変更契約の小CPU／GPU、旧Canonical／生成Source、同一凍結Product・Sourceの固定／移動比較、raw mapping／density、容量、通常転送0と回収を記録する。Nearの鮮鋭化は内側ROIと境界を、Reflectionはカメラ移動時の残像・高周波の安定と拒否によるちらつきを別に評価する。全suiteや397件の再実行、安定60や一般Target認証は本工程の成功条件に含めない。並行Bloom／VFXのSourceと前工程のProductを混同しない。

## 限定契約と静止比較の確認済み範囲

|確認|Productと原本|結果|
|---|---|---|
|Fold|Product-v1・[`fold-run-v1/report.json`](../artifacts/ocean-near-field/fold-run-v1/report.json)|89確認passed。型・保存／旧生成・Scope／poison・小GPU独立sum・When両方向・非finite候補旧owner保持。|
|反射response／前View ray|Product-v2・[`reflection-run-v4/report.json`](../artifacts/ocean-near-field/reflection-run-v4/report.json)|293確認passed。現在roughnessの応答、独立GGX／ray oracle、Target拒否と前Camera／cold／cut／old prefix／小GPU。|
|Tiled Grid|Product-v3・[`tile-run-v6/report.json`](../artifacts/ocean-near-field/tile-run-v6/report.json)|117確認passed。CPU全source scatter、実GPUatlas、inactive不正／old owner、binding自動検査・通常転送0／回収。|
|最終CPU／Catalog|Product-v3・[`final-catalog-cpu/report.json`](../artifacts/ocean-near-field/final-catalog-cpu/report.json)|223確認passed。反射fixtureのCPU部分と重複するため、293確認や他fixtureへ加算しない。|

Catalog v82は全7Target／24契約を含むraw **32,727bytes**で32,768bytes以内。Fold／Tiled Grid／前View ray／反射responseの公開APIと契約リンク、3つの完全選択契約を確認した。Catalogには並行VFXの宣言も含むが、そのVFXの実GPUをこの結果で認証しない。CatalogはDevice queryやTarget実機認証ではない。

途中の[`tile-run-v4/report.json`](../artifacts/ocean-near-field/tile-run-v4/report.json)は不正UV候補が受理され、拒否期待の検査で失敗した原本として保つ。明示OutlineComputeValidationのcontrolである[`tile-run-v5/report.json`](../artifacts/ocean-near-field/tile-run-v5/report.json)の103確認を経て、Tiled binding自動guardを含むv6の117確認へ進んだ。v4／v5を上書きせず、controlの成功を当初の自動guardの成功へ読み替えない。

最終静止pairの[`comparison-static-final.json`](../artifacts/ocean-near-field/comparison-static-final.json)は`sharp-final`／`near-final`の**同Product-v3／同Source-v3 hash**と比較条件の一致を確認した。Reference Clearwater・Static Camera・FixedTime6、Coherent／PsfLow／Exact／SurfaceMatched／FineWave等を固定し、CausticQualityだけSharp→Nearへ変更した。各120frameの1920×1080 producer→1440×810縮小FIFO共有Present、通常readback0、owner資源回収を確認した。

|計測|Sharp|Near|差|
|---|---:|---:|---:|
|全GPU区間中央値|20.180288ms|21.312160ms|+1.131872ms（約5.61%増）|
|density中央値|.724992ms|1.748992ms|+1.024000ms|
|mapping中央値|.111616ms|.124928ms|+.013312ms|
|native allocation|858,060,848bytes|858,585,136bytes|+524,288bytes|

Nearの1225候補の費用は実測にも現れ、速度改善や60FPS達成とはしない。native容量差は2atlasの論理追加512KiBと一致した。Nearは明示品質optionのまま、wrapperのSharp／FineWave既定は維持する。

[`field-analysis-final/analysis.json`](../artifacts/ocean-near-field/field-analysis-final/analysis.json)はreceipt hash／tensor形状／有限record／残差を確認してから、同保存mapping全sourceの独立CPU scatterとGPU densityを照合した。最大絶対誤差はSharp **3.47×10⁻⁷**、Near atlasのCoarse **5.09×10⁻⁷**／Near **8.12×10⁻⁷**。今回のSun／nominalから得た実blend幅は**2.3568325m**。異なる面積・samplingのtileのmass／percentile／gradientを単純加算せず、内部ROIと端bandを分ける。数値一致は宣言したpoint splatの実行一致であり、実波面との一致・連続面積積分・移動時のちらつき改善や参照動画品質の証明ではない。

### 移動視点・完全保存・最終互換性

同Product-v3／Source-v3の`finewave-moving`／`reflection-moving`は、Near／SurfaceMatchedを共通にして各120frame、Camera119変更、明示animationStep1/60、CaptureEvery2を確認した。true NoProfile、4 Historyの世代1／完了frame121、通常画像転送0、全回収。Reflection Resolveは実Cookで336node／31Native／7resource／IR30、Mappingは903node／29Native／4resource、Densityは57node／9Native／1resource／IR29で既存上限内。

[実CaptureのTemporal比較GIF](../artifacts/ocean-near-field/reflection-comparison-final/moving-reflection-comparison.gif)は左FineWave／右Reflection。実PNGの同sequence・Camera・時計・Source／Productをreceiptで照合し、補間frameを作らない。録画・明示CaptureをFPS測定へ使わない。反射のappearance政策が実Sceneへ接続できた証拠であり、一般動画品質・ちらつき／残像の総合改善率・参照品質の受入ではない。[静止集光の同領域比較](../artifacts/ocean-near-field/static-caustics-comparison-final/water-crop-sharp-near.png)は左Sharp／右Near。

`owned-save`はNear＋Reflection／CompactJsonで`DEV_PIPELINE_EXPANDED_SIZE`を具体的に拒否した。実receiptの展開**12,018,728bytes（11.4629MiB）**／上限8,388,608、超過3,630,120bytes。244file、最大958,600bytesは個別1MiB以内。SPIR-V7,240,916／IR1,493,714／Slang1,404,799／Reflection1,079,409bytes等で、完全重複361,031bytesの削減だけでは不足する。完全ownedのSave／cold復元は未完成。上限を引き上げず、失敗ownerの正常回収と原本を保持した。

最終Sourceでは`RenderMotionTable.Create(RenderMotionFrame,...,allowPrevious=true)`の旧5引数CLR署名を保ち、明示6引数の新入口へ委譲する。行列計算・GPU生成式を変えず、Perspective／Orthographicで旧入口と新入口(false)のExport全byte一致と既定値を検査した。最終Build Product-v4は警告0／error0、CPU／Catalog231確認passed（前段223と重複するため加算しない）。PDBのBuild時Source照合は`pdb-source-v4.json`、静止・移動の計測はProduct-v3原本として区別する。後発のVFX Curl Source差分も測定へ合算しない。

最終Product-v4／Source-v3の`final-smoke`はNear＋Reflection／固定Time6／8frameで実共有Present、通常画像転送0・全回収を確認した。32個の実Cook SPIR-Vは計測Product-v3のReflection構成と全hash一致。[最終記録](../artifacts/ocean-near-field/completion.json)には製品19file／ゲームSource20file、PDB source照合、実run・画像receipt、容量失敗と残務を保存した。記録時のmaterialized PDB Source不一致0。純mainや全SDK／Targetの認証へ広げない。

明示起動例：`pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater -CausticQuality Near -WaterTemporal Reflection -Frames 120`。凍結製品で再確認するときだけ、既存wrapperのProductDirectory／ShaderDirectory／SourceDirectoryをcompletionの記録へ固定する。日常制作で成功済みGPU検査を再実行しない。

## 次の優先事項

1. 集光rayのsurface point／normalを、可視水面のchoppy displacement・岸taper・runupと合わせる。現FFT高さ＋細波の土台を実波面との一致として完成扱いにしない。
2. source cellの連続triangle／quad面積とfluxをreceiverへ積分する。点kernelの高解像度化だけで未解像帯域・grid sticking・全world光束を保証しない。
3. 一般first-hitと動的fallback、遮蔽物・多重交差・thin boundaryを扱う。既存bounded heightfield交差の成功を任意形状の最初の命中保証へ広げない。
4. 完全owned展開8MiBへの収束と、実1080pのGPU費用／host外れ値を減らす。今回のNear追加費用を含めて安定60FPSを別に判定する。

広帯域FFT Glare、連続水中、全時刻包絡、NativeAOT／SDK／他Target、Clearwater参照動画品質とLLM制作評価も未完了。原本は`artifacts/ocean-near-field/`。Near／Reflectionは明示選択として提供し、wrapper未指定のSharp／FineWaveは維持する。安定60と完全保存をこの工程の完成へ含めない。
