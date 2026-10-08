# Q3 — 泡の伸長・分裂・細部の公開C#契約

2026-10-08。Q2の[沿岸の共通水位・接触・flow](coastal-runup-v1.md)と、既存のworld泡・固定地形の湿りHistoryを使い、泡の見た目を標準C#で構成する初回Q3。実測と動画の結果は専用進捗に記録する。本書の契約や数値fixtureが存在するだけで、参照動画の砕波品質や安定60FPSを完成扱いしない。

## 四層と責務

制作APIは`FoamDetailTexture`、`WaterFoamDetailOptions`、`WaterFoamDetailAuthoring`と、既存`WaterFoamAuthoring.BuildCoast`のopt-in flow出力。ゲーム側C#から接続する。型付き宣言はWorldPosition、数値coverage・flow・time・footprint、Data Texture、Computeの出力依存を明示する。実行は既存Shader／Pass／Resource／NumericHistory／Cook／候補交換へ接続し、Sample専用のBackend分岐を追加しない。開発支援はCPU参照、Texture保存、機械可読CLI・GPU数値fixtureと通常のCaptureを使う。

泡の累積coverageはworld格子の既存Historyで輸送・生成・減衰する。Q3のdetailはそのcoverageを、flow方向へ伸びる大きなcellular patch、coverage低下で広がる穴、小さなbubble ringへ分解する描画式である。保存された個々の泡粒子やSWE、体積保存の物理砕波、透明sprayを表すものではない。

## 同passの現在flow

`WaterCoastOptions.ExportFlowField=true`を明示し、既存の`BuildCoast(...,options,initialTime,flowSource)` overloadを使う。flowSourceなしでexportを要求すると`WATER_COAST_FLOW_SOURCE_REQUIRED`を返す。既定falseは元の単出力Graph、Historyと呼び出し方を維持する。

同じCompute passが二つのRetained RGBA32F fieldを生成する。

| 出力 | RGBAの意味 |
| --- | --- |
| `coast.Field`／出力名`coast` | foam coverage、完了した絶対clock、固定groundのwetness、valid |
| `coast.FlowField`／出力名`flow` | 現在のAxisU方向m/s、AxisV方向m/s、0、1 |

追加は1 fieldの`Resolution²×16`bytes。Pass・Historyは増やさない。既存3 numerical buffersに追加して、`WaterCoastOptions.LogicalBufferBytes`は4 buffersを示す。宣言元のsource resourcesやNative backendの全確保量は別に計測する。`WithTime`は二出力の同じ定義を更新する。

flowは`Foam.MaximumFlowSpeed`を各成分の絶対値で検査する。`SampleFlow(shader,world,bindingName)`は同ownerのRetained fieldと形式・extent・RGBAの有限値／契約を検査し、Float2／Noneを返す。単位は明示されたFoamのAxisU／AxisV。Q3 detailはworld X/Z flowを要求するため、軸がUnitX／UnitZと異なる場合はゲーム側で基底変換する。`Clear` domain外は0、`Repeat`は周期参照とする。未exportの読取は`WATER_COAST_FLOW_NOT_EXPORTED`。

同clockの再実行ではcoverageとwetnessをbitで保持し、flowは現在frameのsourceから評価して出力する。flowRGBAにclockを埋め込まず、累積Historyと現在flowを混同しない。clockのrewind・許容gap超過は元と同じくHistoryを空から開始し、現在flowは出力する。wetnessはground texelに残り、flowで移流しない。

## 所有detail texture

`FoamDetailTexture.Create(resolution:128,seed:0x51f15e5d)`は周期cellular patchをR、bubble ringをGへ生成する。Bは未使用、Aは1。Textureはimmutableのowned RGBA8 Data、Linear／Repeat、CPUのarea mip付き。同seedとresolutionで同じcontent hashとなる。resolutionはpower of twoの32～256。

128のmip込み論理容量は87,380bytes。`Save()`はFTX2、`Load()`はowned pixelsから同じmipを再構築する。保存にseedやプロセス中の参照を必要としない。sampler、Data色空間、正方形・resolution、mip付きの契約を満たさない入力は拒否する。完全owned Pipelineの保存上限・Texture上限を引き上げない。

