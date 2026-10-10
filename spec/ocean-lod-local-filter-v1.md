# Camera LOD の局所波面 filter と連続配置 v1

2026-10-10、10.91。[10.90 の三段密度矩形](camera-heightfield-multiresolution-v1.md)に続く B4 の限定実装契約。今回の変更は有限解析波の局所 Geometry filter と、同じ indexed rectangle の Camera 配置を連続にすることである。限定Windows CoreCLR／GPU1のCPU19、小GPU18、実1080p共有360Presentを確認した。[実装・製品と限定確認結果](../plans/ocean-lod-filter-progress.md)を参照し、一般LODや参考品質の完成とは区別する。

## 制作入口と範囲

標準 C# の公開 Shader graph 演算から、同じ wave coefficient、位相、現在 clock、実際の lattice corner に基づく高さ・勾配を作る。作者の Geometry factory、Normal／反射／屈折、Coarse／Near 集光が同じ局所係数を使う。低水準 Cook や Backend に Sample 専用分岐を足さない。

Tidal Cove の明示 `CameraLod` は HeightOnly／Choppiness0、単一97×97・64×56m、最細約 `.333×.292m`／中 `.667×.583m`／外 `1.333×1.167m` を維持する。FFT は引き続き全域共通 **4〜24m**。今回の局所 filter は既存 Bands の有限8解析modeを対象とし、FFT2〜4mを近景だけへ戻す局所 FFT 分解とは区別する。

旧 `Fixed`／`CameraHeightfield` の Geometry detail、旧 `Virtual` 選択と既存一様配置は独立した契約として保持する。適合する明示 CameraLod の Grid detail で局所高さを選択する。`GeometryDetail=Auto` は既存と同じ Bands／Rendered の適合判定からGridへ解決する。`GeometryTracking=Auto` は CameraLodでSmoothCell、それ以外でSnappedへ解決する。wrapperから両選択を明示できる。

## 同じ現在 corner と world 座標

格子中心を `C=corner+Grid.Size/2`、固定 world XZ を `p`、中心相対座標を `q=p−C` とする。世界の位相は `dot(k,p)−omega*time+phaseOffset` のまま。Camera 配置の変更を FFT clock、seed、terrain、泡の物質座標、集光 atlas の移動へ混ぜない。

公開Buildの新overloadは `factory(builder, worldRest, worldCorner)` を受ける。`worldRest` と `worldCorner` はともに Float3／WorldPosition、cornerのYは0。cornerは同じ `cameraHeightfieldCorner` NumericHistoryInputUniformと前成功History検査を通す `cameraHeightfieldRest` のparameter-zero callから作る。Float2から独自にWorldPositionを再構成したり、factoryの途中でまだ存在しないlattice compositionを参照したりしない。旧 `factory(builder, worldRest)` overloadも維持し、新contextを要求しない旧callerに追加callを入れない。reader は **現在 Retained vertex stream の先頭 Position.XZ** を読む。最新 Camera から別途 SnapCamera を再計算して reader の中心にしない。

高さのみを変形するため、その先頭 XZ が現在 accepted corner になる。同じ buffer・origin binding は Builder 内で共有し、既存8resource以内を維持する。現在 rectangle 外を有効な field として clamp する政策は追加しない。

ゲーム側はGeometry builderごとに渡されたworldCornerを保持し、readerでは `tidalLocalGeometryOrigin` の先頭texelを一度読む。同じtyped局所windowへ両contextを渡す。context overloadは既存Nativeを再利用し、新しいNative／History／ABIを追加しない。

```csharp
// callerが同じbuilderでheight／worldGradientを返す公開C# recipeを用意する。
Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>,
    ShaderCameraHeightfieldSurface> localHeightRecipe = authoredLocalHeight;

var lattice = CameraHeightfieldLatticeAuthoring.Build(
    c, definition, "water-mesh", "water-grid", eye, localHeightRecipe);
// authoredLocalHeight(builder, worldRest, worldCorner) 内で中心とC2windowを組む。
```

`authoredLocalHeight` はcallerが用意するfactory delegateであり、新しいengine関数名ではない。heightは絶対worldY、gradientはworldX/Z微分を返す既存契約を維持する。

## 入れ子 C2 window

一軸の inner 半幅 `i` と outer 半幅 `o` を `0<i<o` とし、次の squared-coordinate window を使う。

```text
D = o²−i²
s(q) = saturate((o²−q²)/D)
w(q) = s³(10−15s+6s²)
w'(q) = 30 s²(1−s)² (−2q/D)
```

`|q|≤i` で1、`|q|≥o` で0。inner／outer端の一階・二階微分は0になり、軸を接続した高さと局所係数はC2である。軸windowの積 `W=wx*wz` と world勾配 `∇W=(wx' wz, wx wz')` を使う。cell IDや密度帯の hard stepを局所係数にしない。

