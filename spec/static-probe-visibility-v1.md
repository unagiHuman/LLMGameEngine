# 静的Probeの実Depthによる遮蔽判定

2026-10-06。「実形状に基づく遮蔽判定」の対象。[主要確認と残務](../plans/static-probe-visibility-progress.md)を参照する。

## 制作の入口

Probeの位置から6方向を実GPUでRasterし、最初に当たった形状までの距離を保存する。receiverまでの距離と比較したfactorを、既存の公開`StaticProbeCoverageBuilder`へ接続する。作者の部屋maskとは異なり、CaptureしたSceneの実Mesh／Instance transformによる遮蔽を使う。

固定の照明PassやSample分岐を追加せず、標準C#のShader／Cube／coverage式からForwardとDeferredへ合成する。既存の距離weight、outside、Diffuse／Specularの合成契約を維持する。

これは静的な6面first-hitの角度離散化近似である。任意のScene rayを交差させるray tracing、正確な反射交差、多bounce、動的GIの完成を意味しない。遮蔽するのはProbeからreceiverへの寄与であり、receiverから鏡面反射方向への完全な可視性ではない。

## Captureと保存

`StaticProbeVisibilityBakeJob.Bake`へ、現在Sourceを照合できる`StaticProbeAsset`、Capture用`DevelopmentPipelinePackage`、`ForwardFrameInput`、明示予算を渡す。同じProbe位置・CaptureSize・near／farのCameraを使い、6面の実Depthを取得する。Sourceを所有copyして再照合し、失敗・cancel時も専用Rendererを回収する。既存のHDR BakeからDepthを再利用したとは扱わず、6面を別にCaptureする。

Depth<1は公開`RenderViewInputs`のinverse VPで復元し、Probeからのradial CameraDistanceへ変換する。Depth=1はclearとする。1 mipの既存RGBA32F CubeへR=radial distance、G=hit 1／clear 0、B=0、A=1を保存する。clearのRは0。数値距離であり、gamma変換や照明色としての解釈は行わない。

独立SPV1は最大512KiB。recipe、linked Diffuse Probeのexact hash、Source input／Capture package／元Probeのstate receipt、全Cube bitsを保持する。Load／Inspect／SaveはGPU不要で、hash・長さ・version・UTF8・Cube形状・全値・canonical bytesを検査する。公開`Create`による作者データも可能である。作成／Loadの成功やhash一致は、GPU Captureの真正性や最新geometryの証明ではない。

`RequireProbe`は同じIDだけでなく、linked Diffuseの全content hash、配置、半径、Capture recipeとreceiptを照合する。`RequireCurrentSource`はlinked Probeと呼出側の現在Package／Sourceを明示照合する。元Probeのstate receiptを新Captureの現在state保証として扱わない。

geometryやCapture依存値が変わったら、現在SourceでSPBを更新し、新SPVをBakeして両者を受理する。旧Assetはimmutableに保持される。現在Sourceの照合は明示操作であり、rendererが毎frame自動でSceneの最新性を照合する機能ではない。

## Shaderでの読取

`StaticProbeVisibility.Bind`はMaterialまたはG-buffer Lighting builderへCubeを一度登録する。返るbindingの`Factor`をDiffuse／Specularのcoverage callbackで共用できる。同Graph、donor ID／位置／半径、exact Probe associationを検査し、異なる所有者を拒否する。

現在Cube samplerはLinearなので、receiver方向を選択faceのtexel中心へsnapしてLOD0で読む。保存radial distanceを、そのsnap方向の最大軸成分でface-axis distanceへ戻し、receiverの最大軸distanceと比較する。`axisBias`は選択faceの軸に沿う非負有限なworld distanceである。biasをdevice Depth単位として扱わない。

選択faceの軸distanceがnear未満／far以上のreceiverは未Capture領域としてfactor=0。範囲内でclearなら1、hitならreceiverが最初の遮蔽物＋biasより手前にある場合だけ1。戻りの有限[0,1]検査を既存のsticky invalid検査へ接続し、GPU上の不正候補を拒否して旧warm描画を保つ。

