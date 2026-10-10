# 透明Temporalの直接Image入力契約

2026-10-09。限定V3の透明Temporalで、native透明層を全画面Color bufferへコピーする1 Passを省く明示入口を追加した。Windows CoreCLR／HDR Forward／GPU1のfocused API・実GPUを確認済み。[進捗・最終Source／Productと実測](../plans/vfx-transparent-layer-direct-progress.md)へ今回の結果を記録し、[前工程の結果](../plans/vfx-temporal-appearance-progress.md)は別製品の履歴として維持する。

## 公開入口と旧契約

```csharp
var temporal = TransparentTemporalHistoryAuthoring.BuildFromImage(
    composer, view, view.Color, "smoke-view", options);
```

`BuildFromImage`は作者が明示して選ぶ。入力は同owner・同Forward Viewの未加工`view.Color`に限り、後処理は返された`Color`へ接続する。同ownerでもgraded／fogged等の加工済みColorは`TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED`で拒否する。宣言前の`UseResourceProfile(RenderResourceProfile.Extended)`と既存の透明Temporal／scoped History featureを引き続き明示する。

既存の`TransparentTemporalHistoryAuthoring.Build`は4 Passの構成を保持する。旧呼出しのIR・JSON・生成Shader Source hashを変更しないことを互換契約とし、新入口への暗黙の置換は行わない。互換性の実測・生成物照合は専用進捗へ記録する。新入口は既存のImage宣言から実行計画を構成し、既存の保存・所有・検査上限を緩めない。

|処理・公開診断|既存`Build`|明示`BuildFromImage`|
|---|---|---|
|packed Surface準備|1 Compute Pass|同じ1 Compute Pass|
|native透明ColorのColor bufferへの取り込み|1 Color Pass|省略|
|透明層のresolve|1 Color Pass|native透明Imageを直接sampleする1 Color Pass|
|現在full Colorへの合成|1 Color Pass|同じ式の1 Color Pass|
|recipeのPass数|4|3|
|`CurrentLayer`|取り込んだColor|`null`|
|`CurrentLayerImage`|`null`|同Viewのnative透明Color Image|
|`ResolvedLayer`|resolveした透明Color|resolveした透明Color|

Surface／Color Historyのstoreは別の既存操作で、3 Passという数に含めない。Surfaceとresolved layerの保存を省く最適化ではない。`CurrentLayer == null`を透明層が存在しない意味で扱わず、直接経路の診断では`CurrentLayerImage`を参照する。

## Coreのsampled入力と同Viewの保証

新しい`TemporalAntiAliasing.ResolveSurfaceSampled`は、明示した線形Float4のsampled 2Dを現在色の入力として受け取る。`currentColor`、current source、previous color、surface、weightは同じShader Graphへ属する必要があり、現在色とresourceのLinearColor semanticを検査する。current sourceは`texture2D`、previous colorは従来の`colorBuffer`に限る。旧`Resolve`／`ResolveMotion`／`ResolveSurface`の入口は変更しない。

Coreのtyped handleはnative Imageの出所を証明しない。Image resourceと線形sampled Texture assetは同じ`texture2D`契約であり、sRGB assetを明示decodeして線形として扱う入力もその契約に含まれる。同View、render extent、sampler設定とnative画像所有は、構成する公開resource APIの責務である。

Vulkanの`BuildFromImage`は実際の`view.TransparentColor`を指定し、同owner・同View、Render extent、RGBA32F／LinearColor、Nearest／Clamp、mip 0を保証する。resolveの現在色はこのImageを明示sampleした値で、full Colorのbuiltin inputを代用しない。3×3 clampの中央と周囲8 sampleも同じImageを使い、合成で差し引く現在層も同じImageを読む。depth／numeric／cube入力や別ViewのImageを暗黙に代替しない。

## 数値・背景・alpha

透明層だけを以前の透明Motionで再投影し、現在の透明層RGBの3×3範囲へdonorをclampする。identity、前回Depth、coverage、対応Valid、reactive、有限weight上限と重なり拒否は[既存透明Temporal](vfx-temporal-appearance-v1.md)の契約を保持する。一般multi-layer再構成やOITを追加する変更ではない。

resolved layerのalphaは現在のnative透明層alphaを保持する。これはsource-over coverageであり、重なり検査用のsum-alphaを持つ`TransparentCoverage`とは区別する。最終式は引き続き`float4(currentFull.rgb + resolvedLayer.rgb - currentLayer.rgb, currentFull.a)`である。現在のcoverageによる背景減衰と現在full Colorのalphaを保ち、背景込みColorを煙のMotionで再投影しない。

ColorHistoryにはresolved layerだけを保存する。現在層のRGBが0でも背景の減衰を履歴へ混ぜず、cold／無効donor／weight 0では現在層へ戻る。atlas補間、coverage fade、交差fade、slot correspondenceの意味を変更しない。

## 依存・History・保存

native透明attachmentのRaster writeからresolve／composeのsampled readへの依存をGraphに宣言し、実行時にImage layoutとmemory barrierを適用する。両read後、次frameのattachment writeへ戻す遷移も必要である。直接sampleするために通常frameの画像転送やparticle readbackを追加しない。明示Captureと検査metadataは通常転送量と分けて記録する。

packed Emitterのpacket／stateはShared scopeの2 NumericHistory、透明Surface／resolved HDRはView scopeの2 Historyで、合計4を保持する。Camera cutと投影方式変更はView cacheと前回Cameraをresetし、受理済みparticle stateを保持する。Run／Build／Asset／RenderEpoch／simulation branch、Tick rewind等の全cold条件は従来どおりで、同frameに重なる場合も全coldを優先する。同clockとevent packet受理の契約を変えない。

owned保存は宣言・shader・resource・bindingを保存し、native Image pixelやGPU History checkpointを復元しない。fresh ownerは入力からcoldに再構築する。portable参照はowned exportとresolverで照合し、候補Cook／GPU検査に失敗した場合は旧受理版・History・所有を保持する。GPU結果は権威あるSimulationへ戻さない。

## 容量とTarget

1920×1080の取り込み先RGBA32F bufferを1本省く論理削減は`1920 * 1080 * 4 * 4 = 33,177,600bytes`（31.640625MiB）。これは論理resource容量の差であり、native peakやGPU時間の実測改善ではない。native透明attachment、packed Surface、2 View Historyと各storeは引き続き必要である。

既存24Pass／4History、32byte粒子頂点、Shader／resource／native／owned保存容量の上限を維持する。単一identity WorldのPremultiplied Instance、既定64／最大128slotの限定V3で使う。Standard Profileの予算を緩めず、Extendedを明示する。

今回の実装対象はWindows CoreCLR／HDR Forward／GPU1。NativeAOT／SDK／他Target、Forward GPU2、大量粒子／indirect、複数Emitterのglobal sort、一般multi-layer Temporal、長期性能・安定60・一般動画品質は未確認である。Targetや必須feature不足は具体的な診断へ接続し、未確認環境を認証済みとして扱わない。
