# 一般材質の照明成分と反射交換 — 制作API v1

2026-10-06の後続で、影付き追加出力・一括値更新／Reload・G-buffer Image guide再利用を追加した。[最新の公開契約](../spec/surface-lighting-reload-and-memory-v1.md)／[後続の進捗](../plans/surface-lighting-residual-progress.md)を参照する。以下の未対応・残務は初回工程時点の記録として読む。

2026-10-06。ユーザーの「次は1の制作API整備を優先」に対応。標準C#で照明成分を宣言し、同じDeferred G-bufferから任意の出力を公開Color／Computeへ接続する。[代表確認・残務](../plans/surface-lighting-authoring-progress.md)。

## 意味と組み立て

`ShaderLightingTerms` は同じGraphのFloat3／LinearColorで `Emission`、`Direct`、`Diffuse`、`Specular` を保持する。`Direct` は直接光のDiffuseとGGX Specularの両方。`Diffuse` と `Specular` は作者が与える、材質応答を適用済みの**間接光**である。`SurfaceLightingComposition.Create` はowner／semantic／有限性を検査し、`ComposeBase` はEmission＋Direct＋Diffuse、`ComposeTotal` はBase＋Specularを返す。Emissionは既に含まれるので `BuildRadiance(..., addEmission:false)` を使う。

`ReplaceReflection` は間接Specularだけを `ScreenReflectionComposition.BlendShaded` で交換し、他の成分を保持する。SSRのRadianceは入射HDRなので、作者がreceiver BRDF responseを一度掛ける。Probeは既にshading済み。missはProbeへ戻り、confidenceは明示weightへ渡した場合だけ使う。最終HDRからProbeを引き算して成分を推定しない。全成分を検査し、除外したSpecularの非finite値も隠さない。

既存 `MaterialLighting.Direct`、`MaterialDiffuseProbe.Radiance`、`MaterialSpecularProbe.Radiance` を使える。Environmentでは `MaterialEnvironment.DiffuseRadiance` と既存 `SpecularRadiance` から分けて構成できる。DiffuseRadianceは既存全IBLと同じirradiance/pi・Fresnel responseで、mip0を読む。独自照明式も同じ型付き契約に置ける。

## 同じG-bufferから公開出力を作る

`RenderAuthoringComposer.Deferred(..., outputs: definitions)` は追加の `RenderGBufferLightingDefinition` をCookし、`RenderDeferredOutputs.Lighting[id]` へ同じComposer所有のLinearColor handleを返す。名前や式は作者が選ぶ。Direct専用、Base、Probe反射、receiver応答などの固定列をエンジンへ追加する必要はない。

```csharp
RenderGBufferLightingDefinition Make(string role)
{
    var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
    var g = b.Graph;
    if (role == "response")
        return b.BuildRadiance("receiverResponse",
            ScreenReflectionComposition.SpecularWeight(g, b.Surface, b.Pixel.ViewDirection),
            addEmission: false);
    b.SetLighting(lights);
    var terms = SurfaceLightingComposition.Create(g, b.Surface.Emission,
        MaterialLighting.Direct(g, b.Surface),
        MaterialDiffuseProbe.Radiance(b, b.Surface, [diffuseProbe]),
        MaterialSpecularProbe.Radiance(b, b.Surface, [specularProbe]));
    var rgb = role switch {
        "base" => SurfaceLightingComposition.ComposeBase(g, terms),
        "specular" => terms.Specular,
        _ => SurfaceLightingComposition.ComposeTotal(g, terms)
    };
    return b.BuildRadiance("lighting" + role, rgb, addEmission: false);
}

// compose callback内。先にlighting-free Materialを登録する。
var scene = composer.Deferred("geometry", "world", "view", Make("total"),
    memoryBudget: 64L * 1024 * 1024,
    outputs: new Dictionary<string, RenderGBufferLightingDefinition> {
        ["base"] = Make("base"), ["specular"] = Make("specular"),
        ["response"] = Make("response")
    });
var reflections = ScreenReflectionAuthoring.Build(composer, scene, "reflections",
    new ScreenReflectionOptions(64L * 1024 * 1024) {
        GuideStorage = ScreenSurfaceGuideStorage.Buffer
    });
// 作者のColor Shaderでscene.LightingからBase/Specular/responseをsampleし、
// Base + BlendShaded(SSR * response, ProbeSpecular, explicitWeight)を組む。
```

