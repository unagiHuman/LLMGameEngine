# 大気・雲の再利用LUTと低解像度輸送 v1

2026-10-07。公開C#の制作レシピを変更してGPU費用を減らす工程10.46。
[前工程](atmosphere-transport-v1.md)の直接全解像度経路は比較・精度優先の選択として維持する。
Windows Vulkanの限定実装と[測定・制限](../plans/atmosphere-volume-performance-progress.md)を区別する。

## 制作入口

```csharp
// 他のPass/Buffer/Historyを宣言する前に明示する。既存24Pass profile。
composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
var view = composer.Forward("scene", "world", "view");
var quality = new VolumeTransportResolutionOptions {
    DownsampleLevel = 2, RelativeDepthTolerance = .05f
};
var air = AtmosphereLowResolutionAuthoring.Build(composer, view, model, "air",
    new AtmosphereGpuOptions { Steps = 16, MaxDistanceWorldUnits = 1000f,
        ReferenceWorldPosition = camera.Eye }, quality);
var clouds = VolumetricCloudLowResolutionAuthoring.Build(composer, view, air.Output,
    "cloud", cloudOptions, quality);
return clouds.Output;
```

Geometry・照明の宣言は既存Forward／Deferredを共通に使う。エンジンがSampleを識別する分岐はない。
通常のJobがCook・Binding・資源予算・候補全float検査・採用を処理する。
Sky／Aerial／Cloudの関連値を変更する時は、同じモデル／callbackで**完全候補を再制作して採用**する。
各S/T Passへ別々にSetParametersする更新はatomicではない。
このレシピに複数Passのallocation-free値変更APIを追加しておらず、再Cook不要を保証しない。

## 一般Computeの再利用

既存3引数 `composer.Compute(id, buffer, definition)` はEveryFrameのまま。
4引数で `RenderComputeUpdateMode.WhenInputsChange` を明示すると、Retained出力を同Renderer内で再利用する。
`Resources.Compute`も同modeを受ける。FrameTransient出力、Depth／Color／Shadow／Motion／History、毎frame ComputeやCopyに依存するcacheは具体的に拒否する。
許可する依存は、宣言したUniformの全f32 bits、実View payload、所有immutable Texture/Cube、宣言順の先行Retained cached Computeの成功generation。
immutable sampleのidentityはowner構築時に確定し、通常Drawで全画像bytesを再走査しない。

同frameのproducerのpending generationをconsumerへ伝播し、成功Fence後に全cache世代を確定する。
Draw内部の実行失敗はpending世代を破棄し、実行したcacheをinvalidへ戻す。未実行の旧完了世代は維持する。
ValidはFence完了世代を示し、finite品質の認証ではない。独立finite検査で失敗した候補は新owner全体を拒否・回収し、旧ownerを保持する。
再利用するPassにもbarrierと当該frameのtimestampを記録し、Inspect Graphにはno-dispatchを示す。
`ForwardRenderer`／`PipelineDevelopmentSession.InspectComputeReuse()` でValid／Generation／Executions／Reuses／LastReason／依存producerを取得する。
`ResetComputeReuse(reason)` は同ownerで完了待ち後にinvalidへ戻す。次Drawが再生成する。
候補新Renderer、Resizeや再接続に伴うRenderer再作成、owned cold restoreではcache pixelsを保存せずcoldから再生成する。

このmetadataを含むColorPlanだけschema17。同modeの無い旧Planは従来schema／bytesを維持する。
Shader IR／Binding ABI／標準16・Extended24Pass／32Native／4096node／数値buffer・DPV容量上限は変えない。

## 大気の5Pass

`AtmosphereLookupAuthoring.BuildReusable` は固定extent RGBA32F透過率表をRetained cacheへ接続する。
従来 `Build` の毎frame・FrameTransient動作を変更しない。
Sky Viewは既定128×64のRetained RGBA32F表。実Eyeの球面高度／radial up、太陽方向、MS／groundの同Sourceから、単位solar energyのradianceを生成する。
地表へ当たる角度bankと空bankを分離し、horizonへ密に配置する。太陽向きazimuthにも密に配置し、nearest4tapを同bankだけで補間する。
軸対称の大気を前提とする表で、局所cloudやworld ShadowをSky表へ焼かない。
表示diskはSky LUTから除き、全解像度の方向と**実Eye**のsolar transmittanceで足す。
カメラがreference位置から動いても旧reference高度のdiskを流用しない。

