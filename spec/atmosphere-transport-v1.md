# GPU大気LUT・多重散乱・動的更新・雲 v1

2026-10-09、10.68の追加: 雲のview積分8／16／32と明示ambientの現契約は[体積雲の厚み・積分品質](cloud-volume-appearance-v1.md)を参照する。実画面・最終候補の確認範囲は[専用進捗](../plans/cloud-volume-appearance-progress.md)へ記録する。

背景SkyとSolar diskの減衰は実Camera Eyeの球面高度／radial solar cosineで計算する。ReferenceWorldPositionは高度座標の基準であり、Eyeとの一致を要求しない。ObserverAltitudeとReferenceを変えて同じ物理Eyeを記述した場合、背景の輸送とdiskが一致する。太陽方向・光源energy・IBLの完全更新は下記世代契約を使う。

ゲーム側の標準C#から、透過率のGPU producer、球状Skyと局所Aerial、地表反射を含む多重散乱近似、完全世代の背景準備、有限領域の雲を公開Shader／Pass／Resourceへ接続する。[初回のSky・IBL契約](atmosphere-sky-v1.md)を拡張する実装契約であり、固定Pipeline列やSample名の分岐を通常制作に要求しない。実測の範囲と原本は[本工程の進捗](../plans/atmosphere-transport-progress.md)へ記録する。

## 公開入口と役割

|入口|実行・出力|
|---|---|
|`AtmosphereLookupAuthoring.Build`|固定extentの数値ComputeからRGBA32F transmittanceを生成。`Bind`で同ownerのColor／Computeへ接続|
|`AtmosphereLookupShader.Generate/Transmittance/Coordinates`|型付きproducer式、bilinear reader、モデル観測者を原点とするmetres位置の高度／solar cosine|
|`AtmosphereGpuAuthoring.Build`|上記Computeと、一つのSky／Aerial Color Pass。`Output`、`Lookup`、`Transport`、`Definition`、typed Parameterを公開|
|`AtmosphereGpuShader.SolarTransmittance/DirectionToSun`|局所world位置から同じLUTの太陽透過を読み、既存Float3太陽Uniformを検査済みWorldDirectionへ接続|
|`AtmosphereModel.MultipleScattering`|CPUで準備するlocal isotropic近似。texel／直接積分参照／per-unit radianceを公開|
|`AtmosphereTransportTable.Create`|CPU多重散乱／地表表をlinear RGBA32Fの既存CUB1へ所有するGPU data container|
|`AtmosphereRuntimeController`|一つのCPU背景準備と最新dirty Sourceから、完全なModel／Sky／IBL／Transport bundleを生成|
|`AtmosphereRuntimeAuthoring.TryApply`|同owner threadで完全bundleを既存Job候補へ同期Applyし、成功世代をacknowledge|
|`VolumetricCloudAuthoring.Build`|明示Depthでclipする一つの雲Color Pass。密度、太陽側大気透過、世界Shadowをcallbackで接続|

`Engine.Rendering`が物理Sourceと型付き式、`Engine.Rendering.Vulkan`が公開制作Jobへの接続を提供する。CPU preparationはGPU readbackではなく、権威あるSimulationへGPU結果を自動反映しない。

## 透過率LUTのGPU生成と読取

`AtmosphereLookupSettings`の既定はWidth32、Height16、RaySteps32、HeightMapping=`Logarithmic`、AltitudeScaleMetres1000。各axisとRayStepsは16／32を明示選択する。32×16は8KiB、最大32×32は16KiB、16×16は4KiBの論理bufferで、RGBはdimensionless transmission、alphaはexact one、formatは`Rgba32Float`、semanticは`None`。