この例の最後のfilter／Temporal recipe全体と3出力を合わせた保存容量は今回の代表検証外。実装と一致する全C#例は [SurfaceLightingAuthoringChecks.cs](../src/Engine.Rendering.PipelineProbe/SurfaceLightingAuthoringChecks.cs) の `LightingAuthoringCompose`。そこではTrace → hit Buffer → Color合成を公開APIだけで組み、ObjectIdによる反射専用床の分岐を使わない。

## 所有・実行・保存・診断

- 同じLayout hashの最大4追加出力。LinearColor以外、異なるlayout、不正ID、producer ID衝突は具体的に拒否する。追加出力のShadow Bindingは `DEFERRED_OUTPUT_SHADOW_UNSUPPORTED` として拒否し、影なしへ代替しない。
- Geometryは一度。main Lighting／必要なGuide／追加出力を同じsource submissionで順に実行し、専用Output BufferをPostへaliasする。画像readback、CPU画像転送、追加Raster／copyは通常経路に入れない。各出力のLight／Cube／uniformは独立したGPU所有資源で、全専用資源をmemory budgetへ合計する。複数照明式の演算やCube資源を自動共有したとはしない。
- `InspectDeferredOutput(id)` でactual ProducerId、Layout、Shader hash、Binding hash、Buffer、SourceDrawRevision、論理／実割当を取得する。`ReadPipelineTensor(scene.Lighting[id].ResourceId)`、Rendererの `ReadDeferredOutput(id, ...)` は必要時取得。GPU profileの `output-{id}` とactual Pass IDを照合できる。一般Sceneでの全GPU性能測定は別。
- 候補検査とCPU／16B GPU finite検査は未使用の宣言出力も含める。不正な候補は旧Renderer／Revision／画面を保持する。
- Deferred JSONは出力がある場合schema2、Color Planはschema14。出力なしは従来schemaを保持。owned DPVは製品とBindingを保存し、Cube／同一Shader製品をdedupする。既存512KiB／wire／Graph／Target予算は拡張していない。cold復元はCompiler不要。
- **値Bindingは独立。** `SetDeferredLighting` とShadow値setterはmainだけ。追加出力のUniform／Light／Cube／Probeを揃える変更は全定義を再構成して候補Applyする。既存TPB2 Probe Reloadが追加出力を更新するとは扱わない。Consoleの追加操作・関連値の一括更新は後続。
- Materialの任意 `LightingRadiance` を解析して自動分離しない。Surfaceはlighting-freeの既存契約。未対応Stage／Targetは既存Capability検査で拒否する。

## 探索と代表確認

Catalog v32の `material.direct-lighting`、`material.environment`、`development.authoring-job` を参照する。

```powershell
./eng/engine.ps1 render shader catalog
./eng/engine.ps1 render probe lighting-authoring --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
```

Windows CoreCLR／256×144の代表確認。GGX roughness filter、Temporalの照明変化検査、動的Probe／GI、1080p／実Present／長期60、他Target、LLM制作成功率は今回の完了条件に含めない。2 Probe完全保存容量の延期は維持する。

この代表構成の3追加出力＋Buffer Guideを1920×1080へ拡大すると、dedicated論理は計算上282,042,272bytes（約268.98MiB）となり、既存256MiB上限で拒否される。追加出力を減らす／packingや同Pass複数出力を整える容量工程は後続。1080p動作済みとはしない。
