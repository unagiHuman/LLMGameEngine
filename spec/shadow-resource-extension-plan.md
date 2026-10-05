# 公開Directional Shadow Resource・Cascadeの追加計画

作成: 2026-10-04（日本時間）。読取調査に基づく追加計画。単一Directional Resource・新ABI・typed visibilityは[限定契約](directional-shadow-v1.md)として実装し、[確認状況](../plans/directional-shadow-progress.md)へ記録した。2026-10-05に[Cascadeの限定契約](cascaded-directional-shadow-v1.md)と[1〜4 Map・Camera Fit／blend・Forward／Deferredの実装と主要経路確認](../plans/graphics-cascade-fog-probe-progress.md)を追加した。[公開描画APIの基礎](render-composition-v1.md)、[制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md)、[UE機能対応表](ue-rendering-capability-roadmap.md)に従う。以下の未実装記述は調査時の履歴として読む。

## 現状と原因

`RenderLight`は`castShadow: true`を`RENDER_LIGHT_SHADOW_UNSUPPORTED`として拒否する。`RenderLighting`のsceneLights UBOは最大16 Light・1040 bytesで、Shadow Mapの識別、投影行列、Sampling設定を持たない。`MaterialLighting.Direct`が生成する`_engineDirectLighting`はLightごとのGGX直接光を加算するが、Shadow visibilityを参照しない。

legacyの`forward.slang`はCameraの`LightViewProjection`、208-byte Frame UBO、set0の`shadowMap`を使う。`MaterialSurfaceAuthoring.WrapSurface`は作者が`LightingRadiance`を指定すると、このlegacy直接光と`visibility(i.world)`を作者のRadianceで置き換える。従って新しいLightとlegacy Mapの方向・投影・所有権が一致する保証はなく、旧Mapをすべての新Lightへ乗算する修正は不適切である。IBLやEmissionも直接光のShadowと別に扱う。

## 最初の追加範囲

1つのDirectional Lightに対し、標準C#からScene・Light ID・投影・解像度・Bias・PCFを宣言するDepth-only producerと、その出力を受ける型付きvisibilityを追加する。名称は実装時に確定するが、`RenderDirectionalShadow`と`ShaderShadowMap2D`のように制作・資源所有・Shader入力を分ける。

- Shadow producerは公開Pass / Resource宣言を生成し、同じSceneのGeometryとMaterialのshadow vertex製品を描く。`ForwardInstance.CastShadow`を尊重し、Camera外のCasterも含める。固定Sampleの分岐を作らない。
- Mapはdevice Depth、visibilityはfloat / None。World位置、Light投影、Depthの0..1、境界外、Biasの単位、Nearest / PCFのtap境界を契約にする。最初はOpaque Fragment用とし、Vertex / Compute等は具体的に拒否する。
- 作者はLight IDとShadow Resourceを明示的に接続する。visibilityは対応するLightの直接光項だけに適用する。独自合成のためvisibility自体を型付き式で取得できる入口も残す。
- Light、producer、consumerが別owner / 未登録 / 別Light / 非有限行列 / 未対応Stageの場合は候補を拒否する。Point / SpotのShadowや不足した必須Capabilityを暗黙に無影へ変更しない。`CastShadow`要求を受ける場合は対応producerを必須にする。
- 旧ShadowなしLightのJSON・hash・1040-byte UBOと、旧Material ABI / Shader sourceを維持する。旧208-byte Frame UBOを全Shader向けに拡張しない。新Shadowを宣言した製品だけ新IR / ABI / owned metadataを使う。

## 追加箇所

