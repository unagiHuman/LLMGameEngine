# Color Shaderの公開View入力 v1

2026-10-04。UE機能対応表D5と長期描画設計のRender View入力を進める限定契約。ゲーム側の型付きC# ShaderでWorld位置・距離に基づく処理を構成するための基礎であり、GI・反射・体積Fog・再投影の完成を意味しない。

## 型と距離の意味

Color ShaderのCompute入力として、次を必要時に宣言する。

|名前|型|Semantic|値|
|---|---|---|---|
|`worldPosition`|Float3|WorldPosition|そのpixelのdevice depthから復元したWorld位置|
|`viewDepth`|Float|None|`dot(worldPosition - Eye, -normalize(ViewDirection))`。符号付きの光軸方向距離|
|`cameraDistance`|Float|None|`length(worldPosition - Eye)`。透視・平行投影ともEyeからのユークリッド距離|
|`surfaceValid`|Bool|None|有限な面のWorld位置と距離を復元できた場合だけtrue|

`depth`は既存のVulkan device depth（0〜1）であり、距離ではない。新しい距離値はSceneのWorld座標と同じ単位を使う。View入力を宣言する新ABIでは、四つの名前をUniform/Resource/Native関数/entry名へ転用することを拒否し、型・Semantic不一致も拒否する。内部`_engineView*`も新ABIで予約する。Viewなし旧ABIで以前有効だったUniform/関数/Resource/entry名とwrapper生成sourceは維持する。

## Projectionと背景

pixel中心のUVは`(tid.xy + 0.5) / renderExtent`。`ForwardCamera.ViewProjection`にVulkanのY反転を含め、追加の反転は行わない。System.Numericsと同じrow-vectorとして、`clip = (2*uv-1, deviceDepth, 1)`、`homogeneous = clip * inverse(ViewProjection)`、`world = homogeneous.xyz / homogeneous.w`で復元する。

有限なdepthの`[0,1)`だけを面として扱う。clear値`depth == 1`、有限な範囲外depth、有限性を失った復元計算、`abs(w) < 1e-8`は`surfaceValid=false`、World位置・二つの距離とも0。finite UVをclampしない。公開CPU診断`Sample`は非有限UV/depthを`COLOR_VIEW_SAMPLE`で拒否する。GPUはbitによる有限判定を使い、その非有限入力や非有限な最終色をNaN sentinelへ変換し、既存候補有限性検査で拒否する。復元不能な面は背景と同じ無効値で返す。

二つの新View ABIではIRのDivideに有限operandと非零denominatorを要求し、後のExp/Selectなどで結果を隠しても拒否する。資源なしView ABIは非有限quotientもその場で拒否する。Sampling併用のView ABIは既存SamplingのDivide helperと最終色guardを使う。Native Slang式の内部演算はこのIR guardの範囲外で、最終色の有限性だけを検査する。旧View入力なし・資源なしABIの純粋な計算契約と生成sourceは変更しない。

Viewを使う時だけ、VP/eye/directionの有限性、directionの非零性、VPの可逆性とinverseの有限性を検査し、失敗は`COLOR_VIEW_CAMERA`。既存のView入力なしShaderへ逆行列の要件を追加しない。

## 公開CPU契約とGPU格納

`RenderViewInputs.Create(camera)`はimmutableなinverse VP/Eye/forwardを所有する。`Sample(uv, deviceDepth)`は`RenderViewSample`を返す。`Write(Span<float>)`/`WriteUniforms`は先頭24floatだけを書き、`ExportUniforms()`は独立した配列を返す。

新ABIはView入力だけなら`engine-view-color-64-v1`、ViewとSamplingを併用するなら`engine-view-sampled-color-64-v1`。既存ABI・既存生成source・Source Mapの本文位置を維持する。descriptorと64byte push constantは既存Color契約を使い、outputは資源なしのfloat、Samplingありのuintを維持する。Viewの24floatはnumeric Uniform成分の後、さらに`Resources.Length * 16`floatのSampling metadataの後へ置く。

|相対float位置|内容|
|---|---|
|0〜15|inverse VPのrow0〜row3|
|16〜19|Eye xyz + 0|
|20〜23|`-normalize(ViewDirection)` xyz + 0|

