# 公開Scene・色Pass構築APIの進捗

2026-10-04。ユーザー依頼「Three.jsのようにLLMが描画全体を自由に組み立てられる」をAGENTSの描画基本ルールと長期設計へ追記し、最初の実行可能な基礎APIを追加した。[契約・使い方](../spec/render-composition-v1.md)。既存の共有未commit編集を保持。通常開発の主要経路確認であり、正式保存点ではない。

## 実装済み

- `RenderSceneBuilder`で名前付きMesh/Texture/opaque Material/Camera/Directional Light/Instance/UIを構築。登録順によらない参照解決、所有Frame、Transform/Camera更新、コピーされた既存ForwardFrameInputへの出力。
- `ColorPipelineBuilder`でScene HDRから最大16個の色Passを分岐・合成。builtin Bloom/Tone/FXAAを接続し、明示した最終sRGBをScale/UI/出力へ送る。Planからdescriptor/native Pipeline/dispatch/Graph access/barrier/provenance/timingへ実接続する。
- `ColorShaderAuthoring`と別`engine-color-64-v1` ABI。現在pixelの2つのColor、device depth、uv、自由な名前のfloat/vector UniformをIRで宣言する。既存Post ABIは保持し、旧Tone専用口/DPV1は新ABIを拒否。
- `ForwardRenderer.SetColorUniforms`でCookやnative資源追加なしの値更新。不正更新は旧値保持。Plan/Renderer Inspectは所有コピーを返す。
- `ColorPipelineJson.Load/Write`で制作の接続/Package参照/初期Uniformを保存・読込。`shader color build/inspect`と`render capture/show --color-plan`。既存Frame InspectでPass本人のShader hashとproducer/barrierを調べられる。Capabilitiesに新入口を追加し、古い`present.swapchain=unimplemented`をWindows限定実装へ更新した。

## 主要確認と証拠

最終確認は `artifacts/render-composition/verify-v1/report.json`。`eng/verify-render-composition.ps1 -OutputDirectory artifacts/render-composition/verify-v1 -Gpu -ShaderDirectory artifacts/gpu-game-view/integration-v7/shaders/a`。

|Target/経路|結果|
|---|---|
|Windows CoreCLR|120検査、実GPU成功、7 Renderer teardown live/allocation 0|
|Windows NativeAOT|120検査、実GPU成功、7 Renderer teardown live/allocation 0|
|GPU|RTX 4070 Laptop、Vulkan 1.4.341、既存固定ShaderのSPIR-V 1.3。Validation Layerは未有効|
|既定Pipeline|HDR/Bloom/FXAA/独立extentを既存CPU参照と比較、repeat/返却Graph隔離/UI/正常回収|
|公開APIだけの制作|名前付きtextured QuadとCamera/Light/Object ID。2色の分岐→mix→Depth色合成→Tone。GPU HDR/Depthから別CPU式で全float4を比較、abs 0.003/byte差2を維持|
|更新・失敗|Uniform変更でnative Created増加0、画像変化、不正値保持、候補NaN拒否・旧表示保持、Revision競合、成功交換・旧資源回収|
|診断/境界|実Depth barrierのCompute stage/ShaderRead mask、PassごとのCook binary hash、所有コピー、予約ID/類似ID namespace、Uniform tensorの不正export拒否|
|CLI|engine CLIのcolor Node Inspect、Plan読込と実Capture成功。Capture原本は`artifacts/render-composition/cli-capture-v1/report.json`。保存Frame→user-merge→mix Packageの局所Inspect成功|

CoreCLR/NativeAOTの全GPU資源回収は正常Disposeによる14 Rendererで確認。画像は実GPU生成で、性能認証やモニターscanoutの再測定ではない。

## 修正した失敗・レビュー事項

初回 `artifacts/render-composition/gpu-core-v1/report.json` は `PIPELINE_TENSOR_ID` で失敗し保持した。新Planの完全診断が旧固定`tone`名を参照したため、Planの全出力の有限性確認へ修正した。修正後CoreCLR `gpu-core-v2` と、最終両Runtime `verify-v1` は成功。

読み取りレビューでDepth barrierのStage fallback、Uniform/Color resource ID衝突、`scene`予約名のJSON不整合、Uniform bufferのtransfer usage不足を指摘された。Compute stage mapping、別resource namespace、予約ID拒否、Uniform tensor export拒否へ修正し、関係するCPU/実GPU経路を最終runへ追加した。Uniformの値は公開Inspectから得る。

## 次の基礎と未確認範囲

今回の自由度は**色Passと現Forward ProfileのScene**。一般Resource/Texture sampling、Normal/Motion/History、任意extent/subresource/format、一般Compute/Native module、複数Queue、全Material Closure/複数Lightは後続。Depth色合成をGI/SSR/Volume Fogの完成としない。

次はTexture/Depth/Normal等の型付きsamplingとbindingをShader IRへ一般化し、次に任意Pass/Resourceの公開実行契約へ広げる。そのPlan全体を所有する新保存形式でConsole/Reload/SDKの通常制作へ統合する。DPV1は現仕様の単Postを維持し、新Planの保存・別Runner再接続を認証しない。

今回の新Planは直接API/CLIで確認した。既存Console GPU共有/1080p/60FPS経路の再測定、新PlanのGPU共有実Present、SDK生成ゲーム/Console本体AOT、新Plan＋Neural、他GPU/他Target、全旧回帰/Clone/CI/正式保存点は追加認証していない。既存Windows 1080p GPU表示と約64FPSの証拠は[先行の進捗](pipeline-memory-progress.md)に保持する。

日常確認は `eng/verify-render-composition.ps1 -OutputDirectory <new> [-Gpu] [-ShaderDirectory <fixed>] [-Runtime CoreCLR|NativeAOT|Both]`。通常は変更に対応するRuntimeを選び、無関係な保存監査を増やさない。
