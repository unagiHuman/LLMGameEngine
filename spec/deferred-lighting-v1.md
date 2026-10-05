# 公開G-buffer読者・Compute照明 v1

2026-10-05。DF1読者側＋DF2の初回契約。Windows単GPU・単Queue、不透明rigid・単View・sample1のG-bufferを、作者の型付きCompute式から同pixelで読み、独立Linear HDR float4 Bufferへ出す。旧Forward色／照明／Postをこの実行の入力にしない。

## ゲーム側の制作例

`geometryPackage`は同じSurfaceの`CookGBuffer`製品、`sceneFrame`はそのScene／Cameraを持つ`RenderSceneFrame`とする。以下は公開C#の式をCookし、既存Rendererに独立producerを追加する。制作Job／Consoleへ全構成を反映する入口はDF3／DF4で接続する。

```csharp
var b = new RenderGBufferLightingBuilder(geometryPackage.Layout);
b.SetLighting(new RenderLighting([
    RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 2f)
]));
var gain = b.Uniform("gain", 1f);
var direct = MaterialLighting.Direct(b.Graph, b.Surface);
var authored = b.BuildRadiance("myLighting", b.Graph.Scale(direct, gain.Expression));
// BuildRadianceは明示recipeとしてSurface.Emissionを一度足し、alpha=1にする。
// Emissionを自分で組む場合はaddEmission:false、float4を組む場合はBuildを使う。
var product = cooker.CookGBufferLighting(authored).Package;
var geometry = renderer.CreateGBufferProducer(
    "geometry", "world", "view", geometryPackage, null, 65, 49);
var hdr = renderer.CreateGBufferLightingProducer(
    "lighting", geometry, product, authored.Binding);
renderer.DrawGBuffer(geometry, sceneFrame, "world");
renderer.DrawGBufferLighting(hdr);                  // GPU内にHDRを保持する
renderer.DrawGBufferLighting(hdr, authored.WithParameter(gain, .5f).Binding);
var inspection = renderer.InspectGBufferLighting(hdr);
var region = renderer.ReadGBufferLighting(hdr, 20, 20, 3, 2); // 明示要求時だけreadback
renderer.ReleaseGBufferLightingProducer(hdr);
renderer.ReleaseGBufferProducer(geometry);
```

`b.Pixel`からDepth／Coverage／Identity／WorldPosition／ViewDirection／Uvを取得できる。Identityは整数の下位16bit／上位16bitをそれぞれ正確なfloatへ分けたfloat2であり、float一個へ丸めない。Surfaceを使う既存の`MaterialLighting.Direct`、`MaterialEnvironment.Radiance`、型付き演算・再利用Native関数を組み合わせ、独自の照明項を追加できる。環境IBLの`MaterialEnvironment.Radiance(b, b.Surface, environment)`はCubeとintensity／yaw Uniformを所有する便利APIである。

影は`b.Shadow("sunDepth", declaration)`から得たhandleを`MaterialLighting.Direct(b.Graph, b.Surface, handle)`へ渡す。declarationは同じSceneとCastShadowのDirectional Lightを指すこと。照明なしの背景pixelは作者の式を実行せず、black／alpha1を出す。

可視率だけを独自式に使う場合は`b.Graph.ShadowVisibility(handle, b.Pixel.WorldPosition)`を使う。Direct／SceneLights resource／Light UBOは必須ではなく、LightなしではShadow metadataのordinalを−1にする。宣言自体のLight／方向／projectionとsource Sceneを検査し、Lightを明示する構成では従来どおりID／方向／CastShadowの対応と不足mapを検査する。

`gbufferSurface` logical resource markerとIR14、専用`engine-gbuffer-lighting-compute-v1`だけでCompute Light／Cube／Directional Shadowを許可する。旧IR1〜13／Material／Color／数値Computeの製品・ABIは維持し、旧wrapperへ未対応resourceを渡す要求は明示拒否する。

公開CurrentPixelはSurface、device Depth、Coverage、exact ObjectIdのlow16／high16、UV、WorldPosition、Surface→Eye ViewDirectionを返す。World Normalと作者RoughnessはG-buffer値、位置と視線はその成功Drawの保存Cameraから復元する。任意UV／LOD／他View／他frameの読者は初回未対応。Outputは作者が組み立てたfloat4 LinearColorであり、Emission／IBL／独自項を暗黙追加しない。

背景は全plane=0／ID=0／Depth=1のclear値だけとし、Graph関数を呼ばずHDR RGB=0／alpha=1へ出す。coverage／ID不整合、NaN Surface witness、covered Depth1、再構築不能、非有限出力はNaN witnessとして必要時Readで拒否する。最後のSelectで不正計算を隠さない。通常Drawだけで全GPU画素候補検査を完了したとは扱わない。

set0はoutput uint StorageBuffer=0、保存View44float=1、Depth=2、uint ID=3、RGBA32F planes=4〜11。set2は320B numeric Uniform=0、Cube images=1〜4、Cube sampler=5、16 Light／1040B=6、Directional Shadow parameters80B=7／Depth image=8を必要な製品ごとに宣言・検査する。set1は空。Reflection／形式／Device上限／memory／owner／layout／Scene・View／producer revisionを検査する。

Light値・Uniformの変更は同じ製品／resource layoutなら再Cook・native再作成を行わない。Cube／Shadow製品の変更は別候補を明示作成し、旧HDRを保持する。Shadowは同じ保存Sceneの全Casterから独立Depth producerとして描き、対応Light ID／方向／Sceneを照合し、そのLightのDirect項にだけ作用する。IBL／Emissionへ影を掛けない。Cube uploadとDepth writeの依存はCompute読取へ接続する。

通常HDR Drawは画像readback／CPU画像転送0。必要時Readは単一HDR ROI／4MiB上限、保存bufferからcopy-only、revision非更新。G-buffer再Draw前の旧HDRは消費元revision付きで保持する。解放済み／別owner／未描画G-buffer・不一致layout／不足bindingを具体拒否する。正常停止でDescriptor／Pipeline／Buffer／Cube／Shadow資源を回収する。

主要確認はpacking変更のfield/HDR同値、独立BRDF／位置／視線／Cube／Shadow参照、背景・非有限拒否、別Cameraの描画後にも旧producerのCameraを使用、Light／Uniform更新、失敗保持、所有製品・bindingの別PID復元、GPU-only Drawと正常回収。DF3 Post／Present、DF4 Job／DPV／Console／Catalog、一般Image reader／2D Texture／任意dispatch／Target・1080p性能・正式受入は別工程。
