# 静的Probeの作者coverageとBake budget

2026-10-06。「つぎよろしく」の対象。[Probe Reload統合](development-probe-pipeline-v1.md)の次工程。[実装・確認・残務](../plans/static-probe-quality-progress.md)を参照する。

## 制作の範囲

既存の標準C#による1〜2donor、距離weight、outside、GGX mipとBox parallaxを維持する。新しい固定PassやSample分岐を加えず、作者がdonorごとの寄与を型付きShader式で制御できる入口を追加する。

作者coverageは部屋・戸口・領域等の明示マスクである。自動geometry visibility、ray tracing、遮蔽物の自動検出として扱わない。Box parallaxはworld-aligned boxの出口近似であり、一般geometryの反射交差を保証しない。

## 型付きcoverage

Forward／DeferredのDiffuse／Specularの公開`Radiance`へ省略可能なcoverage factoryを接続する。contextにはGraph、receiverのworld position／Surface、donorのID／index／位置／半径を与える。作者は標準C#と型付きノードからfloat式を返す。

距離weightとcoverageを掛け、その有効weightをweighted sumとtotalの両方へ使う。coverage=0のdonorはoutside fallbackを妨げない。Diffuseのoutsideはirradiance／pi、Specularのoutsideはshading済みradianceという既存の違いを維持する。

coverageは有限な[0,1]を要求し、範囲外をclampして隠さない。別Graphの式は制作境界で拒否し、実GPUで不正値が発生した候補は既存の有限性検査で拒否して旧描画を保つ。factory省略時は既存IRとnode順を保つ。

guard結果は既存の型付きDivide検査へ通す。無効operandはSurface／Computeの検査状態へ記録し、後続のweight・min／max等でNaNが消えても失敗を保持する。有効factorの値は変えず、専用PassやABIは追加しない。

coverage式とUniformは通常のowned DPVへ保存する。SPB1／TPB1のschema、Cube binding名、各容量上限を変えない。Probe配置・範囲・Box・shapeの変更は公開宣言から再Buildし、TPBの同配置no-Cook更新と分ける。

```csharp
// warm/coolは作者がBakeした2個のStaticSpecularProbe。
var d = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
StaticProbeCoverageBuilder rooms = c => StaticProbeCoverage.HalfSpace(
    c, c.ProbeId == "warm" ? -Vector3.UnitX : Vector3.UnitX, 0, .4f);
var diffuse = MaterialDiffuseProbe.Radiance(d, d.Surface,
    [warm.DiffuseProbe, cool.DiffuseProbe], coverage: rooms);
var reflection = MaterialSpecularProbe.Radiance(d, d.Surface,
    [warm, cool], coverage: rooms);
var lighting = d.BuildRadiance("roomLighting", d.Graph.Add(diffuse, reflection));
// compose.Deferred("scene", "world", "view", lighting).Color
```

これはx=0の両側を選ぶ作者の領域式である。戸口や異なる部屋形状では`StaticProbeCoverage.Box`や他の公開ノードと組み合わせ、Sceneの実geometryを自動検出したとは扱わない。contextの型は`StaticProbeCoverageContext`、factoryは`StaticProbeCoverageBuilder`である。

## GPUなし見積もりと明示予算

`StaticProbeBakePlanning`が既存CaptureOptionsから費用を見積もる。品質の正規入口はCaptureSize／DiffuseSize／SpecularSize／Samplesであり、名称だけで画質や実時間を保証するpresetを設けない。

見積もりは6面HDR tensor bytes、Diffuse／全Specular mipのlogical bytes、現在CPU積分のiteration、SPB1保存bytesを区別する。GGXでは重み0のsampleを取得しないため、iterationを実texture sample呼出数と呼ばない。

CaptureのHDR tensor量は`96 × CaptureSize²` bytes。現在Captureが取得するColor／Depth／ID／互換Shadowや有限性診断は別であり、この値を総GPU readbackやVRAMと呼ばない。Device形式・Scene描画量・driverによる費用、CPU peak、総wallは別の実測である。

Specular Bakeは現在Diffuse積分を2回実行するため、見積もりも2回分を計上する。この工程で重複を除去したとは扱わない。CPU積分のcancelは現行の前後検査であり、細粒度cancelや時間切れschedulerは追加しない。

`StaticProbeBakeBudget`を渡した初回Bake／Rebakeは、optionsとSource／PackageをGPUなしで検査し、予算を検査してからRendererを作る。超過は具体的に拒否し、旧Assetを保持する。独立SPB1の1MiB、内DPV／TPB全体の各512KiB、既存wire上限を保つ。TPBで重複するCubeも実保存量へ含め、SPB単独の見積もりでTPB容量まで証明しない。

## 更新判断

`AssessUpdate(asset, package, source)`は既存`RequireCurrentSource`へ接続し、現在Sourceとの一致、または明示再Bakeが必要かをGPUなしで報告する。stale診断だけを更新必要に変換し、無効Source等の別エラーを隠さない。

作者が変更を確認して明示Bake／Rebakeし、必要ならTPB候補をConsoleへ渡す。毎Tickの自動Bake、Scheduler、動的GI、多bounce、streamingは今回の範囲へ含めない。Source hash一致は現在の入力依存照合であり、積分の真正性や一般GI品質の再証明ではない。

```csharp
var estimate = StaticProbeBakePlanning.Estimate(options);
var budget = new StaticProbeBakeBudget(
    MaximumCaptureRadianceTensorBytes: 96L * 32 * 32,
    MaximumConvolutionIterations: 100_000,
    MaximumSavedAssetBytes: 128 * 1024);
estimate.RequireWithin(budget); // optionsだけのGPUなし事前確認
var baked = StaticProbeBakePlanning.Bake(capturePackage, source, options, budget);
var asset = baked.Asset;

if (StaticProbeBakePlanning.AssessUpdate(asset, currentPackage, currentSource)
    == StaticProbeUpdateState.RebakeRequired)
{
    var next = asset.Rebake(currentPackage, currentSource, budget);
    // 成功したnext.Assetを受理する。旧assetはimmutableのまま。
}
```

`Estimate`はDiffuse／Specular CaptureOptionsと既存Assetの各overloadを持つ。上記budget数値は作者の選択例であり、全Sceneでの画質・時間・保存容量を保証しない。費用超過は`PROBE_BAKE_BUDGET_READBACK`／`PROBE_BAKE_BUDGET_CONVOLUTION`／`PROBE_BAKE_BUDGET_ASSET`、不正な上限は`PROBE_BAKE_BUDGET_VALUES`として拒否する。

## 主要確認

暖色／寒色の2室とpartition／戸口を持つ小型Sceneを使い、同じ2donor／Cubeの距離だけの混合と作者coverageを比較する。壁際の寄与、戸口の遷移、金属／非金属、roughness別を必要なROIで確認する。Box有無と限られたCamera地点を既存投影の独立slab計算と対応させる。

Forward／Deferred、owned cold復元、候補不正値での旧warm保持、通常画像readback0、正常GPU回収を対象とする。GPUなし見積もりと実SPB保存量、budget超過のGPU作成前拒否を確認し、Bake等のwallは同じ小型Sceneの観測値として記録する。一般品質、1080p更新性能／長期60、Console全旧回帰、LLM制作pilot／DF5、他GPU・Target、正式保存点は別受入である。
