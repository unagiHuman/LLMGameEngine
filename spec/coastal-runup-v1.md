# 符号付き地形・沿岸遡上 recipe v1

標準C#の公開Shader／Pass／Resource／Historyから、沖波、浜へ達する水位、薄膜、引き波、泡と湿りを接続する。初回は有限domainの **bounded authored approximation**。浅水方程式、質量保存、実砕波、Simulationへの流体feedbackは扱わない。実行結果・費用・画質の評価は進捗資料へ記録する。

## 符号付き地形

`WorldTerrainHeight.Create(width, height, values, domain)`は2〜129 knots／axis、row-majorの有限f32絶対world Y高さをowned snapshotとして持つ。高さの絶対値は100000以内。`WorldTerrainHeightDomain`はY-upのworld XZ原点と正のSize、`Clamp`／`Reject`境界を明示する。非負水深を持つ`WorldBathymetry`と使い分ける。

`Sample`／`SampleWithGradient`のCPU版と`WorldTerrainHeightAuthoring.Bind(shader, terrain).SampleWithGradient(world)`のShader版は、同じcell diagonalを使う三角補間である。cell内の`tx+tz<=1`はh00／h10／h01、それ以外はh11／h10／h01。bilinear補間はしない。描画地形も同じXZ knots／diagonalにする。gradientは数値covector `(dH/dX, 0, dH/dZ)`で、単位normalではない。外周knotは内側の片側gradient、Clampで外へ出たaxisのgradientは0。RejectはCPU例外／Shader NaNを返す。

Shaderの位置は同builderの`Float3/WorldPosition`。Compute／Color Compute／Material Fragmentから読み、5個の共通Nativeと4点のexact f32 decodeを再利用する。TextureはRGBA8 Data・Nearest／Clamp・mip無しで、RGBAの色として補間しない。`Save`／`Load`は`WTH1`、32-byte header＋各knotのlittle-endian f32を持ち、寸法、domain、境界、有限高さを再検査する。`ContentSha256`と`MinimumHeight`／`MaximumHeight`／`Bounds`からsnapshotを照合できる。

## 共通水位・厚さ・接触・流れ

`CoastalRunupAuthoring.SampleExpressions`はComputeのみ。入力は同builderのworld位置、絶対signed ground高さ、そのworld XZ gradient、`ShaderCoastalRunupWave(Height, Gradient, HeightRate)`、`CoastalRunupOptions`。沖波も絶対高さ、world XZ勾配、固定world XZでの高さ時間微分を使う。parametric tangentをworld勾配として渡す場合は水平Jacobianで変換する。作者がpropagation velocityからrateを近似してもよいが、その近似を明示する。

`Evaluate(world, ground, gradient, CoastalRunupWave, options)`は対応するCPU reference。世界座標は各成分±1000000、groundは±100000、ground gradientは各成分±10000。sourceはMeanからの`SourceMaximumHeightDisplacement`、component-wiseの`SourceMaximumSlope`、`SourceMaximumHeightRate`を宣言する。有限性・包絡違反はCPU例外／Shader NaNで拒否し、有効な別sourceへ暗黙に置換しない。

沿岸水位は`Mean + clamp((offshoreHeight-Mean)*RunupGain, -MaximumBackwashDepth, MaximumRunupHeight)`。mean-planeのsigned水深を使い、`CoastBlendDepth`〜`OffshoreBlendDepth`のsmoothstepで沖波へ戻す。deep側では入力の高さ・勾配を直接返す。高さ勾配にはterrain blendの積の微分も含め、excursion cap上の微分は0と定義する。水厚さは`max(surfaceHeight-ground,0)`、接触は厚さ0〜`ContactThickness`のsmoothstep。乾燥時は厚さ／接触／flowが0。

Flowはunit `ShorewardDirection`へ沿う、height rate／正のbeach slopeから作るcapped waterline-speed proxy。`MinimumBeachSlope`、`MaximumFlowSpeed`、接触、沿岸weightで制限する。保存的な流量・物理速度とは主張しない。返値は`SurfaceHeight`、`HeightGradient`、`Thickness`、world XZ metres/secの`Flow`、`Contact`、`CoastalWeight`。瞬時`Signal`は **RGBA=(絶対水位, 非負厚さ, signed shoreward speed, contact)** であり、旧Coast Historyのrecordではない。

helperはNative4、追加Pass／Resource／History／Clock無し。同じ地形・沖波snapshotをGeometryと沿岸fieldで共有し、同入力は同じ結果になる。rewind／gapでも現在sourceから再計算する。`ExpandBounds(original)`はsourceと沿岸capを含むY包絡へ相対float余裕を加え、元のXZ boundsを保持する。数値Y-up worldとGeometry local座標が同じ場合に使う。追加event、dry側へ隠すGeometry、座標変換のboundsは作者が別途含める。

