# 公開Normal/Roughness Sampling — v1限定契約

2026-10-04、標準C#制作ロードマップS3。現在frame・単一Forwardの画面データをゲーム側Shaderへ公開する。NormalはSurface Materialが実際に照明へ渡した正規化World Normal、Roughnessは作者値[0,1]でありGGXの最小値clampとは分ける。

公開Forward出力にowner付きNormal/Roughness参照を追加し、型付き`normal2D`（Float3/WorldNormal）と`roughness2D`（Float/None）から任意UVを明示Samplingする。最初はNearest/Clamp/LOD0。背景はNormal/Roughnessとも0。面のvalidityは同UVの公開Depthが[0,1)かをcallerが確認する。Colorや無意味なBufferへ偽装せず、未対応のsampler/Stage/ownerを拒否する。

実装は必要なPlanだけでRGBA32_SFLOATの第三MRTを使用し、同じMaterial評価・同じDepth testでxyz=Normal、w=作者Roughnessを保持する。UIは追加attachmentへ書かない。Material schema2でsurface-data Shader製品を追加し、旧schema1の4製品/source/ABIは保持する。新製品を持たないMaterialのSurface要求は具体拒否。開発制作Jobは必要製品を自動Cookする。Deviceの色attachment数・format Sampled/ColorAttachment能力を検査する。

宣言と画像barrier、必要時の独立GPU診断、Inspect/出所、owned Plan/Package保存と別Renderer復元へ接続する。通常Drawへ画像readbackを足さない。Normal/RoughnessだけでDeferred/GI/SSR/AO/一般GBuffer全体の完成とはしない。

主要確認はWindows CoreCLR/NativeAOTの型/owner/LOD拒否、旧source/ABI維持、既知Normal/作者Roughnessと独立GPU値、custom Material Surface・背景・別UVのSampling、実Depthとの一致、候補失敗の旧warm保持、current保存/元Cook参照なし別PID復元、GPU回収。Console/SDK/1080p Present/他Target/長期性能/LLM効果は別工程。結果は[進捗](../plans/render-surface-data-progress.md)へ記録する。

## ゲーム側C#の最小制作例

次の関数は、同じUVのNormal・Roughness・Depthを読み、上向きの度合いと作者Roughnessで元のScene Colorを調整する。背景は元色を維持する。標準C#と公開Shader演算だけで組み立て、Native Shader文字列やエンジン内のPass列を編集しない。

引数の`sceneFrame`はゲームが構築した所有Scene Frame、`sceneId`と`viewId`はそのSceneとCameraの名前。`session`は`job.CreateSession`で作成した開発Sessionを使う。`settings`と`effects`には、そのSessionに適用するプロジェクトの描画設定・固定製品を渡す。既存Material Packageを指定する場合はsurface-data製品を持つschema2が必要で、旧schema1は暗黙に置換しない。Material Packageを省略した`CreateSession`は必要製品を自動Cookする。

```csharp
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

public static class GameSurfaceEffects
{
    public static RenderAuthoringApplyResult Apply(
        RenderAuthoringJob job,
        PipelineDevelopmentSession session,
        RenderSceneFrame sceneFrame,
        string sceneId,
        string viewId,
        RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects)
    {
        return job.TryApply(
            session, session.Revision, sceneFrame, sceneId,
            settings, effects,
            compose =>
            {
                var scene = compose.Forward("geometry", sceneId, viewId);
                var shader = new RenderShaderBuilder(RenderShaderKind.Color);
                var g = shader.Graph;
                var uv = g.Input<ShaderFloat2>("uv");
                var color = g.Input<ShaderFloat4>(
                    "color", ShaderSemantic.LinearColor);

                var normal = g.SampleNormal(
                    shader.Normal("normalRead", scene.Normal), uv);
                var roughness = g.SampleRoughness(
                    shader.Roughness("roughnessRead", scene.Roughness), uv);
                var depth = g.SampleDepth(
                    shader.Depth("depthRead", scene.Depth), uv);

                var up = g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal);
                var facing = g.Saturate(g.Add(g.Constant(.5f),
                    g.Multiply(g.Dot(normal, up), g.Constant(.5f))));
                var roughnessWeight = g.Add(g.Constant(.25f),
                    g.Multiply(roughness, g.Constant(.75f)));
                var shaded = g.Scale(color, g.Multiply(facing, roughnessWeight));
                var strength = shader.Uniform("strength", .5f);
                var changed = g.Lerp(color, shaded, strength.Expression);

                // ForwardのDepthは[0,1]。背景=1。同じuvでvalidityを確認する。
                var result = g.Select(g.Less(depth, g.Constant(1f)), changed, color);
                return compose.Color("surfaceEffect", scene.Color,
                    shader.Build("surfaceEffect", result));
            },
            RenderTargetProfile.WindowsLight);
    }
}
```

`TryApply`はC#宣言から必要なCook・Binding・Target Compileと実GPU候補検査を実行する。成功した候補だけを反映し、失敗とRevision競合では旧Rendererとwarm Historyを維持する。成功候補は現行契約に従ってHistoryをcold開始する。保存は成功後に`job.SaveCurrent(session)`で取得し、Cook先フォルダを参照しないowned DPV2/DPV3として復元する。Scene/SimulationのSnapshotとGPU History pixelsはこのPipeline保存に含めない。

別UVを調べる効果では、`uv`を公開式で変更し、Normal・Roughness・Depthの三つすべてに同じ変更後UVを渡す。現在pixelの`RenderViewInputs.SurfaceValidInput`を別UVの判定に流用しない。UVは左上原点の正規化座標で、範囲外はClampする。NormalとRoughnessはNearest・LOD0だけを扱う。World NormalをView Normalや色として暗黙に読み替えず、ゼロRoughnessを背景判定に使わない。

## 探索・検査と現在の範囲

CLIの`eng/shader.ps1 catalog --id pipeline.surface-data`で、公開入口・型・意味・必要Capability・制作例を取得する。`eng/shader.ps1 capabilities`は新しいColor/View/Compute ABI、Shader IRとPlanのschema6、物理RGBA32Fのpackingとvalidityを返す。これは実Device queryではなく、実機での対応可否はSessionのCapabilityと候補結果で確認する。

`ColorPipelinePlan.Inspect()`は`ReadsSurface`、各Sampleのkind・Resource ID・semanticを返す。`Composition.InspectResources()`は共有`surface-data`画像の形式・出所・usageを、`InspectPasses()`は読者Passの`surface-data-v1`要求を返す。Shader inspectでIRのSampleノードとCook製品へ辿れる。

現在の対象は単一Forward・現在frameのOpaque Surface、Colorと数値Computeの読取り。Motion、前frameのSurface、再投影、複数View、一般Image書込み、透明Surface、DeferredやMaterialからの画面データ読取りはこの契約に含めない。便利な効果は、上記の公開Pass/Resource・所有・候補検査の上へ追加する。