| window | inner 半幅 X／Z | outer 半幅 X／Z | 非ゼロ支持 |
|---|---:|---:|---|
| Near `WN` | 4／3.5m | 8／7m | 最細cell領域の内部 |
| Middle `WM` | 8／7m | 16／14m | 最細または中cell領域の内部 |

Near は全cellを一律に細かくした場合の filter ではない。tensor矩形の片軸だけが粗い strip では、積windowでその帯の係数を0へ落とす。window支持端までのcell幅と、同じ world中心を使うことを検査する。

## mode 係数と高さ・微分

mode `j` は既存の宣言露光を折り込んだ slope amplitude、波数 `k_j`、同じ分散則の `omega_j` と位相を使う。近・中それぞれのcellで軸Nyquistを検査する。

```text
abs(kx)*1.25 ≤ π/cellX
abs(kz)*1.25 ≤ π/cellZ
sigma = max(cellX,cellZ)/sqrt(12)
g = supported ? exp(−0.5*dot(k,k)*sigma²) : 0
```

既定 Bands の近cellは1.85／1.17／.74mの **3 mode**、中cellは1.85mの **1 mode**、外cellは **0 mode** を解像する。この軸条件をradial最小波長へ暗黙置換しない。8modeの要求細波P、宣言露光、Gaussianの要求footprintはそのまま。

近gain `gN`、中gain `gM` から各modeの局所係数を作る。

```text
B_j = gM_j*WM + (gN_j−gM_j)*WN
gradB_j = gM_j*gradWM + (gN_j−gM_j)*gradWN
G = Σ B_j*h_j
gradG = Σ (B_j*gradh_j + h_j*gradB_j)
```

定数gainだけをheightへ掛け、勾配の `h*gradB` を落とさない。同じ window と mode係数を CPU 診断と Shader sampler に接続する。Shader側のwindowは公開 typed graph の算術から組み、mode評価は既存 Native 宣言を再利用する。Window専用Native・Pass・Buffer・Historyを増やさない。

CPU Hessian の積微分は `H(Bh)=B*Hh+h*HB+gradB⊗gradh+gradh⊗gradB`。一軸二階微分は interior の `w''=S''(s)*(−2q/D)²+S'(s)*(−2/D)`、`S'(s)=30s²(1−s)²`、`S''(s)=60s(1−s)(1−2s)`。supports外とendpointは0。CPU finite差分は局所triangle terrainの内部で検査し、terrain edgeを滑らかなHessianとして扱わない。

## 岸 envelope と signed 残余

既存の岸係数 `A=smoothstep(0,1,saturate(−groundHeight/FullWaveDepth))` は固定terrainに基づく。Geometryに追加する解析高さは `H=A*G`、world勾配は `gradH=A*gradG+G*gradA`。CPU Hessianも同じ二重積微分を使う。Geometryへの追加は Film／白波後に行い、既存白波shell・Coast reliefを別成分として維持する。

各pixelや集光sourceが要求するGaussian細波をPとすると、残余はheight／勾配／CPU Hessianで **`R=P−H`**。粗いpixelではPよりHが強くなり、負の残余を持つことがある。0へclampせず、Geometryと残余を独立分散として加算しない。BRDFの失われたpowerは従来の `fullSlopeVariance−targetPSlopeVariance`、局所Geometryを追加の消失powerへ変換しない。

NormalとFootprintは既存の同frame同pixel共有fieldを使い、resourceが既に8のReflection／Compositeにcorner resourceを追加しない。集光は現在描画三角形のPosition／補間Normalを読んでから同じ残余を一回だけ加える。

解析係数の `H+R=P` は三角補間の完全一致を意味しない。描画されたHはvertex height／Normalの三角補間であり、任意地点の解析Hとの差が残る。代表誤差を測定し、全Sceneのalias除去や完全な画面一致のproofへ読み替えない。

## rate と Camera 配置の区別

mode rateは固定world地点・固定placementで `dh_j/dt=−omega_j*a_j*cos(phase_j)`。局所高さのrateは `A*ΣB_j*dh_j/dt`。同じclock・露光係数を使い、producerと残余の固定placement rate閉包を検査する。

Cameraに追従してcornerが時間変化する軌道全体のrateには `gradB` とcorner速度による追加項が必要となる。今回の固定placement rateを水粒子の速度、連続Camera軌道の完全なheight rateへ読み替えない。未変形のphysical contact／foam transportは従来の共通FFT／event波面を使い、描画用filterの変化を物理flowへ注入しない。実際のフレーム間描画変化は現在・前成功vertexのworld対応Motionで扱う。

## 公開 SmoothCell の配置

`CameraHeightfieldLatticeDefinition.Tracking` に明示 `CameraHeightfieldLatticeTracking.SmoothCell` を選ぶ。既定 `Snapped` は旧整数cell floor、旧IR／Sourceを維持する。SmoothCellは同じindexed rectangleの連続平行移動であり、独立ring、edge stitch、vertex collapse、clipmap topologyのmorphではない。

一軸のCamera要求cornerを最小cell stepとSnapAnchorで規格化した座標をuとし、`n=floor(u)`、`f=u−n` を使う。

