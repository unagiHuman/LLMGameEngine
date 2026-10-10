# Console大気世代・雲の地表Shadow・雲Temporal v1

2026-10-07、工程10.50。検証結果は[進捗](../plans/development-atmosphere-and-cloud-progress.md)。前提は[大気とCloud](atmosphere-transport-v1.md)、[低解像度輸送](atmosphere-volume-performance-v1.md)、[背景準備・雲照明LUT](atmosphere-background-and-cloud-lighting-v1.md)。制作API→型付き宣言→実行計画→開発支援の四層を維持する。

## 完全大気世代とConsole

`AtmospherePipelineAsset.Create(bundle, ownedDPV, disableLegacyGeometryShadow:false)` は受理する一つのBundleと所有DPVをDPA1に保存する。Source／recipe／Model／Sky／Environment hashと直接Sunの値を含む。`Load/Save/ApplySun`からcompilerや再Bakeなしで復元する。総容量512KiB、metadata16KiB。既存DPV、TPB、wire上限は変更しない。

`ApplySun`は同世代の直接Sun、Sky、IBLを接続するためのCamera照明値を変更する。CameraのView／projectionやSimulationを変更しない。legacy geometry Shadowの完全世代をこのAssetは証明しないため、Shadowが有効な入力を既定で`ATMOSPHERE_PIPELINE_SHADOW_GENERATION_UNSUPPORTED`として拒否する。明示して保存した`disableLegacyGeometryShadow:true`だけが無効化を許可する。任意の作者callbackがBundleの全製品を正しく使うことは作者の契約であり、DPAの存在だけで任意Sceneの物理的一致を認証しない。

Sample development adapterには次の入口がある。

```csharp
adapter.EnableAtmosphere(engineRoot, source, options, compose);
adapter.ObserveAtmosphereSource(nextSource);
await adapter.AtmosphereCompletion;
```

`compose`は同BundleからSky／直接Sun／IBL／輸送を組み立てる公開C# callback。既定のSampleはForward、定数上方向Diffuse IBL、低解像度大気を使い、legacy geometry Shadow無効化を明示する。

Consoleの`--atmosphere <config.json>`は上記adapterと既存のgeneric automatic／staged Asset経路を接続する。configは`EngineRoot/Parameters/Settings/Options/Revision/SourceRequestFile`を持つ。JSONは完全Source設定を渡す。標準C#の`new()`による既定値をJSONの項目省略へ転用しない。生成例は[helper](../eng/verify-development-atmosphere.ps1)にある。SourceRequestFileは作者が明示した更新通知の入口で、Tickや大気自身のAsset反映から更新を再発火しない。Source、lease、Run／Build／Code／Sim／Branch／Asset／epochを照合し、背景候補を検査、診断ownerの採用と同owner成功Ackを行う。古いSource、壊れた設定、GPU候補失敗は旧受理表示を保持する。取消はjoinせずCompletionで回収を観測する。

採用時は診断Rendererと共有Rendererを完全候補として交換し、Game Viewのconsumerを再接続する。旧slotのreleaseとconsumer終了後に旧producerを回収する。consumer importは診断ownerの成功Ackと別段階であり、import失敗時の全rollbackを認証したものではない。通常表示の画像readback／CPU画像転送を追加しない。encoding4は`render-pipeline`のDPA1に限定し、旧DPV／TPBのencodingを維持する。`--pipeline accepted.dpa`で明示importでき、snapshotのexact Restartでも保存世代を復元する。

現在はstrict Sourceと単一更新laneで、Sampleの自動GIと大気schedulerの同時有効化を拒否する。継続weatherのage／lag政策、一般作者UI、Consoleの任意Shadow世代までの統合は後続。

## 選択Sunの雲→地表Shadow

```csharp
var b = new RenderGBufferLightingBuilder(layout);
var cloud = CloudGroundShadowAuthoring.Build(b, lights, "sun", medium,
    steps: 8, geometryShadow: declaredMap);
var terms = cloud.Terms(diffuseIbl, specularIbl);
var lighting = b.BuildRadiance("cloudGround",
    SurfaceLightingComposition.ComposeTotal(b.Graph, terms), addEmission: false);
```

`medium.SunDirection`には選択`RenderLight.DirectionToLight`の値をそのまま使う。exact方向／ID／所有・有限値を検査する。選択Sunの直接GGX光だけに雲のRGB Beer–Lambert透過率と、そのSunに対応したgeometry Shadow visibilityを掛ける。他LightはSun intensityを0にした不変rigから計算し、Emission／間接Diffuse／間接Specularは保持する。全直接光を一括減衰したり、全体からSunを引いて色を打ち消したりしない。