`Build`は`FrameTransient` bufferへ一つのCompute producerを宣言する。**毎DrawにGPUで再生成し、dirty-only LUT cacheではない。** Modelの係数・半径・mappingはimmutableなShader定数としてCookへ含まれる。通常DrawでCPU tableを生成・upload・readbackする経路はなく、後のconsumerが同frameのtableを読む。transientのnative共有とfinite検査は[既存寿命契約](render-transient-reuse-v1.md)に従う。全texelを診断する場合は作者がTransferReadからRetained bufferへの`Resources.Copy`を明示し、Copyを読む。保持witnessは本番LUTの要件ではない。

`H=AtmosphereRadiusMetres-PlanetRadiusMetres`、`R=PlanetRadiusMetres`とする。高さendpointはground0とtopHで、Linearは`h=H*v`、Logarithmicは`h=s*(exp(v*log(1+H/s))-1)`。solar cosineのendpointは各高さの球面horizonからzenith1で、`muH=-sqrt(h*(2R+h))/(R+h)`、`mu=muH+(1-muH)*u²`。低高度／horizonへ解像度を配り、読取時は逆変換とtexel-centre座標を使う。

太陽columnは指数Rayleigh／Mie密度、三角ozone profileとRGB extinctionを16／32のquadratureで積分し、`exp(-opticalDepth)`を格納する。球面距離と高度は半径差をrationalizeし、planet-sized floatから低高度を直接引かない。最小高度の前後へquadraticにsegmentを配る。

ground遮蔽はtable補間と独立に判定する。`b=(R+h)*mu`について`b<0 && b²>=h*(2R+h)`のrayはexact zero transmission。x0のtexelは遮蔽しない側のtangent limitであり、opaqueなground値をvisible方向へ補間しない。

`AtmosphereLookupComposition.Bind(shader)`はColor／Computeだけへ、linear filter／clamp addressの同owner数値bufferを接続する。`AtmosphereLookupShader.Transmittance`はFloat3／Noneを返す。直接readerを組む作者はモデル・settings・extent・Float4／None・linear／clampを一致させる。高度domainは`[0,H]`、cosineは`[-1,1]`。不正domain、非finite、alpha不一致や不正transmissionは診断NaNになり、GPU候補検査から拒否される。

`AtmosphereGpuShader.SolarTransmittance(graph, resource, worldPosition, model, settings, frame)`は`ReferenceWorldPosition`と`MetresPerWorldUnit`から球面高度／radial solar cosineを求める。opaque planet内部の`altitude<0`はexact RGB zeroを返す。使用されないLUT式もfinite検査されるため、内部点のquery高度だけを`max(altitude,0)`にしてground境界へ置く。大気上端を超える高度や非finiteな位置／太陽方向を有効なqueryへ丸めることはなく、候補検査で拒否する。ここで返す値にはSolarIrradianceを掛けない。

`AtmosphereLookupReference`の構築はCPU積分もtable allocationも行わない。`TexelCoordinate`／`Texel`／`Transmittance`／`Lookup`は作者が明示実行する独立double参照で、`Lookup`は四texelのbilinear近似。`SourceHash`はextinction、半径、mapping、quadratureを識別し、SunDirection／SolarIrradiance／ObserverAltitude／world scaleを依存に含めない。LUTと直接columnの補間誤差、GPUと同LUT参照の数値誤差は別々に評価する。

## 球状Skyと局所geometry輸送

`AtmosphereGpuAuthoring.Build`はclear Depth exact1をSky、Depth<1をgeometryとして、一つのColor Passで処理する。Skyはcamera eyeを始点とする観測者中心のdomeで、大気出口／opaque planetまで積分する。geometryは明示start device-depth planeからDepthへ向かうrayをMaxDistanceでclipし、さらにplanet終端でclipする。perspective／orthographicとも公開Viewからdirectionを得るが、背景domeはeyeを共通始点にする。

view stepsは8／16／32。Skyは低高度へquadratic sampleを配り、geometryは有限局所区間のmidpointを使う。各点の実radial高度／太陽cosineからGPU transmittance LUTを読み、太陽側raymarchを各点で繰り返さない。geometryのreferenceから始点／終点と積分距離は`min(10,000m,R*.01)`以内。`ReferenceWorldPosition`をモデル観測者の位置へ対応させ、world距離とmetresを`MetresPerWorldUnit`で変換する。