AerialはDepth／world Shadowを現在frameで読む2 Compute、全解像度合成1 Color。
背景の低解像度AerialはS0／T1とし、Sky表を合成する。
直接in-scatteringのみ作者のShadow callbackへ接続し、global isotropic／groundは既存近似を維持する。
旧局所10km／球面高度domain、8／16／32view steps、MSのCPU準備は変更しない。

## 雲の3Passと共通輸送

雲は2 Compute＋1 Color。既存の型付きDensity／SolarTransmission／WorldShadow callback、Box、8／16view steps＋4sun samplesを維持する。
`VolumeTransportAuthoring.Build` は任意の型付き評価callbackから、同ViewのRGB S＋deviceDepthとRGB T＋alpha1を作る一般入口。
`Composite` は同ownerのLinearColorへ `input.rgb*T+S` を適用し、alphaを維持する。

DownsampleLevel0..3、解像度は各axis `ceil(render/2^level)`。既定2はpixel数1/16、同transportを2回評価するため積分作業は概ねfull resolutionの1/8。
SDepth／Tは2枚RGBA32F・FrameTransient。独立RGBAの数値表にしてscalar Tへ近似しない。
低解像度のray UVは全解像度Depth texel中心へsnapする。同じDepthと始終点を使い、NPOT extentでも位置をずらさない。
合成はfull View UVからnearest4tapを取り、先に背景exact Depth1／geometryを分離する。
geometryのViewDepth相対差が `RelativeDepthTolerance` を超えるtapも除外し、残るbilinear weightで正規化する。
不正finite／unit transmissionは診断NaNとなり、単にtapを捨てて通さない。
検査済みtapの正規化は数学上のconvex combinationだが、GPUのreciprocal／FMA丸めでTが1の直上へ出得る。
正規化値とweightのfinite検査を通してからunit範囲へ閉じる。weightゼロのidentityもその検査後に選び、NaNをclampやfallbackで隠さない。

一致tapが無い場合は**identity S0/T1**。背景の雲・霧を手前へ混ぜる漏れを抑える代わりに、細い形状の霧や雲が欠けることがある。

### 一致tapが無い画素の扱い（`Unmatched`、2026-11-07追加）

`VolumeTransportResolutionOptions.Unmatched` で選ぶ。既定 `Identity` は上の契約のままで、生成Shaderも変えない。
`SameClassDepthBlend` は、4tapとも深さ検査に落ちた画素だけ、同じDepth class（geometryか背景）のtapを
`1/(|viewZ-tapViewZ| + 0.001*max(|viewZ|,0.01))` で重み付けして混ぜる。縦に並んだ2tapの間では、ViewDepthについての直線補間になる。
geometryと背景は混ぜない。同classのtapが1つも無い画素（背景の前の細い形状など）は、引き続きidentity。
深さ検査に通るtapが1つでもある画素は、既定と同じ結果になる。

- 用途：低い視点から遠い水面・地面を見ると、低解像度の1行ごとにViewDepthが許容差を超えて変わる。既定では行全体がidentityになり、霧の抜けた横縞が出る（tidal-coveで確認、許容差を10%に広げても残った）。
- 代償：深さの大きく違う同classの面（手前の柱と奥の壁など）の境では、奥の霧が手前へ少し混ざり得る。
- `VolumeTransportUpsampleResult.WeightSum` は、blendを使った画素ではblendの重みの和を返す。
- 確認：`volume-resolution-gpu-probe` の `level2-blend`。手前の板の前に置いた1列の柱（4tapとも同class・深さ不一致）12画素がblendを受け、CPUの独立計算と一致。背景の前の細い柱はidentityのまま。既定policyの既存checkは変更なしで通過。
- 未確認：WebGPU（既定policyの経路のみ従来どおり検証済み）、NativeAOT。
全解像度raymarch fallbackやTemporalはこのv1に含めない。
解像度level0で比較し、品質上必要なら低解像度APIのlevelを下げる／直接経路を選ぶ。

## 探索と例

`pwsh -File eng/engine.ps1 shader catalog --id volume.fog`／`--id pipeline.numeric-buffer` が入口。
[Prism Atrium](../assets/showcase/prism-atrium/Pipeline.cs)はゲーム側C#で直接・高速レシピを選択し、同Sceneのreference Live moduleも提供する。
[主要確認helper](../eng/verify-atmosphere-volume-performance.ps1)はbuilt CoreCLRと固定Shaderを受け取り、今回の変更に絞って確認する。
native全GPU／SDK／他Target／長期60／LLM制作成功率は未認証。

次は一般動画Sceneの画質、薄形状fallback／Temporal、空間・時間budget、雲lighting LUT／shadow、joint atmospheric-cloud transport。
CPU dirty表再利用と背景GPU候補採用待ちは別の更新費用として管理する。