薄い壁、silhouette、Cube faceの境界、texel未満の開口は有限解像度の影響を受ける。Probeはnear clip内に遮蔽物が入らない開放位置へ置く。near前の遮蔽物をCaptureできるとは保証しない。Captureは現行opaque、two-sided Rasterの形状を使い、透明・変形・任意alphaの遮蔽契約を追加しない。

```csharp
// warm/coolは現在SourceからBakeしたStaticProbeAsset。
var job = new StaticProbeVisibilityBakeJob();
var budget = new StaticProbeVisibilityBakeBudget(
    MaximumDepthReadbackBytes: 24L * 32 * 32,
    MaximumSavedAssetBytes: 128 * 1024);
StaticProbeVisibilityBakeJob.Estimate(warm).RequireWithin(budget);
var warmVisibility = job.Bake(warm, capturePackage, source, budget).Asset;
var coolVisibility = job.Bake(cool, capturePackage, source, budget).Asset;
warmVisibility.RequireCurrentSource(warm, capturePackage, source);
coolVisibility.RequireCurrentSource(cool, capturePackage, source);

var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
var w = StaticProbeVisibility.Bind(b, warmVisibility, warm.DiffuseProbe, "warmDepth");
var c = StaticProbeVisibility.Bind(b, coolVisibility, cool.DiffuseProbe, "coolDepth");
StaticProbeCoverageBuilder visibility = x =>
    (x.ProbeId == warm.DiffuseProbe.Id ? w : c).Factor(x, axisBias: .02f);
var diffuse = MaterialDiffuseProbe.Radiance(b, b.Surface,
    [warm.DiffuseProbe, cool.DiffuseProbe], coverage: visibility);
var lighting = b.BuildRadiance("roomLighting", diffuse);
// compose.Deferred(..., lighting): 同じ公開制作Job・候補検査・保存へ接続。
```

現行Material／DeferredのTexture合計上限は4。2 donorのDiffuse＋Visibilityは4枚、1 donorのDiffuse＋Specular＋Visibilityは3枚。同じbindingのFactorを共用すればVisibilityを重複登録しない。2 donorの全Diffuse＋Specular＋Visibilityは6枚必要で、現行上限で明示拒否する。暗黙削除や容量上限の引上げは行わない。

## 予算と開発保存

GPUなし`Estimate`は6面decoded f32 Depth量`24C²`、Distance Cube logical bytes`96C²`、全SPV1 bytes`372＋IDのUTF8長＋96C²`を返す。budgetはGPU作成前に検査する。decoded Depth量はCapture全体のColor／ID／互換Shadowやnative Depth形式を含む総readbackではなく、総VRAM／wallも予測しない。

通常のowned DPVは実行IRと数値Cubeを保存し、cold復元できる。SPVの独立recipe／current-source receiptをDPVが保存・再照合したとは扱わない。TPB1はSPB receiptだけを所有するため、`staticProbeVisibility` native式を含むMaterial／Deferred ShaderのCreate／Loadを`PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED`で拒否する。Probeだけ更新して古いVisibilityを残すTPB1交換を防ぐ。後続の[TPB2／Console・SDK統合](development-probe-visibility-v1.md)が全SPV recipe／出所を所有し、Probe＋SPVのatomic Reloadへ接続する。保存した出所を現在Sourceの最新性証明としない。

修正用Codeは`PROBE_VISIBILITY_PROBE_MISMATCH`、`PROBE_VISIBILITY_GRAPH_OWNER`、`PROBE_VISIBILITY_CONTEXT`、`PROBE_VISIBILITY_BIAS`、`PROBE_VISIBILITY_BUDGET_DEPTH/ASSET/VALUES`等。既存のSource stale診断、Texture容量診断と実GPU finite拒否も維持する。Catalogの`material.environment`／`material.specular-probe`からAPIと本契約を取得できる。
