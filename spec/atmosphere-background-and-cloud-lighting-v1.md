# 大気の背景GPU準備と雲照明LUT v1

2026-10-07。工程10.49。初回5段階は[大気transport](atmosphere-transport-v1.md)、Retainedと低解像度は[再利用LUT](atmosphere-volume-performance-v1.md)を継承する。本工程は既存の公開Shader／Pass／Resourceと候補交換を使う追加で、R19全品質の完成ではない。

## 公開C#の雲照明格子

```csharp
var medium = new VolumetricCloudParameters {
    LayerMinimum = new(-160f,40f,-260f), LayerMaximum = new(160f,80f,-90f),
    ExtinctionPerWorldUnit = new(.0035f), Coverage = .65f,
    SunDirection = sky.Model.Parameters.SunDirection,
    SolarIrradiance = sky.Model.Parameters.SolarIrradiance
};
var light = VolumetricCloudLightingLutAuthoring.Build(c, "weather", medium);
var cloud = VolumetricCloudLowResolutionAuthoring.Build(c, scene, input, "weather",
    new() { Medium = medium },
    new() { DownsampleLevel = 2, UseComputePair = true }, lightingLut: light);
return cloud.Output;
```

これは3D Texture Backendではなく、XYZの両端を含む数値格子をRGBA32F Bufferへ格納する公開recipeである。格子(x,y,z)はatlas(x+z×XSamples,y)。既定16×8×16／256×8／32KiB。各軸8／16／32、太陽側midpoint積分4／8／16、論理128KiB以内とatlas各軸512以内を検査する。既存の数値容量、32 Native関数、4096ノード、8 sampled resource、Pass・保存予算は変えない。

一般API `ShaderGraphBuilder.LoadBufferTexel(buffer, texel)`はFloat4／None storageBufferからbase levelの1 texelを読む。座標はFloat2／Noneの有限な整数x/yで、非整数、負、範囲外をGPU診断へ接続する。filter／address／LODによる補間を行わず、packed R32／RG32／RGBA32と従来scalar／vector descriptorを維持する。使用時だけShader IR20となり、単一／二出力の両宣言を保存する。未使用のIR1〜19、Binding ABIとPlan18は維持する。LUT readerはこの公開操作で8点を読み、runtime samplerの全filter分岐を毎点へ展開する費用と製品容量を削減する。

RGBは箱内の点から太陽までの雲自身のBeer–Lambert透過率、alphaは1。太陽energy、phase、albedo、大気透過、world Shadowは含めない。`VolumetricCloudShader.SolarTransmittance`は直接積分を公開し、`VolumetricCloudLightingLutShader.Generate/Transmittance`は生成と8 knot trilinear読取を公開する。`Bind`のmetadataはNearest／Clampだが、readerは整数texelを直接読み、このsampler設定を使わない。元のworld positionとBoxを検査し、箱外、非finite、unit範囲外やalpha不正をNaN診断へ接続する。単なるclampで箱外照明を正当化しない。View rayが箱へ当たらない場合だけ、長さ0の自己遮蔽queryを箱境界へ有界化してidentity輸送を維持する。

ProducerはRetained／WhenInputsChange。通常Camera移動、太陽energy、phase、albedoの変更は生成依存ではない。Box、Extinction、SunDirection、Coverage、既定密度のfrequency／offsetと作者のdensity式・Uniform／資源が依存である。accepted DrawのFence完了後にcache世代を確定し、新GPU ownerはcoldから生成する。通常表示のCPU LUT upload／readbackは不要。

通常／低解像度Cloud Buildの最後のoptional `lightingLut`に接続する。省略時は従来の4点太陽積分を維持する。接続時は同owner、依存するf32全bits、同density delegate参照を検査する。custom densityはproducerとconsumerに同じpure factoryを渡す。同delegateでも可変closureの意味一致を証明するものではなく、作者が同じ宣言とowned依存を構築する。

関連係数の変更は完全なauthoring candidateを作り、LUTとCloudをまとめて受理する。同IRならCook cacheを使う。LUT付き`WithMedium/WithOptions`で依存する係数だけを変えると`CLOUD_LIGHTING_LUT_REAUTHOR_REQUIRED`を返す。solar energy／phase／albedo／開始Depth／最大距離は既存の単一Pass値更新を使える。一般低水準Passの直接編集には同じ世代契約を作者が維持する必要がある。

格子補間は新しい近似であり、直接積分との画質・費用が常に同じとはしない。風で密度を毎Frame変更すれば毎Frame生成する。地表へ落ちる雲影、3D weather Texture、multiple scattering、Temporalや大気とのjoint transportは別の残務。

### 外部自己透過率とNative宣言の共有

複数の効果を同じShaderへ組み立てる場合、明示opt-inの追加overloadで3つのNative宣言を減らせる。

