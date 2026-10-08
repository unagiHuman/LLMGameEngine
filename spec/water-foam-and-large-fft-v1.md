# World泡の蓄積・大規模GPU FFT v1

2026-10-08、[1080p水面・Console統合](water-1080p-console-v1.md)の後続。公開C#のShader／Pass／Resourceで、Cameraに依存しない泡fieldとN256までの周期FFTを構成する。実装契約を記載するもので、実GPU・Consoleの確認結果は[本工程の進捗](../plans/water-foam-and-large-fft-progress.md)と区別する。一般海洋品質、安定60FPS、UE Water全体の完成を意味しない。

## World泡field

`WaterFoamAuthoring.Build(composer,id,source,options,initialTime)`はCompute 1 Pass、Retained RGBA32Fのfield、同extentの数値History 1個を宣言する。`WaterFoamSource`はbuild時のcallbackで、`RenderShaderBuilder`、fieldのUV、対応する`Float3/WorldPosition`から[0,1]の注入sourceを作る。毎texelのCLR callbackやCPU泡Simulationではない。

`WaterFoamOptions`はResolution（8～256、既定64）、Origin、直交unit AxisU／AxisV、Size、Flow、ProductionRate、DecayRate、MaximumDeltaSeconds、InitialDeltaSeconds、Boundaryを持つ。Originは**UV=(0,0)のworld角点**で、FFT設定のOriginはpatch中心である。XZのFFTと合わせる場合、泡Originを`fft.Settings.Origin - new Vector3(Size.X/2,0,Size.Y/2)`にする。水面を別のWorldで移動する制作では、その変換を踏まえてfieldのdomainを明示する。この初回例は水面instanceのWorld=identityを使う。

FlowはAxisU／AxisV方向のworld units/second。前fieldを`uv - Flow*delta/Size`でbilinear sampleする後退semi-Lagrangian移流である。`Repeat`は周期境界、`Clear`はdomain外のdonorをcoverage0にし、画面端とは無関係に扱う。微細な模様は反復補間で拡散し得る。非一様速度field、障害物を迂回する流体、泡粒子の軌跡の実装ではない。

fieldのRGBAは`(coverage, absoluteCompletedTime, reservedZero, valid)`。時刻は有限の±86400秒以内、coverageは[0,1]。Historyのnearest同セル時刻からdeltaを求め、同時刻ならcoverageを直接コピーする。繰返しDraw／診断Captureで生成・減衰・移流を二度進めない。初回coldのdeltaは作者が明示するInitialDeltaSeconds（既定0）。時刻の逆行、MaximumDeltaSeconds（既定.25秒、最大1秒）を超えたgapではcoverage0から再開始し、欠けた時間を無制限に積分しない。validは時刻0や負時刻とcoldを区別する。

移流した値を`a`、sourceを`s`、生成率を`p`、減衰率を`d`とすると、**減衰→生成のoperator splitting**で`r=a*exp(-d*delta)`、`f=1-(1-r)*exp(-s*p*delta)`を使う。生成と減衰を同時に解く厳密ODEではなく、時間の分割を変えると結果も変わり得る。`EvaluateCoverage`は独立double scalar診断で、flowのdonor値は別途与える。source／Historyの非finiteや範囲違反はNaN sentinelへ伝播し、clampによって成功扱いにしない。

`SlopeSource(builder,fftSpatial,uv,threshold,width)`は公開FFTのRGBA=(height real/imaginary,slope X/Z)からcrest sourceを作る。FFT値は格子位置x/Nに対応し、汎用Buffer sampleはtexel中心を使うため、sample UVに(.5/width,.5/height)を加えてから周期補間する。固定extent／RGBA32Fを要求する。作者は同じcallbackから明示bathymetry等のsourceも構成できる。現在のscreen-space岸泡をworld格子へ自動転写する契約ではない。

