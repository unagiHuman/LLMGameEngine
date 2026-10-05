# 公開Depth階層・SSR精密化・空間フィルター — v1限定契約

2026-10-04の[容量・1080p拡張](screen-capacity-and-1080p-v1.md)でRender相対Hi-Zと明示Buffer予算、lossless DPV4保存を追加した。[新しい確認結果](../plans/screen-capacity-and-1080p-progress.md)では16 / 4を512KiB内に保存し、実AOを含むfull1080pのGPU描画 / 別PID Presentを測定している。以下の8 / 2保存例と16 / 4容量超過は最初の確認時点の履歴であり、現在の保存上限は変えていない。

2026-10-04の継続「よろしく」。[標準C#制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md)のS3 / S5について、既存[AO / SSR](screen-space-effects-v1.md)と[Temporal AO / SSR](temporal-screen-space-effects-v1.md)を公開Resource / Passの上で拡張する。本書はAPIと限定契約を記載し、実行結果は[進捗](../plans/screen-space-quality-progress.md)へ記録する。Windows CoreCLR / NativeAOTの限定主要経路を確認した。数値一致を広範囲動画画質や性能の認証へ読み替えない。

長期計画のRendering / Simulation境界、週次計画W65のResource依存・寿命とW74の数値 / 画像比較、[長期描画設計](llm-rendering-development-architecture.md)の型付きIR・RenderGraph・Surface Reflectionを関連参照とする。原計画の週全体やUE相当の描画全域を完成させる契約へ広げない。

## 公開構成と所有境界

作者はゲーム側の標準C#からDepth階層の各数値Buffer・Compute、SSR、現在信号の空間フィルター、Temporal Resolve、合成、History Store / Resetを宣言する。便利APIは公開Shader式を生成し、同じ制作Job、Cook / Binding、実GPU検査、候補交換、Inspect、現在値の所有保存へ接続する。エンジン内の固定Pass列やSample専用分岐を通常制作で変更することを要求しない。

対象は単一View / 不透明rigid / Nearest Sampling。GPU結果は視覚側の信号であり、権威あるSimulation Stateへ戻さない。Render extentが決まった後に固定寸法の階層を宣言する。extentの変更は新しい構造候補を作り、旧Rendererを部分的に変更しない。

## Depth階層

`ScreenDepthExtent(width, height)`は各軸1〜512。`Downsampled`は各軸の`ceil(size / 2)`、`AtLevel(level)`はこの処理を繰り返す。levelは0〜9で、1×1に到達した後の余分なlevelは拒否する。`ScreenDepthHierarchy`はFloat4 / Noneの数値Recordを生成・縮約・Sampleする。実Storageは既存の`RenderStorageBuffer`であり、一般Image / mip / subresourceを追加した契約ではない。

|API / Record|契約|
|---|---|
|`DepthRecord(graph, deviceDepth)`|`(minimum, maximum, anySurface, allSurface)`。葉は有効なdevice Depthに対し`(d,d,1,1)`、背景Depth1は`(1,1,0,0)`|
|`Seed(graph, depth, uv, baseExtent)`|現在DepthのNearest texel中心から葉を生成。宣言したbase extentが実View / Depth extentと一致することを検査|
|`Reduce(graph, source, uv, sourceExtent)`|同じownerのFloat4 / None StorageBufferをNearest / Clampで読み、最大2×2の既存子セルからmin / max / any / allを作る。出力は`sourceExtent.Downsampled`へ宣言|
|`Sample(graph, source, uv, baseExtent, level)`|指定levelのRecordとMinimum / Maximum / AnySurface / AllSurfaceを返す。UVに対応する元Depth画素から、その画素を含む階層セルを選ぶ|

device Depthは現在のVulkan契約の0〜1。逆Zや別のDepth規約を暗黙に解釈しない。minimum / maximumは背景の1も含む。背景を含むセルは`anySurface=1, allSurface=0, maximum=1`、全背景は`(1,1,0,0)`。any / allは0または1の厳密値で、`all <= any`。有効面だけの最大値やcoverage比率ではない。範囲、順序、coverageとmin / maxの整合性が壊れたRecordは非有限出力として候補検査へ伝え、有限の代替値へ黙って置き換えない。

NPOTで欠ける子セルは端セルを重複して読む。min / maxと論理union / intersectionは冪等なので、存在する元画素の縮約と同じになる。Sampleは`basePixel = min(floor(clamp(uv,0,1) * baseExtent), baseExtent-1)`、`cell = floor(basePixel / 2^level)`で対応を決める。元UVをそのまま縮小levelへNearest Sampleする方法では、13×7等のNPOTでグループ境界がずれるため採用しない。画面外の有限UVは背景Record、非有限UVは候補拒否へ接続する。

型・ownerは構築時に検査する。`SCREEN_DEPTH_EXTENT` / `SCREEN_DEPTH_LEVEL` / `SCREEN_DEPTH_RESOURCE`と共通owner診断を返す。Seedの実extent不一致、非有限または範囲外Depth、無効な階層Recordは出力の有限性検査で候補を拒否する。作者は各producer / consumerのextentとNearest / Clampを明示し、Shader式の引数だけで接続先Bufferの実寸を検査済みと扱わない。

通常の制作では`Engine.Rendering.Vulkan.ScreenDepthHierarchyAuthoring.Build(composer, id, depth, extent, levels)`から各BufferとComputeを宣言できる。`Bind(shader, name, buffer, baseExtent, level)`は実Bufferの固定extentがそのlevelと一致するか検査し、Nearest / Clampの`ShaderScreenDepthLevel`を返す。不一致は`SCREEN_DEPTH_BINDING_EXTENT`。低水準の`Reduce` / `Sample`へ直接つなぐ時の実寸 / filter / addressは作者の責任であり、helper経由の検査範囲と区別する。

## 条件付きSampling

`ShaderGraphBuilder.SampleWhen(resource, uv, lod, enabled, fallback)`は通常のFloat4 Resource、`SampleDepthWhen(resource, uv, enabled, fallback)`はNearest Depthを対象にする。enabledがtrueの場合だけそのfetchを実行し、falseなら明示fallbackを返す。Motion / Surface Identityを通常のFloat4 Resourceへ暗黙変換しない。

これはSSA式DAGのlazy subgraphではない。UV、enabled、fallback、その他のupstream式は通常通り評価する。fetch直前へ渡すUV / LOD / fallbackはtrue / falseの双方で有限性を検査する。falseでもこれらの検査や既存Divide / View / 数値Computeのguardを隠すことはできない。CPU evaluator、Color / 数値ComputeのGPU生成へ同じ条件付きfetch入力検査を接続する。

この追加によって、全ての上流Color算術のoverflowや、一般の未使用Native式の非有限中間値を必ず拒否する契約へ広げない。CPUの上流overflow拒否と、GPUへ明示qNaNのUVを渡した拒否検査は別の確認である。一般の構造化if / loopや副作用のある分岐も今回の範囲に含めない。

条件付きSamplingまたは後述の`ViewDepthMonotonic`操作を含むShaderだけIR schema12を使用する。既存IR / Motion-only schema10 / Surface Identity schema11、ABI、Plan schema8、旧生成sourceを維持する。新ABI / descriptor / attachmentを増やすための専用経路は設けない。IR parse / validation、CPU参照、GPU生成と所有保存は同じschemaを扱う。

## SSR精密化と単一levelのDepth拒否

既存`ScreenSpaceReflection.Trace`の固定step契約と旧出力を維持し、別入口`ScreenSpaceReflectionQuality.TraceRefined(graph, color, depth, normal, roughness, maxDistance, thickness, maxRoughness, steps=16, refinementSteps=4, hierarchy=null)`からSSR精密化を選ぶ。Radiance / Hit / Confidence / HitUv / HitDistance、world単位のmaxDistance / thickness、maxRoughness、steps8〜64と現在Viewの制約は既存SSRを継承する。精密化の反復数は構造引数の1〜8。`ShaderScreenDepthLevel(resource, baseExtent, level)`で作者が選んだ公開階層を指定する。階層のbaseExtentと実View / Depthが不一致ならConfidenceを非有限として候補検査へ伝える。HitのBoolだけを構成validationの代替にしない。

固定stepの前回・現在sampleが共に有効で、同じNearest Depth texelを選び、rayとそのSurfaceのViewDepth差が負から非負へ変わる時だけbracketを作る。既存のroughness条件と自己交差回避条件も必要。march中は最初のeligible bracketの距離区間、donor texel、Depthだけを保存し、march後にその一つを1〜8回二分する。各march位置で二分を繰り返す構造にはしない。

同時に、全marchの旧coarse first hitを別に保持する。精密化の正側候補が同じtexelに留まり、既存hit条件を満たし、coarse hitがないかcoarse hitより手前にある場合だけ差し替える。無効surface、画面外、Depth不連続を跨ぐ候補を精密化の証明に使わず、反復中も同じtexelの条件を保持する。最初のbracketが精密化後のhit条件を満たさなければ旧coarse結果を保持し、後続bracketの追加精密化は今回行わない。

旧coarse stepがthicknessをovershootしていても、有効な同texel bracketから精密化した点が既存hit条件を満たせばhitを得られる。bracketのないcoarse missからhitを推測しない。精密化が薄い面の見落としをすべて回復するとはしない。旧`Trace`は変更しない。

作者は生成した階層の単一levelを任意に選んでSSRへ接続できる。`RenderViewShader.DepthIsMonotonic(graph, texelUv)`はBoolを返し、現在inverse VPから、その固定UVでdevice Depth0〜1がViewDepthへ単調増加するか確認する。homogeneous分母が区間内にpoleを持たず、ViewDepthの微分が正であることが必要。IR操作名は`ViewDepthMonotonic`で、公開Color / 数値Computeの既存View ABIを使う。falseは単調増加の証明が得られないことを示し、Camera全体が無効とは扱わない。

ray probeのViewDepthを、実Nearest Depthのfine texel中心UVで`Reconstruct(texelUv, range.Minimum)`したViewDepthと比較する。単調性が確認でき、minimumの復元が有効で、probeがminimumより手前にある時だけfull-resolution Depth fetchを条件付きで省略する。異なるUV間のdevice Depth大小だけで安全性を推測しない。単調性がfalseなら通常のfine Depthを取得して従来coarse hitを検査する。anySurface=falseの空セルは取得を省略できる。背景を含むセルの`allSurface=false`を使って、背後のsurfaceがないと推測しない。coarse hit採用と精密化は実際のNearest Depthで検査する。

これは単一levelの保守的なfront-only拒否である。mipを上下しながら交差まで飛ばす階層ray traversal、DDA、Hi-Zによる長距離stepの省略、GPU cullingを実装した契約ではない。実際のfetch回数やGPU時間の改善は別途測定し、条件付き命令の存在だけで速度向上を認証しない。

## AO / SSRの空間フィルター

公開Shader式で現在信号の3×3近傍を読む。source、`SurfaceGuideRecord`の`(deviceDepth, WorldNormal.xyz)`、`SurfaceIdentity`の厳密low16 / high16 chunkを全てRender extentへ作り、Nearest / Clampで接続する。Depthのtexel幅を足幅に使い、画面外UVのtapはskipする。端へのClampでtapを増やす平均にはしない。

`ScreenSpaceDenoise.AmbientOcclusion(graph, signal, guide, identity, viewDepthTolerance, normalCos)`と`Reflection`はFloat4 Recordを返す。AO signalはStorageBuffer / None、SSR signalはColorBuffer / LinearColor、guide / identityはStorageBuffer / Noneを要求する。別kind / semanticは`SCREEN_DENOISE_RESOURCE`、別ownerは共通Shader / Resource owner診断で拒否する。近傍の空間weightは分離kernel`[1,2,1] × [1,2,1]`で、中心4、軸隣接2、対角1。

現在 / tapのGuideが有効で、Viewから復元したworld単位のViewDepth差が閾値以内、World Normalのcosineが閾値以上、両identityのlow16 / high16が厳密一致するtapだけを受け入れる。閾値は有限で、Depth toleranceは0より大きく、Normal cosineは0〜1。uint全体をfloatへ変換した近似比較、NaNのbit pattern、同じDepthだけのsurface一致を使わない。登録世代の時間方向照合は既存Motion / Temporal側の責務である。

|信号|受け入れたtapの計算|
|---|---|
|AO|Float4 / Noneの`(visibility,0,0,valid)`から、validなvisibilityを空間weight付き平均。中心背景はvisibility1 / invalid|
|SSR|linear Float4の`(Radiance.rgb,Confidence)`。`W=ΣspatialWeight`、`C=Σ(spatialWeight * Confidence)`、`P=Σ(spatialWeight * Confidence * Radiance)`とし、RGB=`P/C`、Confidence=`C/W`。C0なら0|

SSRのWにはSurface gateを通ったmiss tapも含み、Confidenceは0として寄与する。confidence付きRGBを平均した後にconfidenceを再度掛けて暗くする誤りを避ける。中心がcurrent missなら出力を0に保ち、近隣hitで穴を埋めない。異なるObjectId / Depth / Normalの信号を混ぜない。受け入れたAO / SSRの値・validity / confidence・閾値に不正があれば非有限出力として候補を拒否する。

この局所処理は単一3×3 filterである。variance / atrous / roughness別kernel、SSR hit位置や反射元Motionによる照合、独立解像度の再構成、任意radius / sample数、広域denoiseを認証しない。正常な数値出力と一般動画画質の改善を区別する。

## 標準C#で階層と空間filterを宣言する例

`RenderAuthoringJob.TryApply`のcomposer callback内で使う。実Renderer / Depthが13×7の時の5level例で、1×1を含む。作者がbufferと各writerを宣言し、公開Computeの依存から同期を生成する。

```csharp
var scene = c.Forward("scene", "world", "view");
var baseExtent = new ScreenDepthExtent(13, 7);
var levels = new RenderStorageBuffer[5];
for (int level = 0; level < levels.Length; level++)
{
    var extent = baseExtent.AtLevel(level);
    levels[level] = c.Resources.StorageBuffer($"depth-{level}",
        new RenderBufferExtent(extent.Width, extent.Height));
    var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
    var g = shader.Graph;
    var uv = g.Input<ShaderFloat2>("uv");
    var record = level == 0
        ? ScreenDepthHierarchy.Seed(g, shader.Depth("depth", scene.Depth), uv, baseExtent)
        : ScreenDepthHierarchy.Reduce(g,
            shader.Buffer("children", levels[level - 1], TextureFilter.Nearest,
                TextureAddress.Clamp), uv, baseExtent.AtLevel(level - 1));
    c.Compute($"depth-{level}", levels[level], shader.Build($"depthLevel{level}", record));
}
```

通常制作では上の手動loopの代わりにBuild / Bindを使える。以下は13×7で3levelだけを作り、level2をSSRへ接続する例。`guideData` / `idData` / `aoData`は[Temporal制作例](temporal-screen-space-effects-v1.md#標準cでの制作例)と同じ公開Computeで現在frameから生成済みのRender extent Buffer。`c` / `scene` / `baseExtent`は上のcallbackの入力を使う。構造引数は小さい8step / 2反復を明示する。

```csharp
var hierarchy = ScreenDepthHierarchyAuthoring.Build(c, "hiz", scene.Depth,
    baseExtent, levels: 3);
var ssr = new RenderShaderBuilder();
var hit = ScreenSpaceReflectionQuality.TraceRefined(ssr.Graph,
    ssr.Color("source", scene.Color, TextureFilter.Nearest),
    ssr.Depth("depth", scene.Depth), ssr.Normal("normal", scene.Normal),
    ssr.Roughness("roughness", scene.Roughness),
    ssr.Uniform("distance", 2.4f).Expression,
    ssr.Uniform("thickness", .08f).Expression,
    ssr.Uniform("maxRoughness", .5f).Expression,
    steps: 8, refinementSteps: 2,
    hierarchy: ScreenDepthHierarchyAuthoring.Bind(ssr, "hiz", hierarchy[2],
        baseExtent, level: 2));
var currentReflection = c.Color("reflection-current", scene.Color,
    ssr.Build("reflectionCurrent",
        TemporalScreenSpaceEffects.ReflectionRecord(ssr.Graph, hit)));

var spatialAo = c.Resources.StorageBuffer("ao-spatial", RenderBufferExtent.Render);
var a = new RenderShaderBuilder(RenderShaderKind.Compute);
var aoRecord = ScreenSpaceDenoise.AmbientOcclusion(a.Graph,
    a.Buffer("signal", aoData, TextureFilter.Nearest),
    a.Buffer("guide", guideData, TextureFilter.Nearest),
    a.Buffer("identity", idData, TextureFilter.Nearest),
    a.Uniform("depthTolerance", .15f).Expression,
    a.Uniform("normalCos", .9f).Expression);
c.Compute("ao-spatial", spatialAo, a.Build("aoSpatial", aoRecord));

var r = new RenderShaderBuilder();
var reflectionRecord = ScreenSpaceDenoise.Reflection(r.Graph,
    r.Color("signal", currentReflection, TextureFilter.Nearest),
    r.Buffer("guide", guideData, TextureFilter.Nearest),
    r.Buffer("identity", idData, TextureFilter.Nearest),
    r.Uniform("depthTolerance", .15f).Expression,
    r.Uniform("normalCos", .9f).Expression);
var spatialReflection = c.Color("reflection-spatial", currentReflection,
    r.Build("reflectionSpatial", reflectionRecord));
```

続いて既存`ResolveAmbientOcclusion`の現在Record / 近傍sourceを`spatialAo`へ、`ResolveReflection`の現在Record / 近傍sourceを`spatialReflection`へ接続する。Guide / IdentityのReproject、効果別History、Resolveした信号へのStoreと型付き`ApplyAmbientOcclusion` / `AddReflection`による合成は[既存Temporal例](temporal-screen-space-effects-v1.md)と同じ公開契約を使う。これで作者がspatial→temporal→compositeを選べる。空間処理だけを使う場合は、両Recordを直接型付き合成へSampleし、追加のHistoryを宣言する必要はない。

作者は必要な段と順序を選ぶ。HistoryへのStoreはResolveした信号に明示接続し、Guide / Identity / AO / SSRの既存4枠以内を維持する。効果・照明・反射元の変更時に蓄積を続けるかResetするかも作者が選ぶ。制作例の小さい構造引数は品質の推奨値や一般Sceneの受入値ではない。

## 検証・診断・予算

事前受入はDepthの独立CPU縮約 / NPOT mapping、SSR交差と精密化の独立world-space参照、空間filterの独立数値参照、条件付きfetchのtrue / false、型 / owner / 無効値拒否を対象とする。Windows CoreCLR / NativeAOTの実GPUで出力差を測り、旧SSR・Temporalの直接関連回帰、現在値の所有保存 / 元制作参照なしcold復元・別PID、候補失敗の旧warm History / Revision保持、正常資源回収を確認する。実際の試験数・許容差・失敗原本・Source範囲は進捗資料で報告する。

探索は`eng/shader.ps1 catalog --id screen-space.effects`、能力一覧は`eng/engine.ps1 render capabilities`へ接続する。Plan Inspectから公開Pass / Buffer / Shader製品 / View操作を辿り、要求時のCapture / Tensorで階層Recordと現在 / 空間filter / Temporal信号を取得する。通常Drawへ画像readback / CPU画像copyを追加しない。日常確認は`eng/verify-screen-space-quality.ps1 -OutputDirectory <new> -Gpu`で、CoreCLR / NativeAOTを逐次Build / GPU実行し、直接関連するTemporal AO / SSRと各別PID復元 / 回収を確認する。

fixed buffer1〜512、最大16Buffer / 16作者Pass、History4、Native関数32、Shader製品1MiB、DPV3保存512KiB / 展開8MiBなどの既存予算を維持する。最大構造引数や既定16step / 4反復を含む全構成がCook / 保存できる保証ではない。階層level・効果・History・後置効果を含む構成が予算を超えれば具体的に拒否する。診断Passを外す、step / 精密化数を減らす場合は作者が構造変更を明示し、エンジンが暗黙に削除・簡略化しない。16 / 4から8 / 2へ変更した構成の画像同値は要求せず、変更後の構成を別に数値検証する。

今回の新実Sceneは16×16、合成DepthのNPOT検査は13×7の5levelから17×11へのSample。新空間filterとTemporal Resolveを同時に組み立てた構成、1080p性能・安定60FPS、広範囲の静止画 / 動画品質、Console / SDKの新構成統合、他Target Runtime、複数View / skin・deformer・透明、反射元Motion / 画面外反射、GPU validation layer、LLM制作成功率 / 操作数 / 修正回数 / 完成時間、clone / CI / 正式保存点は今回の数値 / lifecycle検証とは別の受入である。
