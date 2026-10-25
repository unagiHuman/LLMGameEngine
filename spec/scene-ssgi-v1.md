# Opaque SSGI v1

2026-10-23。画面内の現在のSurfaceから1回の拡散反射を推定する、opt-inの共通C#レシピ。実装は `ScreenSpaceGlobalIllumination`、配布例は `new-ssgi-game.ps1`。CoreCLR／NativeAOT／WASMで同じShader IR／RenderAuthoringPlanを使い、Windows Deferredと通常WebGPU実行器へ接続する。

## 信号と材質

- Donor RGB = 現在frameの影付きDirect Diffuse＋Emission。照明出力のalphaは既存のopaque契約どおり1。SSGI合成後の色、鏡面ハイライト、Tone map、過去のGIをDonorへ戻さない。
- `DirectDiffuse` は既存GGXのspecularがF0のアフィン関数であることを使い、dielectric／conductorの両端からspecularだけを差し引く。既存DirectLightingの式と影評価は変えない。浮動小数点の小さな負差は0へ丸める。
- cosine分布の半球方向を、固定の低discrepancy列から選ぶ。PDFは `cos(theta)/pi`。RGBは**missも含む全レイ数**で割った `irradiance/pi`、alphaは有効な前向きDonorヒットの割合。ヒットだけで平均し直さず、RGBにconfidenceを再乗算しない。[PBRTのcosine sampling](https://pbr-book.org/4ed/Sampling_Algorithms/Sampling_Multidimensional_Functions)を参照。
- 最終合成は `direct + signal * baseColor * (1-metallic) * .96 * strength`。受信面のdiffuse応答を一度だけ掛ける。完全金属のdiffuse GIは0。Tone mapは合成後に1回。
- 画素座標の整数hashで半球列を固定回転し、少数レイの帯状模様を分散する。ゲームの乱数・tick・保存データを消費しない。画面外／背景／裏向きDonor、幾何面の裏へ向くレイの寄与は0。AOの暗さをGIの代用にしない。

## 公開API

`ScreenGlobalIlluminationOptions` の既定値は Enabled=true、Rays=8、Steps=16、RefinementSteps=4、MaxDistance=8、Thickness=.15、Spatial=true、SpatialDepthTolerance=.15、SpatialNormalCosine=.9、Strength=1。

Rays=1..32、Steps=8..32、RefinementSteps=1..8。距離／厚み／深度許容値はworld単位で有限な正数、Thickness<MaxDistance。normal cosineは[0,1]、Strengthは[0,4]。範囲外の構成はGPU作成前に拒否する。

```csharp
var surface = b.GBuffer("surface", RenderGBufferLayout.StandardHalf);
var direct = b.GBufferLightingBound("lighting", surface, directProgram, lights);
// donorProgram: DonorRecord(g, DirectDiffuse(...) + material.Emission)
var donor = b.GBufferLightingBound("donor", surface, donorProgram, donorBinding);
var gi = ScreenSpaceGlobalIllumination.Compose(b, "gi", surface, direct, donor);
return b.Build(b.ToneMap("tone", gi.Color));
```

返り値はColor、Raw、Filtered。数値Computeの2個のRGBA32F信号は `RenderLevel(1)`＝ceil(width/2)×ceil(height/2)。RGBのpayloadは線形HDR、alphaはconfidence。履歴を数値信号へ偽装して保存する機能は持たない。

`Enabled=false` のComposeは入力Colorをそのまま返し、独自Pass／Buffer／Historyを作らない。呼出し側のDonor宣言も省いた完全無効構成をpresetの `SurfaceRecipe.Plan(false)` が提供する。実行中のON/OFFは合成Passのuniform `ssgiStrength` を0／1へ変更する。実行中OFFではTrace等の構成は保持される。

`ScreenSpaceReflectionProjected.TraceRay` は明示的なWorld方向を持つ有限距離のレイを探索する。線形View深度で交差／厚みを判定し、最初の深度交差区間を再sampleして細分化する。既存の反射方向専用Traceのgraphは保つ。

## 幾何とfilter

出発点は深度近傍から再構築した幾何法線でoffsetする。深度不連続では近い側を選び、法線が作れない場所はshading normalへ戻す。半球の向きと受信材質応答にはshading normalを使う。透明面／背後の隠れた面は探索しない。

3×3 filterとupsampleは同じ半解像度texel中心の深度・法線を読む。奇数寸法でもceil-halfの中心と対応させる。近傍は線形View深度と法線で棄却し、confidenceによるRGBの再正規化を行わない。

`ForwardCamera.ViewDirection` はSurface→Eye。View APIはその反対をcamera-forwardに使う。browser-surfaceのCamera宣言もこの規約へ修正した。LookAtへ渡すEye→Target方向とは符号が異なる。

## SDK／値更新

配布SDKの `new-ssgi-game.ps1 -Name SurfaceGame -OutputDirectory <new-game>` で、browser-surface profileのゲーム所有presetを生成する。通常の `build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm` でゲームだけをビルドする。エンジンC#はコンパイルしない。WASMは固定Emscripten 3.1.56を使う。

共通Windows Plan変換はG-buffer、追加Lighting、ガイド、添付画像、通常Color／Compute Passを既存実行器へ接続する。Cook hostの限定2Pass列以外はこの変換を使う。Layer／Cube等の未接続経路は引き続き事前拒否する。

Nativeの `SetDeferredSceneLights(lights, includeOutputs:true)` は、同じslot形状の追加Lighting出力も既存のatomic batchで更新する。旧1引数APIを保持する。`RenderGBufferLightingDefinition.FromProgram` は所有済みIR／layout／値から検査済み定義を作る。Webは同じframeでlightingとdonorのLight tableを更新する。

既存256MiBの上限は引き上げない。Cookは独立影mapと使用するguideも予算へ算入する。Web presetは現行のaccepted＋candidate容量計算で描画寸法を選ぶ。1080pで2信号の単一payloadは16,588,800byte。Donor／合成の全解像度buffer、guide、front/back、検査、reload候補は別に数える。

## 範囲と継続項目

初回はsingle-frame方式。camera／object／light／LOD変更は毎frameの現在値から再生成し、誤った履歴再投影による残像を作らない。MotionのないLOD crossfadeを許容し、既存のcrossfade＋Motion拒否を緩めない。

少ない固定レイの模様／時間的なちらつき、薄い面・深度不連続・画面端の漏れ、screen-only欠損が残り得る。Object IDを使った幾何法線近傍の厳密除外、temporal accumulation／reactive mask、Hi-Z、Probe補完、Cornell評価Sceneの拡充、全frameの性能評価は継続する。透明GI、画面外の真のGI、複数bounce、Hardware RT、写実品質／全frame60FPSの認証は含まない。

実行結果は [SSGI進捗](../plans/instant-game-ssgi-progress.md) へ記録する。