| 接続点 | 対象と必要な変更 |
| --- | --- |
| Light宣言 | `Engine.Rendering/RenderLighting.cs`の`RenderLight` ctor / `RenderLighting.WriteTo` / `ParseJson`。Shadow要求とLight IDの厳密な解決を追加し、旧falseの契約を保持する。 |
| Shader宣言 | `MaterialLightingShader.cs`の`MaterialLighting.Direct`、`ShaderGraphBuilder.DirectLighting`、`MaterialShaderAuthoring.LightingHelpers`。特定Lightのvisibility接続と直接光への適用を加える。 |
| IR / 型検査 | `ShaderGraphBuilder.Resource`、`ShaderCompiler.cs`内の`ShaderValidation.Resource` / Node検査 / Generate。Shadow専用Resourceとoperation、Stage、float / None、投影入力の検査を追加する。 |
| Material製品 | `MaterialSurfaceAuthoring.ValidateSurface` / `WrapSurface`、`MaterialShaderAuthoring.AbiFor`。新Resourceとhelperを許可し、新ABIのreflection / manifest / sourceを検査する。旧ABIを変更しない。 |
| 公開producer | `Engine.Rendering.Vulkan/RenderTargetComposition.cs`の`RenderTargetCompositionBuilder`と`RenderCompositionDeclaration`。独立Depth-only Pass、named Shadow Resource、producer→Material consumer依存を保存・Inspect可能にする。現在の`forward-geometry`内の旧`shadow-pass`とは分ける。 |
| 制作と保存 | `RenderAuthoringJob.cs`の`RenderAuthoringComposer.Material` / Job Build、`RenderTargetCompositionJson.WriteCore` / `Read`。自動Cook、Binding解決、所有宣言の保存・復元、候補失敗保持へ接続する。GPU Depth pixelsは保存せずcold再生成する。 |
| GPU Graph | `RenderPipeline.cs`の`BuildPipelineGraph` / `RecordPipeline` / `ApplyPipelineBarrier`。固定名`shadow`以外のMapを解決し、depth-write→fragment sampled-readを明示する。 |
| Depth描画 | `ForwardPasses.cs`の`CreateShadow` / `CreateLayouts`、`ForwardFrame.cs`の`RecordShadow` / `WriteUniform`。producerごとの画像・framebuffer・投影UBOを用意し、既存Caster描画を再利用する。 |
| Material GPU Binding | `MaterialProgramsGPU.cs`の`CreateMaterialProgramPipelines` / `CreateMaterialProgramInputs` / `BindMaterialProgram` / `AddMaterialProgramGraphInputs`。Shadow画像・metadata・Samplerと実Graph依存を新ABIに接続する。 |
| Device / 診断 | `RenderDeviceCapabilities` / Target検査、`InspectMaterialPrograms`、公開Catalog。利用画像数・UBO容量・descriptor数・Depth formatを実Deviceで確認し、Light→Pass→Map→Shader製品とGPU時間を辿れるようにする。 |

現在のmaterial input set2はbinding0がUniform、1..4がTexture、5がCube sampler、6がsceneLightsである。新ABI専用でbinding7以降を使うか、別setを使うかを最初に決める。後者は`maxBoundDescriptorSets >= 4`等の実Device検査が増える。旧layout / descriptor poolを一律拡張せず、必要な製品だけ確保する。

## Cascadeの依存と順序

最初は独立2D Mapを1〜4個宣言する形を候補とする。この形ならTexture arrayやAtlasの導入をCascadeの必須前提にしない。共通のproducer契約の上でCameraのViewDepth split、範囲被覆、Lightの直交投影、texel単位の投影安定化、cascade選択・境界blendを追加する。各Mapの解像度、数、GPU memory / Pass予算とSampling数を明示する。

**現行`CreateShadow`は全targetに同じ`_uniform`をBindingする。** CPUで行列を順番に書き換えて1 command bufferをsubmitすると、複数Mapのdrawが最後の行列を読む。Cascadeでは各Mapの不変UBO / descriptor set、または新ABIのmatrix table＋draw index / push constantが必要である。Mapが複数あるだけでは正しいCascadeにならない。

Depth-only render pass、viewport / scissor、Materialのshadow vertex描画は再利用できる。独立2D Mapでも名前付きimageの確保・寿命・Barrier・descriptor pool容量・診断のMap選択が必要で、現行の解像度だけをkeyにした`_shadows` dictionaryは資源IDごとに一般化する。

Atlasを採用する場合はtileごとのclear / viewport / PCF clampを追加する。同一Atlasへの複数writerは現行Graphの単一writer契約に抵触するため、1producer Pass内で全cascadeを描くか、明示的なsubresource / version契約を先に追加する。Texture arrayを採用する場合はarray SamplingのIR / ABI、layer image view / framebuffer、layer別Barrier・RHI寿命を追加する。これらは独立2D Mapでの初回Cascadeとは別拡張である。

## 完了判断

公開C#だけで独自Materialと1 Directional Shadowを構成し、Casterの有無 / `CastShadow`変更が対応Lightだけに効くことを独立参照と必要時Captureで確認する。複数Light、IBL、Emissionの独立性、投影 / ID / 所有権 / 必須Capabilityの拒否、失敗時の旧warm構成保持、完全owned保存から別Runnerでのcold再生成、GPU資源回収を確認する。旧ABI / Sourceの同値と短い1080p GPU時間・容量測定を行う。

Cascadeは全splitの被覆・境界・異なるCaster・Camera移動・Light移動・各Map行列の独立性を確認した段階で認証する。GI、Point / Spot / Omni Shadow、一般透明・skin・Virtual Shadow Map、他Target、長期安定性能・全旧回帰・正式保存点はこの初回計画の完成条件に含めない。