Uniform更新とView更新は別のCPU入力であり、Cook/IR/DPV2へCameraのruntime値を保存しない。Viewの宣言を持つShader Package自体は従来の所有Plan closureへ保存する。

## ゲーム側で距離Fogを組み立てる例

```csharp
var shader = new ShaderGraphBuilder();
var color = shader.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var distance = shader.Input<ShaderFloat>(RenderViewInputs.CameraDistanceInput);
var valid = shader.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
var amount = shader.Saturate(shader.Multiply(distance,
    shader.Uniform<ShaderFloat>("density")));
var fogged = shader.Lerp(color,
    shader.Uniform<ShaderFloat4>("fogColor", ShaderSemantic.LinearColor), amount);
var program = shader.Build("myDistanceFog", shader.Select(valid, fogged, color));
// ColorShaderAuthoring.Generate/Wrapと既存CookでPackageを作成し、
// ColorPipelineBuilder.Shaderのdensity/fogColorへ値を渡す。
```

同じ構成を`ColorShaderAuthoring.DistanceFog()`と`Preset("distance-fog")`から取得できる。背景は元色を維持し、densityはWorld単位の逆数。旧`fog` presetはdevice depthを使う従来の式を維持する。

## 限定と確認範囲

単一View・現在frameの同pixel depthが対象。orthographicとperspectiveを扱い、他pixelのdepthから任意World位置を復元するShader演算API、複数View、Normal/Motion、前View行列、reprojection、Historyの自動Reset、一般Material入力は後続。Camera移動の結果をSimulationへ戻さない。

主要確認は旧Shader生成source/ABIの不変、新入力の型・予約名、CPU投影往復、背景と不正Camera、numeric Uniform/Sampling/View格納の分離、実GPUの透視・平行投影・camera更新、候補拒否・正常Dispose。実施したTargetと結果は別の進捗資料へ記録し、本契約だけを実装成功の証拠としない。

## 発見と表示への接続

`shader capabilities`はView入力名・型・意味・ABI・背景契約を返す。`shader color inspect --package <package.json>`はProgram Parametersを返す。`ColorPipelinePlan.Inspect()`の`ViewInputs`と`ReadsDepth`、`ForwardRenderer.InspectRenderView()`の完了frameのCamera/extent、`render inspect`のPass→Cook→入力→Viewで出所を追う。Inspectの配列は所有コピー。

View dataは前回GPU完了後にUniform bufferの末尾だけ更新し、Graphへhost-write→compute-readとdepth-write→compute-sampled-readを宣言する。無効Cameraの検査はHistory Resetや保持Preview破棄より先に行う。Camera runtime値はDPV2に入れず、保存した宣言を実RunnerのCameraへ再接続する。SampleとSDK生成ゲームのConsoleメタデータにもView依存を残す。GPU Game Viewは独立1920×1080のCamera/extentから復元する。

通常確認は `eng/verify-render-view.ps1 -OutputDirectory <new> -Gpu -ShaderDirectory <fixed>`。保存経路は既存 `eng/verify-development-color-pipeline.ps1` にView Planのmain/alternate/failureを渡す。結果は[View進捗](../plans/render-view-progress.md)へ記録する。

ColorPlanへの接続例。Shader IRを既存CLIでCookした`package.json`を使用する。

```csharp
var cooked = PostShaderPackage.Load("fog/package.json");
var pipeline = new ColorPipelineBuilder();
var fog = pipeline.Shader("fog", pipeline.SceneColor, cooked,
    new Dictionary<string, float[]> {
        ["density"] = [.18f], ["fogColor"] = [.2f, .3f, .5f, 1f] });
var encoded = pipeline.ToneMap("encode", fog);
var plan = pipeline.Build(pipeline.Fxaa("aa", encoded));
// forwardShaders / effectShaders / gameFrameも既存の公開契約。
using var renderer = new ForwardRenderer(forwardShaders,
    new RenderPipelineSettings(320, 180, 320, 180),
    effectShaders with { ColorPipeline = plan });
renderer.DrawPipeline(gameFrame);
// SetColorUniforms("user-fog", ...)で再Cookせず更新できる。
```
