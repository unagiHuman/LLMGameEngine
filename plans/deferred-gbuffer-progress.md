# Deferred制作 DF0／限定DF1 — 公開Surface Raster／G-buffer

2026-10-05の後続「次よろしく」で[DF1読者側／DF2独立HDR照明](deferred-lighting-progress.md)を追加した。本書の画面照明未実装・次工程はこのG-buffer初回時点の履歴として読み、現在の次はPost／Present・制作Job／全構成保存である。

2026-10-05。「ロードマップに加えたら、出来るところまで実装せよ」による追加。[制作ロードマップ10節](llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)、[公開契約・C#制作例](../spec/deferred-gbuffer-v1.md)に従う。状態は**限定実装済み・主要経路確認済み**。独立画面照明までを含むDeferred全体や正式保存点の完成ではない。

## 使えるようになったもの

- `RenderGBufferLayout`／`RenderGBufferAttachment`：版付きの名前・channel配置、12必須field、fieldごとの色／数値意味、clear、Depth／exact uint ID。RGBA32F planeの順番と各channelを作者が変えられる。
- `CookGBuffer`／`RenderGBufferPackage`：Surface／layoutから照明なしの専用Vertex・Fragment製品を生成し、IR／source／hash／Reflection／MRT型・位置を検査。所有製品のexport／load、共有開発Cook Cache、SourceMapを提供する。旧Material PackageとDPV schemaは維持。
- `CreateGBufferProducer`／`DrawGBuffer`：default／named MaterialのIR・入力ABI・layoutを照合し、実Device形式・usage・総attachment数・画像予算を検査。Scene／Viewに対応するSurface属性を実VulkanでRasterし、ID・Depthとともにshader-readableで保持。通常Drawの画像readback／CPU画像転送は0。
- `InspectGBuffer`／`ReadGBuffer`／`ReleaseGBufferProducer`：実Image／View・format・logical／native allocation・完了submit・revisionを取得し、保持画像の単一attachment／ROIを必要時だけcopyする。Readは再描画せず、4MiB上限、staging再利用、独立した返却配列を維持する。
- `shader gbuffer build`／`inspect`：layout／Surface／製品、channel→Surface属性→Node、局所SourceMap、制限と具体的拒否を32KiB以内のJSONで返す。実Device検査と実GPU結果はCLIのoffline成功と区別する。

専用Fragmentは既存SurfaceのTexture2D／numeric Uniform／Normal mapを再利用する。LightingRadianceやLight／Cube／Shadowを属性式へ使う要求は原因Node／Source／Resource・Hintを伴って拒否し、未知の照明を削除しない。作者Roughnessを格納し、照明時floorは適用しない。BaseColor／Emissionへ露出・照明・sRGB変換を掛けない。

Raster後のGraph retain節はshader-read layoutへの保持を表す。画面照明Computeを実行したという意味ではない。既存ForwardRendererのDevice／asset／descriptorと固定製品を共有する初回入口であり、旧Forwardの照明・Shadow・UIをG-buffer Drawで実行しない。

## 今回の結果

最終run：[integration-v1](../artifacts/deferred-gbuffer/integration-v1/report.json)。Windows x64／RTX 4070 Laptop GPU／Vulkan 1.4.341。固定Slang 2026.19、locked restore、CoreCLR build／NativeAOT publish成功。GPUとBuildを直列実行した。実行時のSourceは固定し、完了後の説明文書は分けて更新した。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|宣言・source／Cook／実GPU／失敗保持／別PID／回収|57検査成功|57検査成功|
|CLI build／Package inspect／局所Node／宣言inspect／不正layout診断|5ケース成功|5ケース成功|
|標準／別packing／Normal map・Uniform更新の独立参照最大差|5.9604645e-8|5.9604645e-8|
|親Renderer Created／Destroyed／Live／allocation bytes|162／162／0／0|162／162／0／0|
|別PID復元Renderer Created／Destroyed／Live／allocation bytes|137／137／0／0|137／137／0／0|
|Package inspect返信（UTF-8＋LF）|8,509 B|8,513 B|

65×49の2つのrigid Quadを独立矩形参照と比較し、12field、背景clear、Depth、`0xf0000011`を含むexact IDを確認。plane順と全channel順を反転してもfield値が一致した。Normal mapの独立decode／正規化参照、作者Roughness 0.02、Uniform 0.123への更新、Transform変更も確認した。Uniform変更でCook count／native liveが増えず、Cameraのlegacy Light／Ambient／Exposure変更で属性が変わらない。

保持画像の3×2 ROIは同じrevisionの全画像参照と一致した。不正layout／予算／Scene・View接続はGPU更新前に拒否し、旧画像・revision・liveを保持。旧Forward GPU Drawの共存後も保持属性は一致。解放済みhandleは拒否する。

別PIDは保存したG-buffer／Material Package、現在Binding、Normal Texture、layoutを読み、Slangを実行せず同一field bytesを再描画した。Sceneはfixtureから再構築し、共通の固定Engine Shader directoryも引き続き渡している。制作Job／Scene／Simulation全体の所有closureや、固定Engine製品を含む自己完結配布を確認したことにはしない。GPU pixelsは保存しない。

通常Drawのcopy／mapは0。明示Readはbarrier→copy→Fence→mapを行い、元のshader-readable layoutへ戻す。実GPU Validation Layer、1080p、Present、性能／長時間、他GPU／Target、Console／SDK、全旧回帰／clone／CI／正式保存点は今回追加確認しない。

## CLIと日常確認

```powershell
pwsh eng/engine.ps1 shader gbuffer build --graph <Surface IR> --layout <layout.json> --output <new>
pwsh eng/engine.ps1 shader gbuffer inspect --package <package.json>
pwsh eng/engine.ps1 shader gbuffer inspect --package <package.json> --node <Node ID>
pwsh eng/verify-deferred-gbuffer.ps1 -OutputDirectory <new> -ShaderDirectory <fixed shaders>
```

検証scriptは`-Runtime CoreCLR`／`NativeAOT`で絞れる。今回使った固定製品は`.cache/render-cli/shaders-53dbf70a98a0352f/a`。Catalog v9へG-buffer項目を追加していないため、現在の発見入口はこの契約・CLI・公開C#例である。CLI inspectの`deviceQueried=false`／`gpuStatus=unverified-by-cli`を実GPU成功と混同しない。

初回fixtureのMaterial export公開範囲／Texture取得名の誤りによるbuild-v2〜v4失敗ログは保持した。build-v5のCPU成功とGPU Core v1の55検査も保持し、照明値全変更・Material export隔離・旧Forward共存・CLIを追加した最終57検査と区別する。GPUで検出した重大な不具合はない。

`eng/engine.ps1 shader gbuffer inspect`の実入口も12field・8,509 B返信で確認した。最初はNuGet audit endpointに接続できずlocked restoreがNU1900で失敗し、原ログを保持。ローカル確認プロセスの`NuGetAudit=false`で再実行した。依存版／lockと既定audit設定は変更せず、脆弱性監査を完了したとは扱わない。

## 次へ残すもの

1. DF1読者側＋DF2：G-bufferの型付きGPU Sampling／Binding、描画View／frameとの一致、Compute／ColorのLight・Cube・Shadow ABI、Forward色なしの独立HDR producer。公開C#で独自照明を組み、fieldとHDRの独立参照へ接続する。
2. DF3／DF4：方式選択、Post／Present／AO／SSR／Motion／History、制作Job・候補交換、全構成のowned保存、Catalog局所探索、Console／SDK・Resize／Reload／再起動。
3. DF1拡張／DF5：任意Raster state／format／Vertex、Image一般化、compact formatの精度と容量、実1080p性能、制作pilot。標準1080p画像だけで116,121,600 Bなので、既定64MiB予算を黙って増やさない。

この縦切りにより、Surface属性の自由な配置と実GPU出力は制作側APIから行える。照明式・全Pass構成の制作までを完成済みとは扱わない。
