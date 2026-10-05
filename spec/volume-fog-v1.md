# 公開C# Volume Fog v1

追加の[一般ShaderのShadowと影付きFog](render-generic-shadow-fog-v1.md)では、公開medium callbackが各積分点のtyped Visibilityを散乱radianceへ掛ける。以下は影なしの初回契約を保持し、Shadowを暗黙に読む挙動へ変更しない。

## 状態と適用範囲

2026-10-05の Cascade → Volume Fog → 反射Probe／GI という実装順に従う限定契約。初回は公開View、数値Compute、Color、Resource、制作Jobの既存経路上で、影なし・単一View・単frameのsingle scatteringを構築する。公開APIのコード追加と、実Cook／GPU／Consoleによる確認の完了は分ける。この文書自体は実測・実GPUの受入証拠ではない。

- [標準C#制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md) S5／体積Fog lane。
- [UE対応表](ue-rendering-capability-roadmap.md) R18。
- [View入力](render-view-inputs-v1.md)、[公開一般Pass](general-render-passes-v1.md)、[Deferred契約](deferred-pipeline-v1.md)を再利用する。
- 制作側は [VolumeFogShader](../src/Engine.Rendering/VolumeFogShader.cs) の型付き式と [VolumeFogAuthoring](../src/Engine.Rendering.Vulkan/VolumeFogAuthoring.cs) の公開構成を使用する。内部固定Passや特定Sample分岐を追加しない。

通常のDrawでは画像readback／CPU画像転送を要求しない。密度／lightの作者式はGPUで実行され、権威あるSimulationへ自動還流しない。通常のCook／所有Package／失敗候補の旧版保持と同じ経路を使う。

## 制作APIと型

`VolumeFogAuthoring.Build(compose, scene, prefix, options, medium?)` は、`IRenderScreenOutputs` の同View DepthとHDR ColorからFogを構築する。`Build(compose, scene, input, ...)` は作者が選んだ同Viewのlinear HDR中間Colorに合成する入口である。`input` が同一Viewの画像領域であることは作者の契約とし、別Viewを装う接続は対応範囲外である。

`VolumeFogOptions` は `Steps`（8または16、既定8）、`StartDeviceDepth`（[0,1)、既定0）、`MaxDistance`（有限・正・最大1,000,000 world units、既定32）を宣言する。既定の均一媒体には `Extinction`（逆world distance、既定0.04）、`ScatteringRadiance`（非負linear HDR、既定RGB 0.3／0.4／0.5）を使う。

媒体factoryは一度だけ `RenderShaderBuilder` を受け取り、UniformやResourceを宣言してから `VolumeFogSampleBuilder` を返す。sample callbackは構築時に各Stepの式を作る。実行時のCLR callbackや任意C#メソッドのGPU変換ではない。

| 型 | 契約 |
| --- | --- |
| `ShaderVolumeFogRay` | per-pixel WorldPositionのOrigin、WorldDirectionのDirection、world unitsのDistance |
| `ShaderVolumeFogPoint` | WorldPosition、RayDirection、開始点からのworld Distance、StepIndex／StepCount |
| `ShaderVolumeFogSample` | 非負scalar Extinctionと非負linear HDR ScatteringRadiance |
| `ShaderVolumeFogResult` | RGB散乱、scalar透過率、数値float4 Record |
| `VolumeFogComposition` | Source／Input、Record Buffer、Output Color、2 PassのID／Definition、開始深度／最大距離／既定媒体のtyped Parameter |

`ScatteringRadiance` は、作者が構成した **albedo × incident radiance × phase** である。媒体の単位距離あたりの散乱源は `Extinction × ScatteringRadiance`。SceneのLightやShadowを暗黙に読むことはない。純吸収はRadiance=0、空媒体はExtinction=0。自発光Volume、RGBごとの吸収、複数散乱は初回の契約外である。

一般ComputeのUniformは数値semanticなので、RGB Uniformは `VolumeFogShader.LinearRadiance` で意味を明示して接続する。`HeightExtinction` は基準高さより下を一定、上を指数減衰とする公開式、`BoxExtinction` は作者指定のWorld AABB内だけに媒体を置く公開式である。両者を必須の媒体モデルにせず、作者callbackから独自のtyped式や宣言したResourceを接続できる。

## ViewとDepth終端

rayの開始位置は指定UV／StartDeviceDepthから再構築する。`IncidentDirection` はperspectiveではEyeからその位置への方向、orthographicではView Forwardを返す。**orthographicのOriginもUVごとに異なる開始面位置**にする。開始面より手前の媒体は積分しない。

foregroundのDepthが[0,1)で有効なら、その同UV位置までのray投影距離を `MaxDistance` で制限する。foregroundが開始面より手前なら距離0。clear Depth=1はsurface再構築がinvalidでも正常な背景として扱い、`MaxDistance` まで積分する。Depth=1のWorldPosition=0を終端として使わない。

UV／Depth／開始深度／最大距離、開始位置、方向、foreground再構築や投影距離に非有限／不正域があれば診断NaNへ接続する。foregroundのray距離が負で、Depth上は開始面より奥という不整合も拒否する。任意の投影形式やReverse Zを一般保証しない。通常のVulkan Depth 0→1と、既存View再構築が成立する有限Cameraを初回範囲とする。

## 積分・保存する数値

全距離をN=8または16の等間隔区間に分け、各区間の中点をsampleする。区間内のExtinctionとScatteringRadianceを一定として積分する。`ds = distance / N`、`tau = extinction * ds` とすると、各区間は次になる。

```text
a = exp(-tau)
opacity = 1 - exp(-tau)
L_next = L + T * opacity * sampleRadiance
T_next = T * a
L_initial = RGB(0), T_initial = 1
```

小さいtau（tau<0.001）のopacityは `tau * (1 - tau/2 + tau²/6 - tau³/24)` とし、`1-exp(-tau)` の桁落ちを避ける。Density0ではopacity0／a1、大きい正の光学厚ではexpの負側underflowを許しopacity1／透過0へ近づく。密度・積分入力に負値や非有限値があれば正の値への暗黙clampで救済しない。typed numeric Computeの各演算結果、Native戻り値とRecordを既存finite検査へ接続する。Nativeの内部中間値が全て自動検査されるとは主張しない。

`Record` は **float4(RGB=L, alpha=T)** で、semanticはNone。RGBはlinear HDR散乱、alphaは[0,1]の透過率である。Color consumerは `output.rgb = input.rgb*T + L`、`output.a = input.a`。Tone／sRGB変換より前に接続する。

`ReadPipelineTensor(fog.Record.ResourceId)` は要求時に全4成分を読む公開診断であり、通常表示は読む必要がない。sample count／pass source map／Cook製品／Uniform／数値BufferのIDを既存Plan Inspectと所有保存へ残す。現在値の保存／cold復元にcallbackのCLR closureやGPU pixel checkpointを保存しない。

## Pass・Resource予算と候補

標準helperはRender extentのfloat4 Buffer 1個と、`user-<prefix>-integrate`（数値Compute）、`user-<prefix>-composite`（Color）の2 author Passを作る。1920×1080のRecord本体は33,177,600 logical bytes。別Color出力、Uniform／Pipeline／GPU allocation alignment等は別容量であり、この値を全追加VRAMとは扱わない。

Shader IRは既存の4096 Node／64 Parameter／32 Native／8 Resourceの上限を維持する。helper自身の有限展開に加え、作者callbackが作る式も同じ上限で検査する。容量超過はそのNodeや型・接続の具体診断で失敗し、Step削減や式削除を暗黙にしない。

Color Planの既存上限はauthor Pass 16、author Pass＋History store 17、Buffer 16、Graph Resource 64／Pass32である。helperは **Fog2 Pass＋後続Target Tone1 Pass** の空きを事前確認し、不足なら `VOLUME_FOG_PASS_BUDGET` に現在数と期待値、修正Hintを付けて拒否する。ID重複／Buffer上限もCook前に拒否する。他のTarget効果や全Graph Resource容量は既存のPlan／Target検査で判定する。

Hi-Z3＋AO／SSR空間Temporal＋4 Historyが使い切る構成へ、そのままFog2 Passを足せるとはしない。必要になれば同じ公開契約のGraph容量を検証付きで拡張する。効果の暗黙削除は行わない。StorageBudgetは作者が指定したPlanの値を保ち、helperが増額・減額しない。

## 標準C#例

均一媒体は最小の構成で制作できる。

```csharp
var scene = compose.Forward("scene", "world", "view");
var fog = VolumeFogAuthoring.Build(compose, scene, "fog",
    new VolumeFogOptions { Steps = 8, MaxDistance = 32f,
        Extinction = .04f, ScatteringRadiance = new Vector3(.3f, .4f, .5f) });
return fog.Output; // TargetがToneを追加する前のlinear HDR。
```

同じDepth／Color契約のDeferred producerにも同じhelperを接続する。高さによる媒体と作者が与える照明色も、公開C#だけで構築できる。

```csharp
var fog = VolumeFogAuthoring.Build(compose, scene, "height-fog",
    new VolumeFogOptions { Steps = 16, MaxDistance = 48f }, shader =>
    {
        var density = shader.Uniform("density", .08f);
        var height = shader.Uniform("height", 0f);
        var falloff = shader.Uniform("falloff", .7f);
        var sunlight = shader.Uniform("sunlight", new Vector3(.5f, .4f, .3f));
        var g = shader.Graph;
        var radiance = VolumeFogShader.LinearRadiance(g, sunlight.Expression);
        return point => new ShaderVolumeFogSample(
            VolumeFogShader.HeightExtinction(g, point.WorldPosition,
                density.Expression, height.Expression, falloff.Expression), radiance);
    });
return fog.Output;
```

factoryでcapturedしたtyped Parameterや、既定媒体の場合は `fog.Extinction`／`fog.ScatteringRadiance` 等から `Definition.WithParameter` →既存 `SetParameters` へ値だけを更新できる。IR／ABIが同一ならCookや構成再生成を要求しない。ただし値の有限性とGPUでの媒体域検査を省略しない。

## 最小の確認と後続

初回確認は以下を対象にする。未実施結果を完了扱いにしない。

確認入口は `Engine.Rendering.PipelineProbe volume-fog-probe --engine-root <root> --output <new> --gpu --shaders <compiled>`、別PID復元は `volume-fog-restore --payload <volume-fog.dpv> --output <new> --build-hash <hash>`。Probeの [VolumeFogChecks.cs](../src/Engine.Rendering.PipelineProbe/VolumeFogChecks.cs) は64×48の限定fixtureであり、実行前の記載をpassedと扱わない。

1. Windows CoreCLR／NativeAOTの有限Shader生成、8／16のNode・製品予算、Forward／Deferredの公開構成。
2. 均一媒体の独立double参照：`T=exp(-density*D)`、`L=radiance*(1-T)`。Density0、純吸収、小tau／高tau、背景max距離、foreground Depth clip、開始面手前、透視／直交を区別する。
3. 高さ／AABBを作者callbackで構築し、独立CPUの中点積分と数値Recordを比較する。未知の媒体やlight式を固定Sampleへ分岐しない。
4. 型／owner／不正Step／媒体負値／非有限／容量／候補失敗の旧版保持、Parameter更新noCook、現在値owned保存と別PID cold復元。
5. 通常Draw画像CPU転送0、必要時Record Inspect、GPU／Native資源の正常回収。Consoleが既存所有構成を表示・保存できる場合に限定して実Presentを確認する。

初回はShadowなし。一般Computeのtyped Scene Light／Shadow／Cube Binding、Cascadeでの媒体遮蔽、light shaft、Volume3D／froxel格子、低解像度とDepth edge-aware upscale、Temporal履歴／複数散乱／動的Volume／一般動画品質、長時間60FPS、他Targetは後続である。これらを影なしsingle-scatteringの前提へ一律に置かない。次段階のScene specular Probe／GIも独立の公開Cube・Bake Job・材質式から接続する。