```csharp
// bはCompute、worldは同builderのFloat3/WorldPosition。
var g = b.Graph;
var ground = WorldTerrainHeightAuthoring.Bind(b, terrain).SampleWithGradient(world);
g.EnsureNative(new("groundXZ", ShaderValueType.Float2, ShaderSemantic.None,
    [new("v", ShaderValueType.Float3)], "v.xz", [ShaderStage.Compute], ["float32"]));
var sample = CoastalRunupAuthoring.SampleExpressions(b, world, ground.Height,
    g.Call<ShaderFloat2>("groundXZ", null, ShaderValue.From(ground.WorldGradient)),
    new ShaderCoastalRunupWave(offshoreHeight, worldHeightGradient, heightRate), options);
// sample.SurfaceHeight/HeightGradientをGeometry、Contact/FlowをCoastへ接続。
var instant = b.Build("instantCoastalWater", sample.Signal);
```

`ShaderGraphBuilder.EnsureNative`はゲームからも公開。名前・型・semantic・parameter・式・stage・capabilityが同契約なら宣言を1個へ再利用する。異契約の同名は`SHADER_NATIVE_CONFLICT`。callsite Sourceだけの差は契約変更ではない。Build後の新宣言は`SHADER_GRAPH_FROZEN`、既登録の同契約Ensureは宣言を変更しないno-op。Callのowner／semantic検査、Native32／Resource8／Node4096、純式4096字・括弧64の上限は維持する。

## 旧Coast Historyと可変flow

旧`WaterFoamAuthoring.Build(..., options=null, initialTime=0)`と`BuildCoast(..., options=null, initialTime=0)`の署名を保持する。固定`options.Flow`経路は従来のShader宣言を維持する。可変flowを選ぶ新overloadは末尾`WaterFoamFlowSource flowSource`を必須とし、options／initialTimeも明示する。

`WaterFoamFlowSource(shader, fieldUv, world)`は同builderの数値Float2を返す。単位はmetres/sec、成分は`WaterFoamOptions.AxisU/AxisV`に沿う。world XZ Flowを渡すのはAxisU=X／AxisV=Zの場合。別planeでは作者が基底変換する。各成分の有限性と`WaterFoamOptions.MaximumFlowSpeed`を検査し、超過をNaNで拒否する。現在texelのflowからbackward donorを選ぶ一段semi-Lagrangian近似で、flow callback自身をHistoryへ保存しない。

```csharp
// SharedRunupは同builder・同world・同clockのsampleを再利用する作者recipe。
var coast = WaterFoamAuthoring.BuildCoast(c, "coast",
    foamSource, (b, uv, world) => SharedRunup(b, world).Contact,
    new WaterCoastOptions {
        Foam = new WaterFoamOptions { Origin = corner, Size = size,
            AxisU = Vector3.UnitX, AxisV = Vector3.UnitZ,
            MaximumFlowSpeed = options.MaximumFlowSpeed },
        WettingRate = 8, DryingRate = .045f
    }, initialTime: 0, flowSource: (b, uv, world) => SharedRunup(b, world).Flow);
```

RGBAは従来の **(foam coverage, completed absolute clock, wetness, valid)**、1 retained field＋1 NumericHistoryを維持する。泡だけ移流し、湿りは同じground texelに保持・乾燥する。同clockはexact保持、rewind／`MaximumDeltaSeconds`超のgapは空から再開始。初回積分は`InitialDeltaSeconds`、時刻は`WithTime`の明示scalar。沖波、event、Geometryのsource、Coastへ同elapsedを渡す責任は作者にある。水位等を旧RGBAへ追加で詰めず、瞬時recipeと保持する泡／湿りを分ける。[既存Material field契約](material-fields-and-coast-v1.md)で砂へ接続する。

## Tidal Coveの接続範囲

[CoastalRecipe.cs](../assets/showcase/tidal-cove/CoastalRecipe.cs)、[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs)、[Scene.cs](../assets/showcase/tidal-cove/Scene.cs)が制作例。97×97のterrain／waterを同domain・diagonalに合わせ、符号付きtriangle readerをGeometry／Coast／opticalで共有する。横変位だけterrain taperで減衰し、水位sourceはdry側で0へ潰さない。

Coastのworld texelはGeometryと同じ`rest + taper(ground(rest))*FFT horizontal displacement`を6回inverseし、残差0.05 FFT texelとpositive水平determinantを検査する。world勾配は中央差分tangentと実水平Jacobianから近似再構成する。height／gradientへeventを加え、rateはFFT world gradientと明示velocity `(1.3,1.8)`の`-dot`によるpropagation proxy。多周波FFTやeventの厳密な時間微分ではない。FFT単体のcontracting boundを、taper gradient込み逆写像の全域収束証明としない。

