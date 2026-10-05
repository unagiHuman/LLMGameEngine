# 公開G-buffer読者・独立HDR照明の進捗

2026-10-05の継続「次よろしく」。[DF制作lane](llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)のDF1読者側とDF2初回を実装した。[限定契約とゲーム側C#例](../spec/deferred-lighting-v1.md)に従う。Windows単GPU／単Queue／不透明rigid／単View／sample1の範囲で、標準C#の式がG-bufferから独立Linear HDRを作る。DF3／4の通常制作経路まで完成したという報告ではない。

## 公開入口と実行

- `RenderGBufferLightingBuilder`の`Pixel`／`Surface`／`Graph`、typed Uniform、Light／Cube／Shadowを接続し、`Build`または明示recipeの`BuildRadiance`で照明を組む。直接光、IBL、Emission、作者の独自式を合成できる。
- `ShaderGraphBuilder.GBufferSurface`／`CurrentPixel`はSurface属性、Depth、Coverage、exact Identityのlow16／high16、UV、位置とSurface→Eye方向を公開する。packingは作者指定layoutからdecodeする。
- IR14と専用Compute ABIを追加し、Slang Cook／厳密Reflection／有限Cache／所有Packageへ接続した。普通のColor／数値Compute／Fragment入口へ新resourceを渡す要求は具体拒否し、既存ABIを黙って拡張しない。
- Rendererの`CreateGBufferLightingProducer`／`DrawGBufferLighting`／`InspectGBufferLighting`／`ReadGBufferLighting`／`ReleaseGBufferLightingProducer`を追加した。通常DrawはGPU内にHDRを保持し、Readは要求したROIだけのcopy-onlyで4MiB上限・Revision非更新。Shadow Depthの明示Readも提供する。
- 成功G-buffer DrawのCamera／Scene／Frame Uniformを保持する。別producerやForwardが共通Uniform／Mesh cacheを更新した後にも、元のGeometry／Cameraから位置とShadowを作る。`RenderSceneFrame.ToForwardFrameInput`の既存配列隔離を再利用し、同じ配列を二度コピーしない。
- Light／Uniformの現在値更新はCook／descriptor／native Bufferを再作成しない。Cube／Shadow変更は別producer候補を作る。生きた読者のsource解放、別owner／解放済み／未描画source／layout不足／binding不足を拒否する。
- Cube uploadと独立Shadow writeをCompute samplingへ同期する。HDRはGPU専用Storage、診断は再利用staging。Renderer Disposeは照明資源をsource画像より先に回収する。

`Build`は作者のfloat4をそのまま使う。`BuildRadiance`だけが指定されたrecipeとしてEmissionを一度加え、alpha1へ構成する。legacy Cameraのambient／intensity／exposureは暗黙に混ぜない。背景pixelはGraph実行を省きblack／alpha1。covered属性／位置／出力の不正はNaN witnessを保持し、明示Readで拒否する。通常Draw単独をGPU全画素の候補検査と扱わない。

## 確認した主要経路

最終原本は`artifacts/deferred-lighting/integration-v3/run-CoreCLR/report.json`と`run-NativeAOT/report.json`、CLIは同じintegration-v3の`cli-<Runtime>-*.stdout.log`。集計入口は`artifacts/deferred-lighting/integration-v3/report.json`。先行の`direct-v3`と`native-v1`の各139検査・CLI結果も保持し、standalone Shadowの追加前の結果として読む。

|項目|Windows CoreCLR|Windows NativeAOT|
|---|---:|---:|
|CPU宣言／旧Stage拒否・実GPU／保存・失敗保持の検査|141／141|141／141|
|CLI build／Package Inspect／Node／宣言Inspect／不正layout|5ケース成功|5ケース成功|
|親Renderer native Created／Destroyed|359／359|359／359|
|別PID復元Renderer Created／Destroyed|146／146|146／146|
|正常Dispose後live／allocation bytes|0／0|0／0|
|親Renderer peak allocation bytes（65×49 fixture）|4,361,128|4,361,128|

GPUはNVIDIA GeForce RTX 4070 Laptop GPU／Vulkan 1.4.341。Validation Layerは有効化しておらず、その成功認証は含めない。

65×49の全pixelを独立した位置／metallic-roughness GGX／Direct／constant Cube IBL参照と照合した。Direct最大差5.0157405e-7、値変更3.26808e-7、Direct＋IBL＋Emission最大差4.9331624e-7で、事前許容差0.003内。Emissionだけの空Lightは差0。Nearest／3×3 PCF Shadowの独立Depth・可視率・HDR参照は各最大差4.2146848e-8。Shadowは対応赤Lightだけに作用し、別LightとEmissionを保持した。Direct／Light UBOなしの公開ShadowVisibility独自式も独立PCF参照との差0で確認した。

全attachment／channel配置を変更してHDR全f32がexact一致。別CameraのG-bufferと旧Forward描画後にも元CameraのHDRを保持。高uint ID `0xf0000011`のlow16／high16と同pixel Depthを、ゲーム側の公開Native式から正確に出力した。背景は式を通さずblack／alpha1になる。

先行版では独立ShadowVisibilityがLightなしで拒否されるため、matching検査をLightありの場合に維持し、Lightなしordinal−1の明示metadataへ修正した。CPU宣言・実Reflection／GPUの1ケースを追加し、最終版で確認した。

通常G-buffer／HDR Drawの画像readback・CPU画像転送は0。ROI取得はGeometry／lightingのRevisionを進めない。Light数／Uniform変更では再Cook・native Created増加0。binding／layout失敗は旧HDR／Revision／live数を保持。GPUの隠れたゼロ除算は必要時Readで拒否し、別の受理済みHDR producerの全f32を保持した。

別PIDはowned Material／G-buffer／IR14照明製品／layout／現在Light・Cube bindingを読み、Slangを呼ばずHDR全bytes一致で再描画した。**これは全PipelineのDPV closureではない。** fixtureは固定Renderer製品のパスとScene構築を渡しており、Shader製品／bindingの復元を確認した。GPU pixelsは保存しない。Shadow込みの全構成保存／復元はDF4で実装する。

CLI成功返信は32KiB未満で、field→channel／Input Node、SourceMap、ABI／製品SHA／制限を返す。CLI自体はDeviceをqueryせずGPU結果を認証しない。全件Catalog v9への追加はせず、専用の局所取得を使う。

## CLIと通常確認

```powershell
eng/engine.ps1 shader gbuffer-lighting build --graph <IR14.json> --layout <layout.json> --output <new>
eng/engine.ps1 shader gbuffer-lighting inspect --package <package.json>
eng/engine.ps1 shader gbuffer-lighting inspect --package <package.json> --node 0
eng/verify-deferred-lighting.ps1 -OutputDirectory <new> -ShaderDirectory <fixed-shaders> -Runtime Both
```

この変更に関係するCPU／GPU／所有製品／失敗保持／回収を確認した。無関係な全旧回帰、fresh clone、CI、長時間性能を追加していない。

初期BuildのNative型2件・fixture API5件、standalone fixture追加時の変数scope衝突1件（integration-v2）の失敗log、`direct-v1`の空Material libraryというfixture不正、`direct-v2`のreceiver境界pixelを内部参照に含めた失敗は原本保持。空libraryを不要な経路から外し、既存Shadow参照と同じ0.79内部領域で比較した。許容差は変更していない。正常GPU teardownは最終成功runで認証し、失敗runを同じ認証へ数えない。

## 次の実装

**DF3の独立HDR→作者Color Pass／Tone／Bloom／AA／UI／Presentと、DF4の制作Job・owned保存を一つの制作経路へ接続する。** 最初は既存の不透明単Viewのpost経路を再利用し、Forward照明との二重実行を要求しない。G-buffer guideを必要なAO／SSR／Motion／History読者へ接続する際は、同じView／frame／Resetを検査する。

Console／SDK／Resize／Reload／Runner再接続、全Shader・Light／Cube／Shadow・現在値のDPV closure、一般Image read／独立extent／任意Raster state／形式／透明／MSAA／複数View／XR／Clustered、compact packing精度、1080p性能・実Present・長期60FPS、他Target、LLM制作pilotと正式保存点は残る。DF2で得た65×49の数値同値を、その完成証拠へ読み替えない。