`PatchMean`／`BubbleMean`は最後のmipのowned量子化値。MipのDataをsRGB色としてdecodeしない。

## 型付きcoverage式

```csharp
var texture = FoamDetailTexture.Create();
var coastOptions = new WaterCoastOptions
{
    ExportFlowField = true,
    Foam = new WaterFoamOptions
    {
        AxisU = Vector3.UnitX,
        AxisV = Vector3.UnitZ,
        MaximumFlowSpeed = 4
    }
};

// composer、foamSource、groundContact、flowSourceはゲーム側で明示する。
var coast = WaterFoamAuthoring.BuildCoast(
    composer, "coast", foamSource, groundContact,
    coastOptions, initialTime: 0, flowSource: flowSource);

// shader、world、time、worldFootprintは同じShader builderの型付き式。
var binding = WaterFoamDetailAuthoring.Bind(shader, texture);
var coverage = coast.Foam.Sample(shader, world);
var flowXZ = coast.SampleFlow(shader, world);
var detailedCoverage = binding.SampleCoverage(
    world, coverage, flowXZ, time, worldFootprint,
    new WaterFoamDetailOptions
    {
        BreakupStrength = .65f,
        BubbleStrength = .55f,
        CoverageErosion = .65f
    });
```

`Bind`で1つのTexture bindingを共有し、同builder内の複数のcoverage式に使える。短い`SampleCoverage(shader,texture,...)`入口も同じ契約を使う。Compute、Color、MaterialのCompute／Fragment表現に対応する。

| 入力 | 契約 |
| --- | --- |
| world | Float3／WorldPosition、各成分有限・絶対値≤1,000,000 |
| coverage | Float／None、有限[0,1]。0からdetailが泡を生成しない |
| worldXZFlow | Float2／None、world X/Z m/s。有限でEuclidean長≤`MaximumFlowSpeed` |
| time | Float／None、秒、有限・絶対値≤1,000,000 |
| worldFootprint | Float／None、保守的なworld単位のpixel直径、有限[0,100,000] |

異なるownerは`SHADER_GRAPH_OWNER`、型・意味違いは`WATER_FOAM_DETAIL_MEANING`、無効な既知constantは`WATER_FOAM_DETAIL_INPUT`で拒否する。runtime入力はguard後に安全なUV0／LOD0を評価し、最終値をNaNとしてGPU検査へ返す。不正な値を0の泡や旧素材で黙って代替しない。

optionsは制作時に検査する。Textureとoptionsは候補の一部で、変更時は完全候補を検査・Cookする。timeやflowの式のUniform値更新は既存の値更新経路を使う。detail自身はClockもHistoryも作らず、clockを使う制作では既存の明示Clock roleと完了clock政策を接続する。

## 伸長、時間の連続化、分裂

world X/Zから現在flow方向成分を逆stretchしてTexture UVを作る。stretchは`min(MaximumStretch,1+speed×StretchPerSpeed)`、1～16。flow垂直方向の倍率は1、静止flowでは同じworld固定patternになる。相対timeを周期へ折り畳み、半周期ずらした二つのUVを三角weightでblendする。片方のUV reset時はそのweightが0となる。

このdual-phaseは現在flowから計算する局所描画座標。過去の可変速度を時間積分した物質座標や、個々の泡のidentityを保存するものではない。急なflow変更の質感変化は残り得る。

細部のpatch値を、`(1-coverage)×CoverageErosion`から幅.25のsmoothstepで整形する。coverageの低下で穴が広がり、帯のくびれや分裂を作る。footprintがPatchWorldSizeの.125～.5へ増えると、整形はfiltered patch値へ戻す。破片を遠方で白い面へ置き換えない。BreakupStrengthが1未満なら元のcoverageの成分も残り、穴の底が完全な0になるとは限らない。

Bubbleは別world periodで同じdual-phaseを使う。footprintがBubbleWorldSizeの.25～1へ増えると、bubble変動をowned BubbleMeanへfadeする。最後にcoverage×patch係数×bubble係数を返す。出力は入力coverageを超えない。