`WaterFoamComposition`のField／History／PassId／Shader／Time、`WithTime(seconds)`と`Sample(builder,currentWorldPosition)`を公開する。`WaterSurfaceAuthoring.Build`の`accumulatedFoam` overloadは、既存の瞬間岸／crest泡とのunion `1-(1-instantaneous)*(1-accumulated)`を**公開Signal.w**へ格納し、Colorは同じ結果を使う。Camera移動やGPU変形にrigid Motionを流用しない。泡を指定しない旧7引数APIとShader IRの構築を維持する。

## Clock、所有と保存

`RenderShaderBuilder.HistoryClockUniform(name,float initialTime)`はColor／Computeの有限scalar Uniformを明示clockとして宣言する。型付きhandleとIRは通常Uniformと同じで、`RenderShaderDefinition.HistoryClockUniforms`、Pass、Inspect、owned保存へpolicyを接続する。低水準では`ColorPipelineBuilder.HistoryClock(passId,uniformName)`を使う。Clock宣言を含むColorPlanだけschema22、既存Planは従来schemaを維持し、Binding ABIやShader IR schemaをclockのために変更しない。

clock値だけは保守的appearance署名から除き、dispatch／Compute reuse／Cookの入力依存とfinite検査には残す。名前がTimeであるだけでは除外しない。consumerが旧時刻・delta・対応を検査する責任は変わらない。FFTの`oceanFftTime`と泡の`waterFoamTime`を同じ作者clockへ進め、source callbackからは`RequireParameter<ShaderFloat>("waterFoamTime")`を参照できる。通常Uniform、材質、照明の受理済み変更は従来通りHistoryをcoldへ戻す。

Motionを消費しないHistoryでも成功完了Bindingを保持し、Run／Build／Asset／RenderEpoch、SimEpoch／Tick逆行を照合する。candidate失敗は旧値・旧warmを保持し、成功Reload／新owner／Restartはcoldになる。保存するのはrecipe、Shader製品、現在Uniform、clock policyであり、GPU泡Historyのbytesではない。保存Tickから時刻を再現しても、Restart直前のwarm泡画像とcold画像の一致は約束しない。

fieldとHistory read／writeの3枚で、論理容量は`3*Resolution²*16`bytes。64²で192KiB、256²で3MiB。source資源、alignment、診断stagingは別途加算する。Storage Buffer16、Native関数32、Shader node4096、sampled Resource8、Extended Pass24、History4、数値Buffer予算最大256MiB、Deferred専用最大256MiB、DPV最大512KiBなどの既存上限を広げない。通常表示は画像／tensor readbackを追加せず、必要時のfield／History Readを診断として扱う。

## N256までのFFTと描画grid

`OceanFftSettings.Resolution`は8／16／32／64／128／256。N8／16は従来のradix-2一段一Pass、N32以上は最大二段を4 source tapの一Passへ畳む。bit-reversed evolution→行／列inverse FFT→既存GeometryVertices packingという公開構成を維持し、直接DFT Shaderへ置換しない。`ComputePassCount`はN8=8、N16=10、N32=8、N64=8、N128=10、N256=10。

`GridResolution=0`は`min(Resolution,128)`の周期cell数を選ぶ。明示値は2～128のpower-of-twoで、FFT Resolution以下。Spectrum解像度と描画gridを分離し、粗いGeometryでは正確なspectral knotを採る。高周波aliasを抑えるfilterやcascade／距離LODの実装とは区別する。`Grid`、`GridResolution`、`SeedTextureBytes`、`SpectralBufferBytes`、`LogicalBufferBytes`とStages／SpatialBufferから制作量と実Passを確認できる。

N256はseed texture256KiB、spectral Buffer一枚1MiB、grid128の16,641頂点／98,304 indices。FFT全Retained Bufferの論理容量は約9.51MiBで、付属guard／Cook／共有資源は別費用である。N512は未対応として明示拒否する。raw seedだけで1MiBとなり、Cook・GPU費用と圧縮後の完全owned保存を別途確認する必要がある。既存512KiBの保存上限を拡大して完成扱いにしない。複数band、choppy水平変位／Jacobian、前変形Motion、水中、streaming、一般波品質は後続。