Sampleは厚さ **15mm以上** の頂点を水位へ、それ未満を同terrainより25mm下へ隠す。これは限定camera範囲で可視面を分離する制作判断。接触／湿りはより薄い厚さも読む。全正厚さのfilm raster、sub-grid水筋、一般thin-water表現を完成済みとしない。boundsには隠すdry Geometryも含める。泡coverageと画素の細模様、有限event wakeを同じfieldへ接続し、新しいHistoryを要求しない。

## 光学診断と明示fallback

`WaterSurfaceAuthoring.BuildAuthored`の`WaterSurfaceAppearance`に、既存Color Compute内で次の3 APIを選ぶ。既定`None`／nullは旧Graphを保持し、変更は完全candidateの構造変更として扱う。

| 公開shape | 契約 |
|---|---|
| `DiagnosticView : WaterSurfaceDiagnosticView` | `AirSideMask`、`GeometricFacing`、`RefractionConfidence`、`FallbackValidity`、`OpticalPath`。raw線形debug RGB、unitless、eligible外は黒／alpha1。新Pass／Resource／History無し |
| `FallbackOpticalPath : WaterSurfaceFallbackOpticalPath` | `(shader, world[WorldPosition], incident[WorldDirection], maximum) => Float/None`。有限 `[0,maximum]` のworld光路長 |
| `FallbackRadiance : WaterSurfaceFallbackRadiance` | `(shader, world[WorldPosition], incident[WorldDirection]) => Float4/LinearColor`。吸収前HDR RGB `[0,65536]`、alpha `[0,1]`（合成はalphaを使わない） |

incidentは元の正規化Camera rayで、accepted donorの屈折rayではない。callbackは同builderに属し、inactive／clear pixelの有限再構成位置でも有限に保つ。NaN／包絡違反は候補拒否。fallbackは同UV Depthが有効／欠落の両方へ連続に使い、accepted screen donorの**光学radiance**と既存confidenceで混ぜる。UVや距離の補間ではない。OpticalPathだけ指定しても背景RGBは変わらない。

Sampleの光路は正のwater-ground厚さを有限vertical proxyで割り、maximumへ制限する。proxyはCamera incidentとflat-water Snell（IOR1.333）のY成分をstrength .65で混ぜ、その絶対値に下限.08を付ける。terrain ray intersectionではない。明示Radianceは同Sceneの砂texture、terrain gradient、Sun、baked diffuse Skyから作るlocal Lambert近似。screen donor欠落時のSky画像をそのまま水中へ透過させず、連続したground baselineを使う。実際の遮蔽物、投影先texture、影、集光模様を復元する機能ではなく、物理的な屈折追跡／TIR／causticsの完成とも区別する。

診断channelの定義は[WaterSurfaceDiagnostics.cs](../src/Engine.Rendering.Vulkan/WaterSurfaceDiagnostics.cs)、callbackの詳細は[光路契約](../src/Engine.Rendering.Vulkan/WaterSurfaceOpticalPathAuthoring.cs)／[radiance契約](../src/Engine.Rendering.Vulkan/WaterSurfaceRadianceAuthoring.cs)を参照する。診断RGBは水Color Passで生成する。Sampleの診断candidateはTemporalをbypassするが、表示／Captureには既定のTone mappingとFXAAを適用するため、表示色をraw数値として扱わない。

## 探索・確認入口

```powershell
pwsh -File eng/engine.ps1 shader catalog --id shader.typed-expression
pwsh -File eng/engine.ps1 shader catalog --id pipeline.numeric-buffer
```

既存Productの`Engine.Rendering.PipelineProbe.dll`にはCPU branch `world-terrain-height-api`、`coastal-runup-api`、`water-optical-diagnostic-api`、代表GPU branch `coastal-runup-gpu`がある。CPU branchは契約／reference／IR／source生成、GPU branchは実実行の別確認。branchの存在を結果として扱わない。生成Shader／Planは既存`shader compute inspect`／Composition InspectからNative、資源依存、Geometry／Material field、Historyを辿る。

Sampleの公開wrapperは`assets/showcase/tidal-cove/run.ps1 -View Beach|Shore|Offshore|Runup -WaterDiagnostic None|AirSideMask|GeometricFacing|RefractionConfidence|FallbackValidity|OpticalPath`。同Source／view／時刻の比較を使い、GPU測定、通常Present、owned保存・回収の結果は進捗資料へ分けて記録する。