## filteringとCPU参照

両channelのLODは`clamp(log2(max(1,footprint×textureResolution/worldPeriod)),0,lastMip)`。逆stretchは最大の横断方向周波数を増やさないため、同じ保守的footprintを使う。世界単位のperiodは1 tileの範囲であり、tile内の個々のcell／bubbleの直径と同義ではない。

footprintをShaderがCameraやUV derivativeから暗黙推測しない。呼び出し側でCamera projection／距離／画面extent等から明示する。0は最細mipを選び、遠方で0を渡し続ける制作はaliasingを残す。

`Coordinates(...)`でpatch／bubbleの2 UV、2 LOD、phase weight、bubble mean blend、stretchを取得する。`Evaluate(...)`はowned texelsの独立CPU samplerでcoverageを計算する。GPUのfixed fraction linear／trilinear interpolationとCPUのfloat補間はbit一致を保証しない。RG／mipの量子化は同じownedデータなのでCPU参照に含まれる。

helperは共有Native4個、Texture1個、explicit-LOD sample4回。新しいPass、Resource field、History、Shader ABI、保存schemaを要求しない。Source、fieldとFrameの容量・依存・所有は既存境界で検査する。数値確認と実画面の性能を別に測定する。

## 水Colorへの明示clear背景合成

同じ水Color passでSky／Cloudを合成する制作には、`WaterSurfaceAppearance.CompositeClearBackground=true`と、明示`backgroundColour`を使う。backgroundColourなしのopt-inはCook前に`WATER_CLEAR_BACKGROUND_REQUIRED`で拒否する。同ownerのLinearColorと依存・容量は既存の公開入力検査を通す。

main depthが1のclear pixelでは同pixelのbackgroundColourを返し、それ以外は既存の水／opaque Colorを保持する。光学診断モードでもclear pixelは同じ背景を返す。Depthに有効なopaqueやwaterがあるpixelをSkyで塗り替えない。追加Native、Texture binding、専用Passを要求せず、公開ShaderのLess／Selectと既にbindした背景を使う。既定falseは元のShader Graph・出力・render semanticsを維持する。

Tidal Coveはこのopt-inで従来の外側Sky mergeを水Colorへまとめ、24→23Passとする。Q3 detail・現在flowを加えてもShader／Graph／容量の既存上限を引き上げない。これは制作で宣言した合成の変更であり、エンジンが独自Passを暗黙に削除する政策ではない。通常と診断のclear背景、残るHistory世代と性能は実Sampleで確認する。

## focused検証と残る品質

`water-foam-detail-api`はTexture所有／保存、数値範囲、座標・stretch・phase／far平均、coverage分裂、型・owner・Stage、Native共有を調べる。`coast-flow-api`はexportのopt-in、二出力、現在flow読取と既存clock宣言を調べる。

`water-foam-detail-gpu --output NEWDIR --engine-root . --shaders FIXED_SHADER_DIR`は16×16の最小Sceneと16×1のdetail数値fieldを実行する。固定seedから非退化のcontrast位置を決定し、位置とexpected／actualを保存する。16点のflow／time／footprint別CPU照合、coarse平均、流れで逆向きにずれるstripe、独立ground wetness、sameclockのbit保持、Camera独立、rewind／gap、現在paired flowと公開SampleFlow、通常画像転送0、Cook／GPU確保再利用、所有保存と回収を確認する。数値のreadbackは小さい明示診断であり通常表示へ追加しない。

GPU／CPU許容差は実Deviceのsubtexel／mip fraction precision、owned texel隣接差、mip差、coverage smoothstepの最大勾配6、有限乗算とfixtureの座標演算範囲から実行前に算出し、raw最大差とともに記録する。数値差の確認後にbaselineを編集して合格扱いしない。

残るのは水際格子・薄膜の形状、波の実breakingとfoam前線の整合、急変flowの時間品質、泡色／照明・微小Normal、実Scene遮蔽と水深への対応、透明spray／水中の泡と参照動画品質。Q3のGPU数値一致をこれらの完成証明にしない。実1080pの連続動画、Temporal、全Native peak、60FPS／外れ値はSample条件で別に判断する。