## 最小C#構成とConsole

同Sceneに`fft.CreateGeometry("water")`をidentity instance／ObjectId=1で追加し、床等を別ObjectIdにする。既存Job／Session／Capability／保存の入口は[1080p制作例](water-1080p-console-v1.md#1080pの計算容量と公開c例)を使う。

```csharp
var fft = OceanFftAuthoring.Build(new OceanFftSettings {
    Resolution = 256, GridResolution = 128, Size = new(6, 5), Seed = 7
});
var layout = RenderGBufferLayout.StandardHalf;
RenderGBufferLightingDefinition BaseColour(string entry) {
    var b = new RenderGBufferLightingBuilder(layout);
    return b.BuildRadiance(entry, b.Graph.Rgb(b.Surface.BaseColor), addEmission: false);
}
var lighting = BaseColour("waterScene");
var opaque = BaseColour("waterOpaque");
OceanFftComposition? waves = null;
WaterFoamComposition? foam = null;
RenderColor Compose(RenderAuthoringComposer c) {
    c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
    waves = fft.Compose(c, "fft", "water");
    foam = WaterFoamAuthoring.Build(c, "foam",
        (b, uv, world) => WaterFoamAuthoring.SlopeSource(b, waves.SpatialBuffer, uv),
        new WaterFoamOptions {
            Resolution = 64, Size = fft.Settings.Size,
            Origin = fft.Settings.Origin - new Vector3(3, 0, 2.5f), Flow = new(.2f, 0)
        });
    var view = c.Deferred("scene", "world", "view", lighting,
        memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
        guideStorage: RenderDeferredGuideStorage.GBufferImage,
        layers: [new("opaque", RenderSceneSelection.Exclude(1u), opaque)]);
    return WaterSurfaceAuthoring.Build(c, view, view.Layers["opaque"], "water",
        accumulatedFoam: foam, options: new WaterSurfaceOptions()).Color;
}
// 同じ成功Drawの前に両clockを更新する。foam.PassIdは既にuser-付き。
display.SetColorUniforms("user-" + waves!.TimePassId, waves.WithTime(seconds).Uniforms);
display.SetColorUniforms(foam!.PassId, foam.WithTime(seconds).Uniforms);
```

小さい診断extentでauthoringし、owned DPVを`CreateGpuPresentationRenderer`／共有Game Viewへ接続して実1080pの容量を再検査する。上のBaseColor照明は接続を示す例で、作者は同じ公開Lighting／Cube／Reflection APIへ交換できる。

Consoleの`DevelopmentWaterConfiguration.FoamTimePassId`はoptionalで、例では`"foam-field"`（`user-`無し）。同Tick由来の時刻でFFTと泡をDraw前に更新し、fieldのdomain／flow／sourceを外部configで二重定義しない。これらは完全owned DPVが所有し、変更は完全Pipeline Reloadで採用する。configは対象Compute／finite scalar clock、Retained RGBA32F fieldと同extentの数値History参照／storeを検査する。Inspectの`currentRenderParameters`／`historyClockUniforms`／`computeHistory`から時刻、policy、cold／warm状態を取得できる。ConsoleのFMV1 mesh保存は16,384頂点／49,152 indicesの既存上限があるため、本工程のConsole例はN256に`GridResolution=64`を明示する。上のgrid128はoffscreen制作例で、Consoleへそのまま保存できる範囲とは異なる。通常画像転送0、共有Present、Reload／Restartと回収の実績は別の実行結果で判断する。

描画のGPU結果は権威あるSimulationへ戻さない。流れ／浮力／物理波形、NativeAOT全GPU／SDK／他Target、一般動画品質、長期60FPSの認証は別工程である。
