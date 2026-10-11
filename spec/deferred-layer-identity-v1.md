# Deferred LayerのDepthとexact Identity

2026-10-11。水・透明合成などを公開C#で組み立てるための、同View背景surfaceの読み取り契約。[海の使用例](ocean-foam-submersion-v1.md)。

## 制作API

```csharp
var background = view.Layers["background"];
var sample = shader.Identity("backgroundSurface", background.Identity);
var depth = shader.Graph.SampleDepth(sample, uv);
var identity = RenderMotionShader.SurfaceIdentity(shader.Graph, sample, uv);
```

`RenderDeferredLayerOutputs.Identity`はそのLayerが既に所有するDepthとR32Uint ObjectIdのborrow。既存3引数のoutputs ctorは残し、Identityを明示供給しない手動outputsへのアクセスは具体的に拒否する。Layerのselection／Scene／View／current producerに結びつけ、他composerへ持ち出したbindingや存在しないLayerの組合せを拒否する。水のopt-inは背景Depthとの同一producerも検査する。Scene／Mesh／ObjectId自体はcallerが供給する。

`RenderShaderBuilder.Identity`は`identityDepth2D`という一つの宣言resourceを返す。Compute／Colorの数値Shaderで、既存`SampleDepth`と`SampleSurfaceIdentity`を使用できる。Fragment／MaterialやMotion samplingへ転用しない。exact IDを通常Float1へ変換せず、`(id & 65535, id >> 16, 0, 1)`に分割する。ID0、clear Depth1、有限なUV domain外ではIdentityはzero。Depthの通常Sampleは従来のnearest/clamp／LOD0を保つ。非有限UV・LOD／Depthの数値不正をclearやdomain外へ隠さず、候補guardへ伝える。

同じpixelを比較するときはDepthとIdentityを同じtexel UVで読む。連続Color UVとDepth用texel UVは異なるため、作者が明示して対応させる。ObjectIdはそのViewの最前surfaceだけを識別し、隠れたgeometryや一般ray first-hitを取得しない。

## 実行と保存

Shader resources8のうち一宣言を使い、native descriptorはFloat Depth imageとuint ObjectId imageの2枚として数える。追加framebuffer／GPU image／History／Motion tableを作らず、source ownerが資源を回収する。native Device descriptor上限を検査する。主Forward／Motion identityの従来経路はそのまま保持する。

使用時だけShader IR31／`surface-identity-depth-v1`を宣言し、ColorPlan schema30でDepth resourceとObjectId resourceを保存する。旧pair未使用のShader IR／Source／binding／ColorPlan versionを変更しない。Cookのreflectionは追加uint Texture2D、descriptor slot、型とreadonly accessを検査する。合成Pass／Resource表へ両producer依存を登録し、owned package、JSON復元、候補交換でも同じ宣言とLayerを照合する。

同frame資源への再bindingは現在ownerのLayerを参照する。GPU資源のcheckpointを保存する方式ではなく、cold ownerでは現在Sceneから再描画する。旧成功候補の保持、有限値guard、scene selectionの実ObjectId検査を維持する。

## 水の接続

`WaterSurfaceAppearance.ReadRefractionDonorIdentity`は、既存background Depth resourceをpairへ明示交換する。`WaterSurfaceRefractionDonorContext.DonorIdentity`と`SameUvIdentity`を同resourceから読み、追加Shader resourceを使わない。作者は`RefractionDonorSurfaceConfidence`と`SurfaceCoverageFromDonor`で表面ごとのpolicyを宣言する。エンジンへ海のObjectIdやSample名による専用分岐を加えない。

初回の実確認はWindows CoreCLR／Vulkan Deferred／完了GPU1 ownerへ限定する。他Target、GPU2と一般非同期owner、全root／SDK／NativeAOT、参照品質や安定60FPSをこのAPIの実装だけで認証しない。