geometryは`input.rgb*T+S`でalphaを保持し、Skyはradianceと表示solar diskを出力してalpha1にする。diskはattenuated beam-normal irradianceを角面積へ換算し、hard-edgeの角半径比較で加える。CPU `AtmosphereSky.Create`／IBLのCubeにはdiskを含めない。

`AtmosphereGpuComposition.WithFrame`はSunDirection／SolarIrradiance／ObserverAltitudeMetres／ReferenceWorldPositionを検査し、同一IRのowned definitionを返す。`Job.SetParameters(session, revision, PassId, definition)`から既存Uniformを更新する。定義を返すだけではRendererを変更しない。これはtransportだけの更新で、Sceneの直接光、Shadow projection、IBLを自動更新しない。係数、半径、quadrature、steps、callback資源の変更は新候補を制作する。

## 多重散乱と地表反射

`AtmosphereParameters.GroundAlbedo`はRGB`[0,1)`、`MultipleScatteringScale`は`[0,1]`、ともに既定zero。両方zeroのlegacy pathは旧`ATMOS1` Source identityと単一散乱動作を維持し、使用時のModel identityは`ATMOS2`。CPU `SampleRay`／`BakeSkyRadiance`にも同じfieldと地表終端を接続する。

`AtmosphereIntegrationSettings.MultipleScattering`の既定はAltitude16／SunZenith32／Direction32／GroundHemisphere16。許可値は高度4／8／16／32、solar8／16／32／64、sphere direction16／32／64、ground hemisphere8／16／32。高度gridは`h=H*v²`、solar cosineは`[-1,1]`のlinear endpoint gridで、transmittance LUTの高さmappingと異なる。

