# 海の描画を公開C#で組み立てる追加契約

2026-10-08。ユーザーが承認した優先順は、choppy／Jacobian泡 → 複数帯域／LOD → 大気・太陽・雲の反射 → 前変形Motion → 岸／浅瀬 → 水中／caustics → wake／ripple／spray。実装と実GPUの確認は[専用進捗](../plans/ocean-rendering-priority-progress.md)に分ける。有限の制作部品の追加を、一般海洋Simulation、UE Water全体、長期60FPSの完成とはしない。

## 1. Choppy FFTと圧縮泡

`OceanFftSettings.Choppiness`は0～10の明示値。既定0は従来のheight／slopeのIR・seed・保存を維持する。使用時のSpatialはRGBA=(height, unscaled Dx, unscaled Dz, Dzの残留虚数)。`OceanFftSpatialLayout`から配置を確認し、旧`SlopeSource`へこの配置を渡さない。

水平変位は`x + lambda D(x)`。同じ周期FFT格子の中央差分からTangentX／TangentZを求め、Normal=`normalize(cross(Tz,Tx))`とする。局所JacobianはRGBA=(detJ,Jxx,Jzz,Jxz*Jzx)。負のdetJは折返しを意味し、無条件に上向き法線へ置換しない。退化した接線はGPU候補検査で失敗する。参考は[Tessendorf本人の講義資料](https://people.computing.clemson.edu/~jtessen/reports/papers_files/coursenotes2002.pdf)。

`OceanFftComposition.ChoppyMetrics`は公開Buffer。N64は9、N256は11 Computeで、従来の同NからMetricsの1 Pass／1 Bufferが増える。三つの実fieldをpacked二complex laneで変換し、FFTを三回実行しない。`EvaluateChoppy/EvaluateMetrics`は独立double DFTによる診断専用で、通常の実行時CPU変形には使わない。

`WaterFoamAuthoring.JacobianSource`は**未変形のparameter UV**を受ける。coverage=`saturate((threshold-detJ)/width)`。変位後のworld XZを同じUVとして流用しない。

`WorldJacobianSource`は周期変位を逆写像してから圧縮を読む。係数に基づく全時刻の微分上限L<1と、明示した反復回数／texel残差予算の収束条件を制作時に要求する。GPUでも残差・正のJ・finiteを検査する。強い波・折返し・不十分な反復予算は`WATER_FOAM_WORLD_JACOBIAN_CONVERGENCE`で拒否する。局所の正Jだけを全域の一意性の証明にはしない。強い波のLagrangian泡は後続。

```csharp
c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
var recipe = OceanFftAuthoring.Build(new OceanFftSettings {
    Resolution = 64, GridResolution = 64,
    Size = new(6, 5), MaximumAmplitude = .35f,
    Choppiness = .03f, Seed = 7
});
var ocean = recipe.Compose(c, "ocean", "water");
var foam = WaterFoamAuthoring.Build(c, "foam",
    (b, uv, world) => WaterFoamAuthoring.WorldJacobianSource(b, ocean, world),
    new WaterFoamOptions {
        Size = recipe.Settings.Size,
        Origin = recipe.Settings.Origin - new Vector3(3, 0, 2.5f)
    });
// waterの同View Layerを作り、WaterSurfaceAuthoringのaccumulatedFoamへ渡す。
// ocean.TimePassIdとfoam.PassIdのclockを同じ完成時刻へ進める。
```

上記は構成fragmentで、既存Job／Scene／同Viewの水面Layerが必要。収束可能範囲は設定ごとに検査される。泡Originはworld角点、FFT Originはpatch中心である。

## 2. 明示した複数帯域と固定格子LOD

`OceanFftSettings.MinimumWavelength/MaximumWavelength`はworld長さ。0はその端を制限しない。振幅windowは下端～1.25倍、上端の.8倍～上端でsmoothに減衰し、両0なら旧seedを保持する。

`ComposeFields`はGeometryを登録せず、公開FFT fieldだけを宣言する。`includeChoppyMetrics:false`は、作者が後で合成Jacobianを作る際に不要な個別Metricsを省く明示指定。

`OceanCascadeAuthoring.Build(grid,bands,budget,initialLodEye)`は2帯域のN8～64と1枚の固定格子を構成する。支持波長範囲の重複を拒否し、最小波長は格子の最大cell幅の2倍以上を要求する。単なる粗い頂点間引きをアンチエイリアスとは呼ばない。作者がbudgetと`Extended`を明示し、既存のBuffer16／Extended24、Pass16／Extended24、graph96、保存上限を維持する。

距離LODは各帯域のworld XZ距離fade。fadeの勾配を変位・高さの接線へproduct ruleで加え、**合成した接線から**Jacobianを計算する。個別detを加算しない。N64×2は個別Metricsを省いて16 Compute／16 Buffer。例外を作らず通常のCompute／Geometry資源を使う。

`WithTime`は各帯域のactual user-* Pass IDとShader値の辞書、`WithLodEye`は頂点・Metrics両方の辞書を返す。次のDrawまでに全値を更新する。ClockはHistoryを保つがEyeは通常Uniformなので変更時は保守的にHistoryをcoldにする。連続Camera LODで泡を保つ政策、動的clipmap／topology／stitch／無制限面積は、この初回実装の完成範囲に含めない。

## 3. 同じ大気Sourceからの反射

`OceanEnvironmentReflectionAuthoring.Build(composer,surface,id,AtmosphereSky,options,cloud)`は通常のColor Passで**incident linear HDR**を返す。`WaterSurfaceAuthoring`へ`IncidentRadiance`として渡し、Fresnelをそこで一回適用する。

Mirrorはsolar diskを除いたSky Cube＋独立finite solar disk。GGX8／16はroughness .04～1、Fresnelを含まない正規化方向filterと独立Sun beam近似。少数の乱数方向で小さい太陽diskを偶然拾う方式にしない。`WithRoughness`は同じShaderの数値更新。正規化filterはSmithによるエネルギー損失まで含む完全なmicrofacet BRDFの認証ではない。

任意の`OceanReflectionCloud`は反射点と反射方向から、宣言したworld density／box／照明LUT／solar transmission／Shadowを評価する。現在Viewの雲画像を水面へコピーしない。同じSun方向・照度Sourceを要求する。GGX Skyへsharp cloudを重ねる場合だけ`AllowSharpCloudOnFilteredSky:true`を明示する。雲のroughness積分・Temporal・大気とのjoint transportは別工程。

```csharp
var reflection = OceanEnvironmentReflectionAuthoring.Build(c, view,
    "oceanEnvironment", sky,
    new() { Quality = OceanEnvironmentReflectionQuality.Ggx8, Roughness = .2f });
var water = WaterSurfaceAuthoring.Build(c, view, view.Layers["background"],
    "water", options: new() {
        ReflectionConvention = WaterReflectionConvention.IncidentRadiance
    }, reflection: reflection.Output);
return water.Color;
```

Main GeometryのDepth／Normalと同Viewを要求する。backgroundのclear depthにはfiniteなsampler入力を与え、結果を0にする。valid surfaceの不正Normalを隠さない。Sky Cube・Source定数・Shader・現在Uniformは既存owned pipelineへ保存し、毎FrameのCPU Cube Bakeを追加しない。

## 4. 公開の変位と制作部品の接続

`OceanFftFieldComposition.SampleSurface`は、periodic parameter UVからlocal Position／TangentX／TangentZを返す。heightは既存analytic slopes、choppyは同FFT格子の中央差分。Linear／Nearestの再構成は明示選択で、positionとtangent fieldをそれぞれ補間する。半texel補正を行う。

`OceanGeometryAuthoring.Build`は作者のtyped surface factoryを、1 Compute／Retained RGBA32Fの32-byte vertex stream／一般`GeometryVertices`へ接続する。作者は変位に合わせて接線を変更し、全時刻Boundsを明示する。既存GPU guardがfinite／Bounds／Normal／UVを検査する。新しい表現で既存FFT helperの固定Shader文字列を編集する必要はない。

`GeometryDeformationMotionAuthoring.Build(c,view,meshId,id,vertices,width,height,objectId)`は、前回成功したGPU頂点のNumericHistoryから真の変形Motionを生成する。固定された格子UVをrasterでperspective-correctに補間し、対応する旧triangleの3頂点を同じ重みで補間して、前回成功Cameraへ投影する。生成MotionはRGBA=(previousUv.x,previousUv.y,previousDeviceDepth,valid)。対応のvalidだけでdisocclusionを受理しない。

対象は1 Mesh／1 ObjectId、Identity World、固定index列`a,b,a+1 / a+1,b,b+1`とUV=(x/cellsX,z/cellsZ)。任意topology、UV seam、非identity Worldは明示的に拒否する。CPUで現在のtopology／UV／instanceを確認し、GPU guardも生成頂点のexact UVを検査する。新guardはpush member `gridWidth/gridHeight`を持つ48-byte製品で、旧padding版を`RENDER_GEOMETRY_WORLD_GRID_GUARD_PRODUCT_REQUIRED`で拒否する。既存non-grid所有者は旧製品を使用できる。Geometry guardとowner Fenceの両方が成功した時だけ旧頂点とCameraを更新し、失敗frameをbaselineにしない。

`RenderGBufferLayout.StandardHalfWithSurfaceUv`はLayout3で、既存Halfに`surface-uv:RG32F`を明示追加する。`RenderDeferredOutputs.Attachment(id)`は同owner／同frameのmain G-bufferを借りる一般Image入口で、追加image copyを作らない。通常のGPU samplingでRGは(r,g,0,1)、G-buffer Lightingの宣言されたpaddingは0、診断readは2float/pixelであり、この3つを混同しない。1080pではUVは1 viewにつき15.82MiB、main＋背景の同Layoutなら31.64MiB増える。旧256MiB budgetを増やさず、構成ごとに検査する。

```csharp
// viewはStandardHalfWithSurfaceUvで構成済み、oceanは同じMeshの頂点producer。
var deformation = GeometryDeformationMotionAuthoring.Build(c, view,
    "water", "waterMotion", ocean.Vertices,
    recipe.Grid.Width, recipe.Grid.Height, objectId: 1);
// 次のShaderで、uvと他のsame-frame guide／Historyを作者が明示する。
var motion = RenderMotionBufferShader.Sample(b, deformation.Motion, uv);
var surface = TemporalScreenSpaceEffects.ReprojectMotion(b.Graph,
    motion, b.Motion("identity", view.Motion), currentGuide,
    previousGuide, previousIdentity,
    b.Graph.Constant(.002f), b.Graph.Constant(.8f));
var resolve = TemporalAntiAliasing.ResolveSurface(b.Graph, currentColor,
    currentColorSource, previousColor, surface, b.Graph.Constant(.8f));
```

上記はfragmentで、currentGuideはDepth＋unit world Normal、previousIdentityはexact low16／high16 ID、Colorはlinear HDR。`ReprojectMotion`が同じnearest donorのDepth／Normal／IDを確認し、`ResolveSurface`はその受理結果と3×3 HDR clampを使う。`ResolveMotion`は明示Motionと既存depth Historyの組み合わせも扱う。旧`Resolve`のrigid経路を維持する。

前頂点1＋Guide1＋Identity1＋Color1で既存History4に収まる。泡Historyをさらに足すと5となり、現在のProfileで拒否する。Clockだけの進行は保持、appearance／Run／Build／Asset／epoch／rewind／cut／対象instanceの入替えはcoldにする。保存には借用AttachmentとWorldGridを使う時だけPlan23を選び、旧22以下、Layout1／2、旧geometry hashを維持する。保存pixel cacheは再開せず、cold Camera／頂点から開始する。一般deformer／skin、反射先の独自変形Motion、全エフェクトとの同時利用、動画品質は後続。

## 5. 所有された海底深度と岸の制作

`WorldBathymetry.Create(width,height,depths,domain)`は、mean-water planeから下向きに測ったnonnegative深度を所有する。`WorldBathymetryDomain`の`Origin`は角点、`AxisU/AxisV`は直交する単位world軸、`Size`はworld長さ。各軸2～256 knot、深度0～100000、有限値を検査する。Cameraのscreen Depthから作る資源ではなく、Game側で用意するworld assetである。

`Save/Load`はdomainと全f32深度bitsを`WBD1`として保存し、`ContentSha256`で識別する。GPU用`Texture`はf32のbitsをRGBA8 **Data** bytesへ格納する。Nearest／Clamp／mipなしを維持し、`WorldBathymetryAuthoring.SampleWithGradient`が4 knotをdecodeしてから深度をbilinear補間する。bytesをlinear補間してfloatへ復号する方式にはしない。最大Textureは256KiB、単体保存は262204bytesで、既存のPipeline全体の資源・owned保存予算も別に満たす必要がある。

境界は`WorldBathymetryBoundary`で明示する。`Dry`のdomain外は深度／勾配0。`Clamp`は端の深度へ固定し、外れた軸の勾配を0にする。`Reject`のCPU参照は`WORLD_BATHYMETRY_OUTSIDE`を返し、GPU式はnonfiniteを出して通常の候補／Geometry検査で拒否される。端のknotの勾配にはdomain内の片側cellを使う。

`WorldBathymetryAuthoring.Bind(shader,source,bindingName)`は同じShader上で再利用する一つの所有Texture宣言を返す。複数の位置・効果から読む場合はそのbindingを共有する。`binding.SampleWithGradient(worldPosition)`の`Depth`は距離、`WorldGradient`はworld座標に対する数値勾配で、単位Normal／Directionではない。`WorldBathymetry.SampleWithGradient`は独立したCPU診断入口であり、通常Frameの深度画像生成には使わない。

`WaveAttenuation`は`dryDepth`～`fullWaveDepth`のsmoothstepによる変位係数f。Geometryには`AttenuateSurface`を使い、rest-world位置で深度を読み、localの`OceanSurfaceExpressions`を変更する。

```csharp
// OceanGeometryAuthoring.Buildのsurface factory内。
// b、surface、restLocalPoint、restWorldPointは作者が同じ格子・変換から組み立てる。
var binding = WorldBathymetryAuthoring.Bind(b, bathymetry);
return WorldBathymetryAuthoring.AttenuateSurface(binding,
    restWorldPoint, surface, restLocalPoint,
    dryDepth: 0, fullWaveDepth: 2,
    worldAxisX: localXInWorld, worldAxisZ: localZInWorld);
```

`ComposeFields` → `SampleSurface` → 上記modifier → `OceanGeometryAuthoring.Build`という公開Compute／Geometryの接続で実行する。d=`surface.Position-restLocalPoint`として、positionは`rest+f*d`、接線は`base+f*(tangent-base)+d*df/dx`または`d*df/dz`。深度勾配のproduct ruleを省かない。`worldAxisX/Z`はlocal X/Zに対するworld位置の微分で、既定はidentity。rest-world式とInstanceのWorldが一致することを作者が宣言する。現行生成Geometry Backendはrigid Worldに限定され、非等方scaleを追加対応済みとはしない。Boundsは全時刻のinput surfaceとrestを含むものを指定する。

岸の泡は`ShoreFoamSource`を`WaterFoamAuthoring.Build`のworld callbackへ渡す。深度が`wetDepth`以下なら生成0、wet intervalでは1から0へ減衰する。Cameraに依存しない同じworld assetを使い、screen泡をworld Historyへ蓄積しない。

```csharp
var shore = WaterFoamAuthoring.Build(c, "shore",
    (b, uv, world) => WorldBathymetryAuthoring.ShoreFoamSource(
        b, bathymetry, world, wetDepth: 0, foamDepth: .5f),
    new WaterFoamOptions { Origin = worldCorner, Size = worldSize });
// WaterSurfaceAuthoring.BuildのaccumulatedFoamへshoreを渡す。
// shore.PassIdにはshore.WithTime(完成時刻)を設定する。
```

Clock更新、同時刻保持、rewind／長いgapでのcold再開始は既存world泡の契約に従う。深度assetの変更は完全候補交換で扱う。これは岸の変位・法線・泡の**視覚制作**であり、finite-depth分散、shoaling、砕波の流体Solver、moving shoreline、地形とのwater volume衝突は未実装。

## 6. 平面水域のRGB吸収・散乱

`UnderwaterAuthoring.Build(c,source,id,options)`、または明示した`(c,inputColor,depth,id,options)`で1 Color Passを構成する。`UnderwaterOptions`の`PlanePoint/PlaneNormal`は水域の平均平面、`ExtinctionPerWorldUnit`はnonnegativeのRGB逆world距離、`ScatteringColour`は深い水で近づくlinear HDR色、`MaximumDistanceWorldUnits`は評価上限である。平面Normalは単位長さ、光学値・距離はfinite／範囲を検査する。

実際のViewから各pixelのnear-plane位置とrayを求め、同View Depthのendpointまたはclear Depth 1の明示上限で距離を切る。Eyeが平面の空気側／平面上ならidentity。Eyeが水中で上向きのrayなら平均平面との交点でexitを切る。`RGB T=exp(-extinction*length)`と`input*T+ScatteringColour*(1-T)`を合成し、alphaを保持する。これはhomogeneousなbulk吸収／散乱であり、散乱方向・phase・多重散乱を解くモデルではない。

opaque水面が水中の背景を塞ぐSceneでは、水面を除外した**同View LayerのColorとDepthを対で**入力する。空気側の`WaterSurfaceAuthoring`をそのまま水中のinterfaceとして使わない。

```csharp
var background = view.Layers["background"]; // 同Viewで水面ObjectIdを除外したLayer
var underwater = UnderwaterAuthoring.Build(c,
    background.Color, background.Depth, "underwater",
    new UnderwaterOptions {
        PlanePoint = Vector3.Zero, PlaneNormal = Vector3.UnitY,
        ExtinctionPerWorldUnit = new(.35f, .08f, .035f),
        ScatteringColour = new(.01f, .12f, .18f),
        MaximumDistanceWorldUnits = 20
    });
return underwater.Output;
```

`UnderwaterComposition.WithOptics`で同じShaderの係数／色／上限を通常のUniform候補として変更できる。平面や必要能力の変更は完全compositionを作る。`UnderwaterAuthoring.Evaluate`は明示したEye／near-plane rayのCPU数値診断入口。helper自体にはHistoryや毎FrameのCPU画像処理を追加しない。

`RequiredFeatures`は必須要求を検査する。実装能力は`PlanarExit/RgbExtinction/HomogeneousScattering`。未実装の`DeformedExit`、`SurfaceTotalInternalReflection`、`MultipleWaterLayers`、`PhysicalCaustics`はそれぞれ`UNDERWATER_DEFORMED_EXIT_UNSUPPORTED`、`UNDERWATER_TIR_UNSUPPORTED`、`UNDERWATER_MULTIPLE_LAYERS_UNSUPPORTED`、`UNDERWATER_PHYSICAL_CAUSTICS_UNSUPPORTED`で拒否する。波面exit、interface屈折／全反射、重なる水域、光の集束と遮蔽によるphysical Causticsの完成を、この平面輸送APIの完成とはしない。

## 7. 有限eventのripple／短いwake

`OceanInteractionEvent`はGame側が受理したeventを、明示したXZ平面と秒へ投影した描画データである。`OceanInteractionKind.Ring`はradial packet、`Wake`は`Position`から`Direction`に沿った有限線分。`StartTime/Amplitude/Wavelength/PropagationSpeed/Width/DecayRate/Lifetime`でpacketを指定する。Wakeは短い解析trailで、船速から導くKelvin spectrumや水の物理的なimpulse応答ではない。GPU値を権威あるSimulationへ戻さない。

`OceanInteractionAuthoring.Build(c,id,events,options,initialTime)`は1 Retained Compute fieldを返す。RGBAは`(height,dHeight/dX,dHeight/dZ,bounded foam injection)`。`OceanInteractionOptions`で角点／world size／8～256の解像度とall-time変位上限を宣言する。最大8 eventの固定slotでIRを維持し、inactive eventも含む絶対振幅の合計を`MaximumHeightDisplacement`以下に検査する。standalone fieldでは最短波長をcell幅の2倍以上、最小幅をcell幅以上とし、不足は`OCEAN_INTERACTION_NYQUIST`で拒否する。

```csharp
OceanInteractionEvent[] events = [new() {
    Kind = OceanInteractionKind.Ring, Position = new(0, 0),
    StartTime = 0, Amplitude = .1f, Wavelength = 1,
    Width = .5f, PropagationSpeed = 1, Lifetime = 3
}];
var interaction = OceanInteractionAuthoring.Build(c, "interaction", events);
// 次のDrawまでに、最新の完全event snapshotと時刻を一緒に設定する。
var values = interaction.WithState(events, completedSeconds);
job.SetParameters(session, session.Revision, interaction.PassId, values);
```

fieldを作らずGeometryへ直接追加する場合は、`SampleExpressions`または`ModifySurface`をsurface factory内で使う。`ModifySurface`はcurrent displaced XZで解析heightを評価し、upstreamのchoppy水平変位も含めてchain ruleで両接線を変更する。返された`OceanInteractionSurfaceModification.Surface`を`OceanGeometryAuthoring.Build`へ返し、`options.ExpandBounds(baseBounds)`で全event更新を覆うBoundsを指定する。event座標とsurfaceは同じlocal XZを使う。custom geometryのsampling footprintは作者が最短波長／幅と格子密度で保証する。

`WorldFoamSource`はworld XZ eventをworld泡callbackへ接続する入口。既存の`waterFoamTime`など同じownerのClock式を渡す。local surfaceへ投影したeventをそのままworld eventとして渡さず、変換されたMeshでは座標系を明示的に合わせる。screen MotionやFFT parameter UVをworld位置として流用しない。`OceanInteractionAuthoring.Evaluate`はdoubleの診断参照で、通常FrameのCPU field生成ではない。

`WithState`は最新の完全event snapshotとClockを一括してShader値へする。`OceanInteractionExpressions.WithEvents`は同じShaderのevent値更新入口。Clockだけの進行はHistoryを保持するが、eventの追加・削除・位置等の通常Uniform変更は保守的にderived Historyをcoldにする。連続して動く船のsourceを変更しながら既存泡を無条件に保持する政策は未実装。再構成・保存・候補交換は既存Job／owned pipelineを使い、slot増加や追加Passの予算を例外扱いしない。

透明sprayは未実装。一般blend／depth-write policy、透明物の順序、粒子の生成／寿命／所有、必要に応じたappend／indirect等のBackend能力が別に必要である。解析ripple／短いwakeのGeometry変位やfoam injectionを、流体Solver・継続的な船体相互作用・透明飛沫の完成とはしない。

## 発見、保存、確認

CLIの`--shader catalog --id pipeline.numeric-buffer`で完全な関連API・制約・文書を取得する。全体catalogはAPI数と`publicApiComplete`を持つ概要で、完全列挙が必要な契約は表示された`apiDetailsCommand`を使う。32KiB上限を引き上げず、関連契約だけを取得できる。

Cook、候補交換、Inspect、必要時Tensor／Capture、DPVのowned保存は既存の公開Jobを使う。候補失敗は旧成功版／warm Historyを保持し、新owner／Reload／Restartはcold。通常Drawに画像・Tensor転送を加えない。確認用CLIは`eng/verify-ocean-priority.ps1`、原本の失敗も保持する。Native全GPU・SDK・他Target・1080p新構成・一般動画品質・長期60FPSは、それぞれ確認結果が得られるまで未測定とする。
