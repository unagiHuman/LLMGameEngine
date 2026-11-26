# GPU billboard・煙の限定V3契約

2026-10-09。repository rootで、統合済み描画10.70へV2の有限Emitterを接続し、煙の最初の範囲を追加する。Windows CoreCLR／HDR Forward／GPU受付容量1。既存24Pass／4History、Shader・頂点ABI・保存容量を維持する。

## 公開構成

`GpuBillboardParticleAuthoring.CreateMesh/BuildEmitter/SpriteMaterial`、`GpuBillboardParticleOptions`、`GpuBillboardParticleComposition.WithFrame`を使う。有限rate／burst／clock／epochの意味は[V2](vfx-gpu-emitters-v1.md)と共通。`GpuParticleEmitterAuthoring.BuildEmitterWithGeometry`は公開Computeから独自の頂点Bufferを返す入口で、32byte頂点と`Options.Bounds`内に収める。これは一般scatter／indirectではない。

既定64、最大128のpower-of-two slot。3 NumericHistoryを保持し、Emitter input／stateに続けてcenter＋key、rank、inverse permutation、quad頂点の6 Computeを実行する。Cameraはruntime-owned View座標から読む。Camera変更を普通のUniform更新へ変換しない。座標演算だけのComputeにはscene Depthを暗黙依存させない。

aliveを前へ、View方向の奥から手前へ、同depthは元slot番号の昇順に安定整列する。deadは後方でslot順。固定N×Nの比較とinverse lookupで、CPUへの粒子転送・可変draw数・atomicは使わない。最大128はこのsort構成の明示的な上限で、大量粒子への受入を示さない。

単体 billboard の `GpuBillboardParticleOptions.DeviceBudget` と composer の `Resources.UseDeviceBudget` を両方指定すると、128を超える基数2の emitter 容量を使える。上限は元の emitter の16,384スロットと実際の予算で決まる。`BuildEmitter` は同じ比較順の bitonic network を使い、各段でGPUのキー bufferを読み書きする。降順・昇順と比較相手の間隔は Uniform で渡して同じ Compute 製品を再利用し、段ごとの資源は既存の DeviceBudget に計上する。最後のキーから描画順を、二分探索で各元スロットの順位を生成する。既定の経路と複数 emitter の共有 effect には従来の上限を適用する。予算を指定せずに128を超えると `GPU_BILLBOARD_OPTIONS`、composer が未設定の場合は `GPU_BILLBOARD_DEVICE_BUDGET_REQUIRED` を返す。

rank／inverse lookupは既存公開`LoadBufferTexel()`で整数texelを直接読み、`OutlineComputeValidation()`でfinite／Buffer read検査を関数呼び出しに保持する。IR23の保存済みpolicyと固定Slang targetを使い、個々のShaderの1MiB上限を緩めない。

Viewのinverse VPからRight／Upを取得し、直交化したbasisでCamera rollへ追従する。各粒子は4頂点／6index。Position3／Normal3／UV2の32byteを維持し、ageをNormalへ隠さない。birth／deathでは連続のsize envelopeを使い、消失時はquadを中心へcollapseする。UVはatlasの最近傍frameを選ぶ。frame補間とpixel coverageの連続fadeは未接続。

## 明示した透明Surface

`ForwardMaterialBlend.Premultiplied`と`RenderShaderBuilder.BuildPremultipliedSurface`を組み合わせる。新ABIは`engine-premultiplied-surface-v1`。owned IRのentry名に`enginePremultiplied_`を保持する。旧opaque/additiveのentry、IR schemaと生成Sourceを維持する。

BaseColor.wを有限のopacity[0,1]として検査する。Surface側は非関連RGB／LightingRadianceを渡し、HDR wrapperでRGB×opacityを一度だけ行う。native blendはOne／OneMinusSrcAlpha、DepthWrite=false。opaque destination alpha、ObjectIdとSurface guideを保持する。opaque→premultiplied→additiveの順で描く。

初回は単一のpremultiplied Instance、identity World、CastShadow=false。Deferred／GBuffer／ProbeとForward GPU2を拒否する。別instanceを跨ぐsortや透明Motion／Temporal historyは未完成。

## Soft intersectionと所有

`MaterialOpaqueDeviceDepth()`／`MaterialFragmentDeviceDepth()`は同Viewのdevice depthで、linear metreではない。`SpriteMaterial`のcoverageはatlas alpha×opacity×saturate((opaque-fragment)/softDeviceDepth)。投影とclip面の選択で見え方が変わる有限の芸術的応答とする。

opaqueを完了した後、Depthを私有sampled snapshotへGPU内copyし、original Depthをattachmentへ戻す。LOADするtransparent passでsnapshotを読む。書き込み中のDepthを同時sampleしない。snapshot資源、copy、layout/accessの遷移をRenderGraphとnative所有台帳へ接続する。通常frameで画像・Depth・粒子をCPUへ転送しない。

Live Profileは`forward-premultiplied-hdr-v1`を明示し、実deviceのHDR blend／independent blendを検査する。Shader／geometry候補失敗は旧版を維持し、snapshotもowner終了時に回収する。

## 保存と未確認範囲

完全owned PipelineはMaterial／atlas／Compute／clock／有限inputを保存する。新ownerではV2と同じ解析的cold再構築を行い、GPU checkpointは保存しない。Effect input JSONの単独保存はatlasや描画Pipelineを含めない。

参照映像品質、透明の変形Motion／reactive／TAA、Camera cut品質、frame補間、複数Emitter全体のsort、linear-depth soft range、大量粒子、GPU2、海のColor Historyとの混在、NativeAOT／SDK／他Target、安定60FPSは未認証。実測は[進捗](../plans/vfx-billboard-smoke-progress.md)へ記録し、元VFX checkoutのV2結果とrootの確認を分ける。