`AtmosphereMultipleScatteringLut`はsphere方向のisotropic seed平均とmedium feedback平均から`Psi=mean(Lseed)/(1-mean(Fmedium))`を準備する。Hillaire 2020の局所近似と[著者のNewMultiScattCS実装](https://github.com/sebh/UnrealEngineSkyAtmosphere/blob/master/Resources/RenderSkyRayMarching.hlsl)に基づく。seedは直接太陽の一次散乱と、direct＋single-scattered skyで照らしたLambert ground boundaryを含む。feedbackはmediumだけで、各RGBが`1-1e-6`以上なら非収束として拒否する。局所geometric seriesを使う高次近似であり、個々の散乱次数や全角度を解くglobal transportではない。

`GetTexel`／`EvaluateTexel`が返す`MeanSingleScattering`と`IsotropicRadiance`、および`SampleIsotropicRadiance`／`CopyRadianceRgba`は**単位solar irradianceあたり**のradiance。`Feedback`はdimensionlessで、個別の物理散乱次数のradianceではない。`SamplePointSource`と実ray sourceでは、Psiにscattering係数・density・実SolarIrradiance・MultipleScatteringScaleを一度掛ける。LUTのSourceHashはSun pose／energy／observer／world scale／disk／runtime multiple scaleを除外する。このidentityは再利用を判断するためのもので、新Model間の自動CPU LUT cacheは提供しない。

ground radianceは`albedo*(direct*cos + singleSkyIrradiance + scale*multipleSkyIrradiance)/pi`。higher-order sky irradianceは準備したPsiをoutward hemisphereへ積分する。これをseed表へ再feedbackする全体連成solverはない。`GroundRadiancePerUnitAtSunZenith`はmultiple scaleを含み、実solar energyを除く。`GroundRadianceAtSunZenith`がenergyを一度掛ける。

GPU接続は`AtmosphereTransportTable.Data`のlinear RGBA32F、single-mip CUB1を使う。**環境Cubeではなく2D数値表のproxy container**で、face0へ多重散乱radiance、face1へgroundのsolar-cosine表を置く。physical square sizeは`max(SunZenithSamples,MSHeight)`、MSなしはheight1。CPU active texelを1:1で格納し、読取はactive extentをphysical sizeへ変換してtexel-centreからlinear samplingする。solarはlinear、MS高さは`sqrt(h/H)`座標でbilinear。RGBA8へ量子化せず、alpha1、他faceはzero RGB。`preparedTransport`はModel SourceHashが一致するものだけを受理する。

## 明示Shadow接続

`AtmosphereGpuAuthoring.Build(..., visibility: factory)`のfactoryは同じ`RenderShaderBuilder`へShadow等のresourceを宣言し、world positionからscalar visibilityを返す。geometry区間の**直接太陽in-scattering**へ適用する。global isotropic近似、Sky、地表表はこのlocal visibilityで遮蔽しない。Scene Light／Shadowの選択・projection・値更新は作者が同じ受理世代に揃える。

暗いvisibility候補だけで全照明が遮蔽されたとは扱わない。複数散乱・地表への局所terrain Shadow、任意地形の惑星境界、雲由来のground Shadow MapはこのAPIの範囲外。

## 有限領域の雲

`VolumetricCloudAuthoring.Build(composer, screenSource, input, prefix, options, density, solarTransmission, worldShadow)`は元の同View Depthと任意の同owner LinearColor inputを接続する。有限world-space AABBへrayをclipし、geometryはDepth、clear Depth1はMaxDistanceを終点にする。layerの境界でexact parallel軸を扱い、no-hitはzero length。

`VolumetricCloudOptions.Steps`は8／16／32、StartDeviceDepthは`[0,1)`、MaxDistanceは正のworld unitsで最大1,000,000。`VolumetricCloudParameters`のextinctionはinverse world units、大気係数のinverse metresとは異なる。RGB albedoは`[0,1]`、coverageは`[0,1]`、unit SunDirection、beam-normal RGB SolarIrradiance、HG anisotropyを検査する。

既定密度はsoft ellipsoidとbounded sine detail。`density` factoryは任意のtyped density `[0,1]`式を同builderへ宣言でき、Coverageを後から掛ける。`DensityOffset`は明示wind animation用のworld-space offsetで、自動clockはない。太陽側は同じ密度を四midpointで積分して**cloud self-shadow**を計算する。

`solarTransmission` factoryはworld positionからRGB `[0,1]`の大気to-sun transmission、`worldShadow` factoryは世界遮蔽scalar `[0,1]`を返す。省略時はそれぞれone。callbacksはC#でgraphを構築するfactoryであり、GPU sampleごとにCLRを呼ばない。大気LUTを共有する場合はfactory内で`air.Lookup.Bind(shader)`を一度行い、`SolarTransmittance`のworld-position readerを返す。暗黙のLight／Shadow／LUT探索は行わない。

factoryは`RenderShaderBuilder.RequireParameter<T>(name)`から同じbuilderの既存typed Uniform handleを取得できる。新しいUniformを宣言せず、missing／type mismatchを具体的に拒否する。雲の`cloudSun`はFloat3／Noneなので、`AtmosphereGpuShader.DirectionToSun`を通してWorldDirectionのframeへ渡す。unit・finiteを検査し、暗黙normalizeしない。これにより`WithMedium`で受理した雲の太陽方向を、同じ雲Shaderの大気透過callbackも読む。

雲はsingle scattering、RGB Beer–Lambert、`input.rgb*T+S`でalphaを保持する。coverage0／vacuumはidentity transport、solar0はambientを省略した場合に吸収だけを残す。明示ambientがある場合はその独立光源項を同じopacity／透過率で積分する。`WithMedium`／`WithOptions`は同IR definitionを返し、Job.SetParametersへ渡す。steps変更は`CLOUD_STEPS_REAUTHOR_REQUIRED`、callback資源変更は再authoring。custom densityではDetailFrequency／DensityOffset handleはnull。

大気Colorの後に雲Colorを重ねる構成はsequentialな合成で、airとcloudを同一ray区間で共同積分する方式ではない。cloud multiple scattering、雲のground Shadow Map、3D weather／texture volume、Temporal／froxel／dirty cacheは提供しない。`VolumetricCloudReference.Evaluate`は別のCPU midpoint参照で、custom CPU density／transmission／Shadow callbackは作者が明示する。

## ゲーム側の最小制作例

`job`／`session`／`scene`／`settings`／`effects`／`camera`は既存の公開制作入口で準備する。Sceneの直接光・IBLを使用する場合は、下記modelから準備した同じSky／Environment／DirectSunIrradianceをSceneへ渡す。

```csharp
var model = new AtmosphereModel(new AtmosphereParameters
{
    MetresPerWorldUnit = 100f,
    ObserverAltitudeMetres = 1_000f,
    SunDirection = Vector3.Normalize(new Vector3(-.45f, .16f, -.88f)),
    SolarIrradiance = new Vector3(3f),
    GroundAlbedo = new Vector3(.2f),
    MultipleScatteringScale = 1f
});
AtmosphereGpuComposition? air = null;
var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
    composer =>
    {
        var screen = composer.Forward("scene", "world", "view");
        air = AtmosphereGpuAuthoring.Build(composer, screen, model, "air", new()
        {
            ReferenceWorldPosition = camera.Eye,
            MaxDistanceWorldUnits = 64f,
            Steps = 16,
            Lookup = new() { Width = 32, Height = 16, RaySteps = 32 }
        });
        return air.Output;
    }, RenderTargetProfile.WindowsLight);
```

Compose callback内で、雲を追加する場合は`return`の前に次を置く。これは雲の自己遮蔽と同frameの大気LUT読取を含む最小例で、world Shadowを省略した値はone。

```csharp
var atmosphere = air ?? throw new RenderContractException("AUTHOR_ATMOSPHERE_REQUIRED");
var cloud = VolumetricCloudAuthoring.Build(composer, screen, atmosphere.Output, "cloud", new()
{
    Steps = 8,
    MaxDistance = 64f,
    Medium = new()
    {
        SunDirection = model.Parameters.SunDirection,
        SolarIrradiance = model.Parameters.SolarIrradiance,
        LayerMinimum = new(-32f, 8f, -32f),
        LayerMaximum = new(32f, 20f, 32f)
    }
}, solarTransmission: shader =>
{
    var graph = shader.Graph;
    var transmission = atmosphere.Lookup.Bind(shader);
    var sun = AtmosphereGpuShader.DirectionToSun(graph,
        shader.RequireParameter<ShaderFloat3>("cloudSun").Expression);
    var frame = new ShaderAtmosphereGpuFrame(sun,
        shader.RequireParameter<ShaderFloat3>("cloudSolar").Expression,
        graph.Constant(model.Parameters.ObserverAltitudeMetres),
        graph.Constant(camera.Eye, ShaderSemantic.WorldPosition));
    return position => AtmosphereGpuShader.SolarTransmittance(graph, transmission,
        position, model, atmosphere.Options.Lookup, frame);
});
return cloud.Output;
```

通常制作はJobが既存Target ToneとCook／Binding／GPU候補検査を接続する。作者は`applied.Applied`とdiagnosticsを検査し、失敗候補を現在世代として公開しない。

## 完全世代の動的更新

`AtmosphereUpdateSource(revision, parameters, settings)`は全設定のimmutable snapshotとInputSha256を持つ。Revisionは非負・monotonic。同revisionの別内容とrevision逆行を拒否し、同内容の新revisionだけで旧Acceptedのreceiptを付け替えない。

`AtmosphereRuntimeController.ObserveSource`→`Advance(monotonicClock)`で、active一つ＋latest dirty一つ、開始間隔を検査する。`Task.Run` workerがCPU Model、MS／ground、Sky Cube、同SkyのEnvironment、Transportを順に準備し、完全bundleだけをReadyGenerationへ返す。workerはRenderer／GPU候補を作らず、accepted cacheを変更しない。変更通知で古い準備を取消し、各準備段階の境界で終了を検査する。個別CPU積分を途中interruptする保証はない。

current照合は最新のSource内容identityを要求するstrict latestで、古いSnapshotのlag採用はない。内容の異なる通知が準備より速く続く間は、旧Acceptedを表示したまま準備が破棄され、採用が遅れることがある。clockは作者が指定する非負・monotonicな単位で、controllerがwall clockやゲームの時間を自動取得することはない。

`AtmosphereRuntimeOptions`の既定はSkyFace16／Diffuse4／Specular16／EnvironmentSamples64、MinimumIntervalTicks1、MaximumPreparedPayloadBytes512KiB。payload上限は明示最大1MiBで、logical owned Cube／LUT float storageの見積りを開始前に検査する。process allocation／GPU VRAM／DPV保存容量の上限ではなく、DPVの512KiB制限は別に維持する。

ownerは`ReadyGeneration`を取得し、`AtmosphereRuntimeAuthoring.TryApply(job, session, expectedRevision, controller, generation, sceneFactory, sceneId, settings, effects, compose, profile)`を呼ぶ。sceneFactoryはbundleのDirectSunIrradiance／Environment、composeは同Model／Transportと関連Shadowを接続する。`AtmosphereGpuAuthoring.Build(..., preparedTransport: bundle.Transport)`から準備済み表を再利用できる。

helperはユーザーcallback前後とApply前後にexact current leaseを検査し、同期のJob候補が受理された後だけ同owner threadでAcknowledgeする。**CPU背景準備とGPU候補準備の自動背景化は別であり、最終Cook／GPU検査／Applyは同期。** arbitrary callbackが正しいbundle値を使用したことをhelperが全て証明するものではなく、作者が同世代のScene／Light／IBL／Shadow／transportを一つの候補へ接続する。

publish前の失敗は旧Rendererと旧Acceptedを保持し、同SourceはRetryまたは変更通知まで再試行を止める。publish後の予期しないack errorをrollback成功とは扱わない。Cancel／Disposeはworkerをjoinせず重量参照を外し、CompletionでCPU準備の終了を観測する。Completionは外部GPU候補／旧Rendererの回収receiptではない。camera／太陽変更の自動watcher、Console自動scheduler、時間blend、GPU medium LUT dirty更新はこのcontrollerに含まれない。

## 予算・所有保存・診断

Native functions最大32、Shader IR最大4096 nodes、各Native expression最大4096 characters、既存parser boundsを維持する。Standard profileはauthor Pass／Buffer各16、sampled resourceは各Shader8。AtmosphereはCompute＋Colorの2Pass、雲は1Passを使い、各helperは後続Target Toneの容量も予約する。複雑なcallbackは同じ限界の中で制作し、許可されない構成を暗黙に省略しない。

数値bufferのresolved budgetは既定64MiB、明示上限256MiBで、全VRAMとは別。LUTは同budgetに含む。所有保存のphysical上限512KiB、既存圧縮closureのexpanded上限8MiBを維持し、新schema／Extended profileで上限を緩和しない。新Resourceを使用するColor-only closureに加え、raw DPV2が512KiBを超える複雑な一般Color closureも既存lossless DPV6へfallbackする。圧縮後もphysical 512KiBを超える候補、expanded 8MiBを超える候補は拒否する。保存のためにResource lifetimeを変更する必要はない。保存はShader／定数／Uniform／immutable Asset／extent／dependencyと再生成方法を所有し、実行中のLUT／History画素をcheckpointしない。fresh RendererはcoldからLUTを再生成する。

TransportのCUB1はgeneral Color／Compute Cube samplingを使い、Device `CubeSamplingSupported`とTarget `hdr-cube-sampling-v1`を検査する。generic CubeはIR18／Color Plan16／`-cube-v1` ABI suffix、Cubeなしの旧schema／ABIとMaterial／GBufferの既存Cube契約は維持する。Depth、input、LUT、Shadowはcomposer owner／View／producerを照合し、saved closureはsource folderやnative handleを依存に残さない。

主要な拒否Codeは`ATMOSPHERE_LOOKUP_*`、`ATMOSPHERE_GPU_*`、`ATMOSPHERE_TRANSPORT_SOURCE`、`ATMOSPHERE_MULTIPLE_SCATTERING_*`、`ATMOSPHERE_RUNTIME_*`、`CLOUD_*`。Job diagnostics／Inspectから失敗stageと出所を確認する。`ColorPipelinePlan.InspectBuffers()`／`Inspect()`、frameのResource Graph、`SampleCubeAsset(passId,name)`からextent／lifetime／producer／immutable float sourceを調べる。通常Drawのimage transfer0と、明示Capture／tensor readの転送は分けて観測する。

## CLIと発見経路

```powershell
pwsh -File eng/engine.ps1 shader catalog --id volume.fog
pwsh -File eng/engine.ps1 shader catalog --id pipeline.numeric-buffer
pwsh -File eng/engine.ps1 shader catalog --id pipeline.color
pwsh -File eng/engine.ps1 render capabilities
pwsh -File eng/engine.ps1 render pipeline inspect --payload <owned.dpv>
pwsh -File eng/engine.ps1 shader color inspect --graph <program.ir.json>
pwsh -File eng/engine.ps1 shader compute inspect --graph <program.ir.json>
```

Catalogは実装のAPI／入出力／未対応／予算を機械可読にする。Device未照会のCapability一覧と、実Target／GPU検証結果を同一視しない。

built `Engine.Rendering.PipelineProbe.dll`の公開限定確認入口は次のとおり。GPU commandは`--engine-root <repo>`、`--shaders <fixed-shader-directory>`、`--output <new-directory>`の三つを要求する。

|entry|範囲|
|---|---|
|`atmosphere-api-probe`|CPU大気／MS／ground／runtime／cloud、generic Cube IRとCatalog契約|
|`atmosphere-lookup-gpu-probe`|実GPU LUTの全texel、bilinear Color／Compute、ground遮蔽、owned cold、通常Drawと回収|
|`atmosphere-transport-gpu-probe`|combined Sky／geometry、float Transport所有、値更新／energy、明示visibility|
|`atmosphere-runtime-gpu-probe`|背景準備した完全2世代、同bundleの直接光／IBL／GPU transport、exact Ack、失敗旧版保持とowned cold|
|`cloud-gpu-probe`|custom／analytic密度、独立CPU参照、Depth clip、self-shadow、callback、owned coldと値更新|
|`atmosphere-gpu-probe`|前工程のSky Cube／Aerial／generic Cubeの代表確認|

```powershell
& .tools/dotnet/dotnet.exe <product>/Engine.Rendering.PipelineProbe.dll atmosphere-api-probe
& .tools/dotnet/dotnet.exe <product>/Engine.Rendering.PipelineProbe.dll atmosphere-lookup-gpu-probe `
    --engine-root <repo> --shaders <fixed-shader-directory> --output <new-directory>
```

この契約文書自体はGPU認証結果を追加しない。実行Product／Source hash／Device、失敗原本、数値誤差、保存容量、通常Draw観測、回収と未確認範囲は個別reportと[進捗](../plans/atmosphere-transport-progress.md)へ記録する。GPU LUTは毎Draw再生成、MSはCPUのlocal isotropic近似、Runtimeはstrict latestのCPU背景準備と同期GPU publication、雲はsequential single scatteringの範囲である。cloud-ground Shadow、Temporal、air／cloud共同ray積分は含めない。一般品質、1080p長期60、NativeAOT全GPU、SDK／他Target、LLM制作評価、全旧回帰／CIは各々の実測で扱う。