`CloudGroundShadowShader.Transmittance`、`DirectionalLightShader.Direct`は独自Shader構成にも使える。density callbackは型付き式を返す。4／8／16点のmidpoint積分で、receiverごとに評価する初回実装。Shadow mapや更新LUTの生成ではない。

CompositionはTransmittance／選択Sun／OtherDirect／GeometryVisibility等を公開する。`CloudGroundShadowComposition.WithSource`で既存definitionのUniform・remainder rig・geometry Shadowを一括更新できる。値のlayout変更は既存検査に従い候補再構築が必要。選択SunのcastShadowには同名mapが必須。他caster Lightの複数Shadowは既存1 named Shadow profileの範囲外として拒否する。

## 空間位置を使うCloud Temporal

`VolumetricCloudLowResolutionAuthoring.Build(..., temporal:new CloudTemporalOptions())`は光学S／Tの後に、明示anchor生成、履歴resolve、3 History保存を接続する。`CloudTemporalAuthoring.Build`は一般の公開輸送S／Tへ同じ構成を接続できる。

履歴は低解像度のS＋device depth、RGB T、world anchorの3枚。default HistoryWeight=.85、最大.95、DeviceDepthTolerance=.002、MaximumAnchorDistance=.5。anchorはclipした有限Cloud Box rayの幾何中点で、光学hitがなければ無効。密度重心や風の速度ではない。

anchorを**前の成功完了FrameのCamera**へ投影し、画面内、旧hit／anchor距離、receiver depthを検査する。現在receiverを前Cameraへ別に投影してdepthを比較する。現在の3×3範囲へ旧S／Tをclampし、物理S/Tをblendしてから既存の全解像度compositeを行う。地表Object IDやrigid Motionを雲の移動として使わない。不正な履歴値を重み0で隠さずGPU候補を拒否する。

Camera値の移動は継続可能。cut／初回／完全候補成功／受理済みappearance変更は既存の保守的cold resetを使う。失敗候補は旧warm保持。medium／density／太陽／Shadow変更は完全候補、風・animated densityは今回の静止world密度の範囲外。高速Camera移動、薄形状、雲輪郭、一般大気条件の動画品質は別評価とする。

CompositionはCurrent／Resolved／Histories／Anchors／Passを公開し、`Diagnostics:true`だけが判定Bufferと追加評価Passを生成する。通常表示では診断のreadbackを行わない。

## 一般のPrevious View／History extent

`RenderPreviousViewShader.Project(graph,motion,worldPosition)`は明示WorldPositionから旧CameraのUV／device depth／Validを生成する。Color／数値Computeで使用時だけShader IR21になる。same graph／same ownerのmotion2DとWorldPosition semanticを検査し、cold／cut、画面外、behindはValid=false。非finiteはsticky GPUエラー。CPU通常referenceには旧Camera contextがないため具体的に拒否する。ObjectId／Depth画像をsampleせず、rigid surface予測も行わない。現在のMotion frame契約のMotionIdentity登録は引き続き必要。

`ColorPipelineBuilder.NumericHistory(id,extent,initial)`は明示extentを持つ。RenderLevelをceil除算した寸法で両ping-pongを確保／初期化／保存／sample／Inspectする。同extentのRGBA32F源だけStoreできる。非default extent使用時だけColor Plan19、旧default History／IR1〜20／Plan1〜18の保存を維持する。History4、sampled Resource8、Native32、Storage16、Pass16／明示Extended24、既存保存・メモリ上限を増やさない。

## 発見と代表確認

`eng/engine.ps1 shader catalog --id volume.fog`と`--id pipeline.history`からAPI・入力・制限・資料を取得する。Catalog v49は21契約・32KiB以内を維持する。現Deviceの支持やGPU品質はCatalogだけで認証しない。

入口は[API／GPU helper](../eng/verify-atmosphere-followup.ps1)の`atmosphere-followup-api-probe`、`cloud-ground-shadow-probe`、`cloud-temporal-gpu-probe`と[Console helper](../eng/verify-development-atmosphere.ps1)。GPU probeにはbuilt CoreCLR PipelineProbeと固定Shader製品を渡す。Consoleは現行の完全固定Shader製品（effects／UI／finite-validation／resource-pack等）が前提で、helperは不足を起動前に具体拒否する。実行結果とSampleの容量・性能は進捗に記録する。NativeAOT／他Target／長期60FPS／LLM制作成功率／全旧回帰はこの代表確認と区別する。