```csharp
var table = lighting.Bind(shader, "cloudLighting");
var cloud = VolumetricCloudShader.Integrate(shader.Graph, ray, parameters,
    density(shader), compactDeclarations: true, steps: 8,
    selfTransmission: point => VolumetricCloudLightingLutShader.Transmittance(
        shader.Graph, table, point, parameters.LayerMinimum,
        parameters.LayerMaximum, lighting.Settings));
```

`Bind`はconsumerのShaderにつき一度宣言し、rayのsample callbackでは同じhandleを再利用する。sampleごとに`lighting.Transmittance(shader, ...)`を呼ぶと同名resourceを再宣言するため、`SHADER_SYMBOL_DUPLICATE`で拒否される。

`compactDeclarations: true`は外部の雲自身のRGB透過率callbackを必須とし、無い場合は`CLOUD_COMPACT_SELF_TRANSMISSION_REQUIRED`で拒否する。未使用distance宣言を除き、densityとcoverage／visibilityの同一unit-scalar guardを共有し、Sunのfinite／unit検査を同じphase式へまとめる。密度、Box、Sun、外部大気透過、world Shadowと自己透過率の意味・数値積分・finite／範囲検査を維持する。LUT読取や作者Passを削除せず、32 Native／4096ノードなどの既存上限を増やさない。通常の入口と明示falseは旧署名・宣言・IRを維持する。

Tidal Coveの反射だけがこのopt-inを使い、同じ細波法線、Sky／Sun／Cloud fallbackと5関数のScene SSRを1 Passに組み立てる。小さいCPU比較は`cloud-compact-api`、32×24のfalse／true GPU S/T比較・zero-ray不正入力・回収は`cloud-compact-gpu --output NEWDIR --engine-root . --shaders DIR`から実行できる。比較の実結果は進捗資料へ記録し、宣言削減だけを品質・性能改善済みの証拠としない。

## 完全大気世代の背景GPU準備

初回は既存`AtmosphereRuntimeAuthoring.TryApply`で完全な構成を受理する。その後の同extent／固定GPU製品を持つ更新では以下を使う。

```csharp
var ready = controller.ReadyGeneration;
if (ready is not null) {
    candidate = AtmosphereRuntimeAuthoring.PrepareUpdate(job, session, session.Revision,
        controller, ready, SceneFromBundle, "world", ComposeFromBundle, profile);
}
// 次のowner tickでも旧SceneをDrawできる。poll／採用は同owner。
if (candidate is not null && candidate.Ready) {
    var applied = AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, candidate);
    // candidate.Completionは旧／拒否GPU owner回収まで観測する。
}
```

`SceneFromBundle`とrequirements列挙はowner thread、`ComposeFromBundle`は専用背景laneで実行する。Composeは渡されたcomposer／私有bundleと不変captured値を使い、現在Session／Controller／可変Sceneへ触れない。Job／Cookerはownerのbounded cache mapをsnapshotして背景側で独立に生成する。CPU authoring、Cook、owned DPV、GPU初期化・有限値検査を背景で完了した候補だけがReadyになる。

Prepareの前後とCommit直前にSource identity／exact lease／Session revisionを照合する。既定Strictを維持し、古いSourceを現在として再ラベルしない。失敗、Source更新、競合revision、取消では旧GPU ownerとAccepted bundleを保持する。成功したidle移譲の後だけ同ownerでAckする。CPU controllerの`Completion`とGPU候補／旧owner退役の`candidate.Completion`を区別する。Disposeは非blockingの取消要求で、回収を終えるまでCompletionを観測する。

初回範囲はoffscreen Session。共有slot／直接Present中のownerは具体的に拒否する。Console／共有Game Viewのstaged Asset接続、連続太陽変化の明示snapshot lag／age、CPU表の係数別再利用、Device再利用は後続。単一背景laneへの移動だけで無hitchや60FPSを保証しない。

## 制作・診断の入口

- API探索: `eng/engine.ps1 shader catalog --id volume.fog`（数値texel操作は`--id pipeline.numeric-buffer`）。具体的なCLI引数は既存[制作API](rendering-authoring-workflow-v1.md)とengine helpで確認する。
- `PreparedAtmosphereUpdate.Inspect`はrequest／Source／private Cook／cache receipt、bounded diagnosticsとGPU timeline／回収を返す。公開構成は既存Pass／資源Inspectとowned保存へ接続する。
- ゲーム側例: [PRISM ATRIUMの公開recipe](../assets/showcase/prism-atrium/Pipeline.cs)、[移動Camera付きLUT manifest](../assets/showcase/prism-atrium/live-cloud-lighting-lut.json)。既存manifestはLUT無しの比較構成を維持する。
- Built CoreCLRの主要確認は[helper](../eng/verify-atmosphere-residual.ps1)。実結果と限界は[進捗](../plans/atmosphere-residual-progress.md)へ記録する。
