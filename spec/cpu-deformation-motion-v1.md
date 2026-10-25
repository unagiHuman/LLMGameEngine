# CPU閉Meshの前成功形状Motion

2026-10-11。任意の固定indexed topologyを持つCPU Meshを、公開C#から既存のDeferred/Motionへ接続する。MaterialのUV、現在clock、未完了の予定frameを前成功形状の代用にしない。

## 制作入口

```csharp
mesh = mesh with { FixedTopologyMotion = true };
var layout = RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation;
// このlayoutでDeferredを制作する。別Layerは必要なchannelだけを明示できる。
// 既存のGeometryDeformationMotionAuthoring/CameraHeightfieldLatticeAuthoringは
// layoutを明示した場合だけCPU Motionを同じComputeへ融合する。
```

独自Motion Passでは`CpuDeformationMotionAuthoring.Merge(shader, view, screenUv, camera, fallbackRecord)`を使う。cameraは`shader.Motion(..., view.Motion)`。fallbackRecordは既存のprevious UV.xy/device depth.z/valid.wのFloat4で、同画素の他の表面に対するMotionを保持する。結果を既存Compute出力へ書く。追加作者Pass/追加NumericHistoryは0。

`TIDAL_FOAM_MOTION=Deformation`はTidal Coveの閉lobe/strandの既定。`Legacy`は旧layoutとHistory拒否を選ぶ明示比較。海面格子の前成功GPU頂点Historyはそのまま使う。

## 対応とGPU実行

`ForwardVertex`の32byteと既存5引数`ForwardMesh`ctorは維持する。opt-inの位置とindexだけを`RenderMotionFrame`が私有コピーする。ownerがFenceと既存数値guardを通したframeだけ`CommitMotionFrame`でbaselineにする。候補upload後のnative Mesh cacheをbaselineにしない。

現在frameのObjectId/SourceEntityId/MotionIdentity、MeshId、vertex product hash、頂点数、index全bytesが前成功frameと一致する場合だけ、同じvertex indexの旧位置へ旧Worldを適用する。run/build/asset/epoch、巻戻し、投影モード、明示resetも検査する。公開`TryGetPreviousDeformationWorldVertices`の返却配列はcaller所有で、元snapshotを変更できない。このAPIへ渡すpreviousはcallerが保持した前成功frameであり、Capture単体は成功完了の証明ではない。

Vulkanのbinding2/location13に旧world.xyz/flagの16byte頂点streamを渡す。旧world.xyzは現在三角形のperspective-correct重みで補間し、その後に前Cameraへ投影する。flagだけはnointerpolation。頂点ごとのprevious UVを先に割って補間する方式ではない。重複UV、閉じた上面/下面、UV seamでも対応にUVを使わない。

GBuffer schema4のoptional channelは`PreviousWorldX/Y/Z`と`DeformationValid`。全4channelをRGBA32Fで明示する。標準`deformation`planeのwは次の三値。

|w|意味|Motionの処理|
|---|---|---|
|1|宣言済み、前成功形状と対応する|旧worldを前Cameraへ投影|
|-1|宣言済み、cold/reset/topology等で対応しない|valid0。rigidへ代替しない|
|0|通常のMesh/背景|既存fallbackを使う|

対応validはDepth/donor/色/NormalのTemporal検査とは別。Motionを得ても、既存の画面外・遮蔽・出現・色/Normal変化の検査でHistoryを拒否できる。

## 容量、診断、保存

1planeにつき16bytes/pixel、1080pでは31.640625MiB。Tidal Coveはmainだけに追加し、背景Layerは公開`StandardHalf`を明示して不要な旧SurfaceUvの15.8203125MiBを外す。旧構成との差は15.8203125MiB。Deferredの256MiB上限は維持する。旧World頂点upload、CPU位置/index snapshot、対応計算も増える。通常の画像readbackとは区別する。

`ForwardRenderer.InspectCpuDeformationMotion()`は宣言数/対応数/頂点upload bytes/具体的な拒否理由を返す。画面やGPU resourcesを読まない。`InspectRenderMotion`は従来のrigid対応数であり、新CPU対応数と混同しない。Catalog v85に入口・容量・制約を登録する。

Layerごとに異なるLighting layoutを選んだ場合、Composerは同じMaterial意図をそのlayoutへCookする。公開`RenderDeferredLayerDefinition.DefaultGeometry`/`GeometryPrograms`が製品を保持し、同Shader IRとMaterial key対応を親宣言が検査する。Layer資源表、GPU生成、Console保存とLighting Reloadはその製品を使う。旧4引数ctorのnull/nullは従来のmain共有を維持する。独立製品はDeferred schema5/ColorPlan schema29で保存し、既存owned Geometry9製品・768ファイル上限に含める。古いnull Layerのschemaとbyte経路は維持する。

`RenderAuthoringComposer.ReleaseCookCache()`は明示した制作工程の境で開発用メモリcacheだけを解放する。返却済みowned製品、Graph、累積Cook診断、GPU資源、disk cacheは保持する。後続の同recipeはdisk読込または再Compileになる。Tidal CoveはDeferred制作後に一度呼び、異なる2layout製品と後続Color/Computeを既存cache32製品/64MiBへ収める。容量超過を黙って無視したり上限を広げたりしない。

ownerの容量検査は、named MaterialがShadowを使い、実Material Shadow ownerのID/Scene/layout/content/Map数が一致する場合だけ、Lightingが借用するMapの重複計上を外す。Material ownerの全Mapを一度加算し、各Lightingのmetadata/Cube/Lightは残す。同IDだけでdedupしない。公開`RenderDeferredPipelineDefinition.LogicalBytes`はMaterial ownerが不明な保守的見積りを維持し、実GPU作成後の専有容量検査も維持する。このSceneのowner見積りは265,690,624bytes（253.382324MiB）。alignmentを含むnative peakとは別。

layout/Shader/Planは既存owned保存へ入る。ゲーム側のMesh/opt-in/Sceneはcallerが再供給する。前成功位置とCameraはruntime cacheで、saved pipelineへcheckpointしない。新owner/Reload/再起動はcoldから始める。旧layout schema1～3/旧Shader生成/descriptor ABIは新宣言なしで維持する。

初回対応範囲はWindows CoreCLR/Vulkan Deferred、GPU1完了owner、opt-in Meshごとに1instance、CPUが直接生成した固定index/頂点対応。複数instance、GPU生成stream、GPU2予定frameは具体的に拒否する。変化したtopologyはそのframeの対応を無効化し、成功後に新baselineを作る。canonical Material vertex以外のGPU変形、Scene自動保存、独立気泡のbirth ID/流体、部分水没、SDK/NativeAOT/他Target/全rootの認証は今回の範囲外。

public `DrawGBuffer`は、Deferred owner上でも未準備のopt-in CPU Meshを`CPU_DEFORMATION_PIPELINE_MOTION_REQUIRED`で拒否する。前回pipelineの短い旧頂点bufferを独立candidateへ使わない。Layerだけのdeformation layoutは`CPU_DEFORMATION_PRIMARY_LAYOUT_REQUIRED`で拒否し、Layerのattachment数も実Device能力で検査する。旧位置streamはMesh cacheと同じowner終端まで保持し、最大128Meshに有界。退役Meshの早期解放は後続のメモリ改善事項。
