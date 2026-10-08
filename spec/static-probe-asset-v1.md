# 静的Probeの独立保存と明示再Bake

2026-10-06。「UEのロードマップに戻って作業を進めて」の次工程。R10／R13とD4／D10の限定拡張で、既存の静的Diffuse／Specular Probeに制作データの保存・復元・再Bakeを加える。[実装結果・再現・残務](../plans/static-probe-asset-progress.md)を参照する。

## 公開制作契約

`StaticProbeAsset.Create(probe, options)` は既存Bakeで生成したProbeと、そのCapture設定を所有する。Diffuse／Specularのoverloadを持ち、ID、位置、影響範囲、Capture／Diffuse／Specular解像度、sample数、near／far、背景、source intent、Shadow policy、parallax boxを検査する。

`Save()` は独立したSPB1 byte配列を返す。`Load(bytes)` は生成済みProbeと設定・provenanceを復元する。全face／mipのHDR float bitsと既存Cube／Probe／Environment hashを維持し、LoadでCaptureやconvolutionを再実行しない。描画用の既存Material／Deferred APIへ復元したProbeをそのまま渡せる。

`RequireCurrentSource(capturePackage, source)` は保存された設定で既存のsource-current検査を呼ぶ。保存されたSourceState hashは作成時の記録であり、現在Simulation状態やSceneの最新性を認証しない。現在のgeometry／transform／Material／Light／Shadowと必要な選択Cameraの依存が変わればstaleとして拒否する。

`Rebake(capturePackage, currentSource, cancellation)` は保存recipeで新しいProbe候補を生成し、Asset、CapturedRadiance、readback量、Renderer回収観測を返す。呼び出し側が成功結果を公開するまで旧immutable Assetを保持する。cancel、無効入力、GPU／設定の失敗で旧Assetを書き換えない。新package／現在Sourceを明示供給でき、旧packageのhashとの一致を再Bakeの前提にしない。

```csharp
var baked = new StaticSpecularProbeBakeJob().Bake(capturePackage, source, options);
var asset = StaticProbeAsset.Create(baked.Probe, options);
File.WriteAllBytes("room.spb", asset.Save());

var restored = StaticProbeAsset.Load(File.ReadAllBytes("room.spb"));
restored.RequireCurrentSource(capturePackage, source);
var reflection = restored.SpecularProbe!; // 通常の公開Material／Deferred制作へ渡す

var candidate = restored.Rebake(currentCapturePackage, editedSource);
asset = candidate.Asset; // 成功後の明示交換
```

## SPB1と検査

- 独立Assetの上限は1MiB。既存CubeのCUB1上限とshape／値の制限を維持する。DPV512KiB、Console wire、通常Graph／Shaderの上限は変更しない。
- type／version／長さと全body SHA-256を検査する。全長を先に制限し、可変lengthを残りbytesと照合してから確保する。trailing bytes、未知type／version、欠落、非finite、Cube形状／mip不整合、recipeとprovenance／生成物hashの不整合を具体的な診断で拒否する。
- DiffuseとSpecularでは全face／mip、Capture source／package／radiance hash、Shadow宣言／選択hash、Environment source／sample設定を保存する。SpecularのDiffuse Cubeは同じ所有Probeへ結合する。
- f32はraw little-endianで保存し、JSON数値への往復やLoad時の再生成を要求しない。入力byte配列、Save結果、公開CopyFaceの変更から内部値を隔離する。
- hashは保存物の完全性・依存識別であり、第三者の真正性や実GPU Bakeの再証明ではない。現在Sourceを持たないLoad／Inspectでlatestと表示しない。

Scene、Capture package、元Captureのraw radiance、作者C#コード、GPU Handle、GPU History、Simulation Saveは含めない。Captureのradiance／package／state hashは保存されたcreation receiptであり、元CaptureやBake実行の再証明ではない。再Bakeにはcallerが現在のCapture packageとSourceを供給する。Rendererを暗黙常駐させず、既存の6面GPU Capture・CPU Diffuse／GGX生成と明示回収を使う。

## 発見と診断

`Inspect()` はkind、ID、現在所有hash、recipe／provenanceを機械可読のsnapshotとして返す。既存APIカタログのDiffuse／Specular契約からSave／Load／source-current／再Bakeを発見できるようにする。

ビルド済みPipelineProbeの `probe-asset-inspect --input <room.spb> --output <new>` はGPUを起動せず保存物を読む。独立suiteは `static-probe-asset --engine-root <root> --shaders <fixed> --output <new> --gpu`。NativeAOTではsource-generated JSONと同じbinary契約を使う。

通常の入口は `./eng/engine.ps1 render probe inspect --input <room.spb> --output <new>`。CoreCLR製品の入力・出力hashを照合し、変更があるときだけ準備する。stdoutと`asset-inspect.json`へ保存値を出し、`sourceCurrentVerified: false`と`gpuStatus: "not-requested"`で現在Source未照合／GPUなしを明示する。現在性の確認や再Bakeは上記公開C# APIから行う。

## 今回の主要確認

real Bake→独立Save→Load／別PIDInspect→通常Forward／Deferred使用を少数の主要構成で確認する。Shadowなしと宣言Shadow、Cube全bitsと全recipe／hash、変更後stale→明示再Bake、失敗・cancel時旧版保持、不正保存物の内部検査、正常GPU回収を対象とする。

一般visibility／parallax品質、多bounce、動的GI／Probe更新スケジューラ、複数Probe streaming、Consoleの編集UI／Asset Reload、他GPU・Target、1080p再Bake性能、LLM制作成功率／DF5、全旧回帰／正式保存点は別工程とする。