```text
acceptedIndex = clamp(n+f²(3−2f), ceil(domainLowIndex), floor(domainHighIndex))
corner = SnapAnchor + CellSize*acceptedIndex
```

cell境界の左右でcornerとCameraに対する一階微分が一致するC1配置。camera速度に対する最大倍率1.5、domain clamp外の要求cornerとの差は最大 `sqrt(3)/18` 最小cell。frame clock・過去frame stateを入力にしないので、逆走や任意有限Camera更新にも同じ決定式を使う。二階微分や速度一定を保証せず、画面高さ・色の完全な連続性も認証しない。

SmoothCellは有限fractional cornerを明示的に許可し、CPU／GPU／previous metadata検査の整列条件だけをこのmodeで解く。Bounds・finite・高さ・Normal・UV・owner・Historyの検査は維持する。前成功world位置の inverse map、現在acceptedcornerのreader、新露出stripのMotion InvalidはSnappedと共通。candidate失敗時は旧画面・保存・revision・前成功Historyを保持する。

```csharp
var definition = new CameraHeightfieldLatticeDefinition(
    grid, minimumCorner, maximumCorner, minimumHeight, maximumHeight)
{
    Lod = new CameraHeightfieldLatticeLod(),
    Tracking = CameraHeightfieldLatticeTracking.SmoothCell,
    SnapAnchor = new(-32, -40),
    CameraOffset = new(0, -14)
};
// clock等を更新した同じ現在shaderへ重ねる。
var placement = definition.SnapCamera(newEye);
currentShader = currentShader.WithParameter(lattice.Corner, placement.Corner);
```

## 診断・限定受理

InspectにGrid／Virtual、near3／middle1／far0、近・中sigma、windowのinner／outer、worldcorner、Tracking、FFT4m cutoff、固定placementrate政策を出す。CapacityはNative32／nodes4096／resources8・24作者Pass／4Historyを維持する。実IRでdeclared helper・resource・mode係数を確認し、コードだけから実容量を推測しない。

受理対象はCPU局所係数・積微分・signed閉包、独立小GPUの実vertex／現在reader／前成功Motion、新strip、旧default IR／生成Source、失敗旧版保持・owned cold・回収、実1080p共有表示に絞った。計測製品・sourceと後発workspace変更を区別し、成功済み旧suite／全root／SDK／Native／他Targetを繰り返していない。

[CPU19](../artifacts/ocean-lod-filter/cpu-v2.json)は局所3／1／0mode、実共有cellの支持、独立coefficient oracle、勾配・Hessianの空間差分、岸との積微分、固定placementrate、signed残余、C2endpointの縮小差分を確認した。初回のendpoint検査は有限間隔の差を0幅jumpとして誤判定したため、engine／gameを変えずfixtureを修正した。失敗原本は[CPU-v1](../artifacts/ocean-lod-filter/cpu-v1.json)へ保持し、19へ合算しない。

[小GPU18](../artifacts/ocean-lod-filter/gpu-v1/report.json)は64×48 View・17×17 SmoothCell矩形。実289vertex、全3密度、現在world7queryの実triangleとの最大差 `2.384185791015625e-7`、前成功実GPU三角形とCameraに対応する896画素の最大差 `5.960464477539063e-8`、新露出strip101画素のInvalidを確認した。cold／warm、旧null Geometry／MotionのIR・Slang完全一致、有限height不正の旧save／image／revision保持、owned coldと全owner回収を含む。小GPU18は一般海filterの画質認証ではない。

最終[frozen stage-v3](../artifacts/ocean-lod-filter/stage-v3/freeze.json)／[Vulkan Product-v2](../artifacts/ocean-lod-filter/vulkan-build-receipt-v2.json)の[実表示](../artifacts/ocean-lod-filter/live-v1/live.json)は1920×1080 producer／1440×810 scaled共有360Present、Camera359変更、通常画像転送0、正常回収。24作者Pass／4History、末尾全History世代1／各361frame、Native32／nodes4096／resources8を保持し実最大node3256。実局所Geometryとreaderを既存上限内で受理した。

[集計](../artifacts/ocean-lod-filter/summary-v1/summary.json)の302queryでGPU stage中央値18.998432ms／p95 20.008192ms、Draw wall中央値22.4378ms／p95 27.9276ms。共有copy／PresentをGPU spanに含めず、Capture近傍の影響がある。旧10.90と波面が違うため公平な速度pairではなく、安定60未達。[6秒・5fps実録画](../artifacts/ocean-lod-filter/summary-v1/preview.gif)は30枚の実PNGから作り、frame補間を行っていない。参考動画品質や60fps時間品質の受理へ読み替えない。

局所FFT2〜4m、一般choppy／floating origin、clipmap stitch／morph、遠景Depth／Motion、非線形coast／Film／白波のalias、参考品質、owned8MiB、安定60FPS、SDK／NativeAOT／他Targetは別工程として残す。
