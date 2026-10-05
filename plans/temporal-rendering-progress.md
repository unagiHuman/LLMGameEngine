# 公開Motion・数値History・TAA — 実装進捗

2026-10-04の「次よろしく」。[標準C#制作ロードマップ](llm-rendering-authoring-roadmap.md)のS3のMotion / jitter / 前frame状態 / 再投影とS5のTAA初回を追加した。[限定契約・制作例](../spec/temporal-rendering-v1.md)を参照する。Windowsの限定実装と主要経路確認であり、UE相当の時間方向描画全体の完成ではない。

現在の実装は、Depth / exact ObjectIdとrigid pose / Cameraの所有tableから公開Motion Samplingを生成し、色と数値DepthのHistoryを公開TAA式へつなぐ。作者がPassの順序、History Store、jitterとweightを構成する。旧raster ABI・旧色History・旧View / Shader / Planを維持する。

## 実装した公開契約

- `RenderForwardOutputs.Motion`、`RenderShaderBuilder.Motion`、`RenderMotionShader.Sample`でprevious UV / predicted device Depth / validityをColor / 数値Computeへ接続する。R32_UINT ObjectIdと所有tableの整数lookupを使い、浮動小数のID変換を避ける。
- `CameraJitter.Halton8 / ApplyPixels`、世代付きObject identity、完了frameのCamera / pose、`InspectRenderMotion / ResetTemporalHistory`を追加。cut / Run・Epoch変更 / Tick後退 / projection mode変更は色・数値Historyと共通Reset。保持Preview→full診断はHistoryとposeを進めない。
- `NumericHistory / StoreHistory(RenderStorageBuffer)`と数値History Samplingを追加。旧`History(None)`は拒否を維持する。新IRはschema10、Motionまたは数値Historyを含むPlanはschema8で、現在値・製品を所有DPV3へ保存する。GPU pixels / 前poseは保存せず、復元はcold開始。
- `TemporalAntiAliasing.Resolve / DepthRecord`は公開型付き式。前Color・Depthを同じNearest donorで読み、Depthの一致を検査し、現在3×3近傍のRGBへclampして重み合成する。現在alphaを保持し、weightは0〜0.95、device Depth thresholdは0より大きく1未満。無効値はGPU候補検査で拒否する。

## 確認結果

Windows x64 / NVIDIA GeForce RTX 4070 Laptop GPU / Vulkan 1.4.341。CoreCLRは[新機能run-v2](../artifacts/temporal-rendering/run-v2/report.json)と[制作回帰](../artifacts/temporal-rendering/regression-core-v1/report.json)、NativeAOTは[統合run](../artifacts/temporal-rendering/integration-native-v1/report.json)。[全体集計](../artifacts/temporal-rendering/summary-v1/report.json)は既存raw結果からのderived資料である。

|確認|CoreCLR|NativeAOT|
|---|---:|---:|
|新機能CPU / 実GPU検査|50成功|50成功|
|関連制作API / 実GPU回帰|128成功|128成功|
|新機能正常Renderer / 別PID復元 / 関連回帰|6 / 1 / 7|6 / 1 / 7|
|全正常Rendererのlive / allocationBytes|0 / 0|0 / 0|

Perspectiveでのjitter・Camera移動・回転 / 移動物体について、実Depth / ObjectIdから独立に計算したMotionとの最大差は両Runtimeとも`1.7881393E-07`。固定float許容差0.003は変更していない。独立nearest donor / Depth / clamp / weight参照とのTAA出力差は3fixtureとも0。高bit ObjectId `0xf1234567`とNaNのfloat bit patternに相当する`0xfffffffe`を整数のまま保持し、遮蔽の変化・世代変更・cut / 巻戻Reset、無効CameraがReset前に旧Historyを保持することを確認した。

History付きとMotion-onlyの保持Preview→fullは同じ完成frameを使う。公開Inspect配列の変更は内部へ伝わらない。通常Drawは画像readback / copyが0で、新規native資源も0。無効weight候補は`COLOR_PASS_NONFINITE_RESULT`で拒否し、旧Revision / warm色・Depth History / 前Cameraを保持した。有効weightの変更はCook / native新規作成なし。

現在weight 0.7を保存したDPV3は両Runtimeとも121,500 bytes。authoring foldersや元C#なしのowned Rendererと別PIDでcold描画が一致し、色 / Depth / poseのwarm cacheをcheckpointとして扱っていない。API Catalog v4は17契約・32,375 UTF-8 bytesで既定32KiB予算内。`pipeline.history`にMotion / NumericHistory / TAAと例の参照を追加した。

GPU validation layerは有効化しておらず、上記は数値・状態・所有・回収の実GPU確認である。短い64×48 fixtureから広範囲の動画画質、ghosting抑制、1080p性能や安定60FPSを認証しない。

## 初回失敗と日常確認

初回BuildはMotion helperのNative callへ`ShaderExpr`を直接渡したCS1503で失敗し、正規の`ShaderValue.From`へ修正した。初回[run-v1](../artifacts/temporal-rendering/run-v1/report.json)は失敗候補の検査がdevelopment captureの診断Codeを期待していたため失敗。候補交換の既存Code `COLOR_PASS_NONFINITE_RESULT`へ期待値を直し、旧状態の全比較は維持した。失敗原本は保持する。

通常確認は`eng/verify-temporal.ps1 -OutputDirectory <new> -Gpu`。両Runtimeを逐次Build / GPU実行し、関連制作APIと別PID復元 / 回収も確認する。今回CoreCLRの成功GPU再実行は増やさず、NativeAOTだけこのscriptを使い、CoreCLRの関連回帰を同じ完成Sourceで別実行した。共有objのBuild / GPUは排他、追加の全旧回帰 / clone / CI / 正式保存点は行っていない。

次の依存は、Motionに基づくAO / SSRの時間方向改善、Hi-Z / refinement / denoise、必要なmask / donor識別やTemporal品質である。TAAU / TSR、一般skin / deformer / 透明 / 複数View、Console / SDK / 1080p、他Target / 長期60 / 全保存点 / LLM制作成功率は本実装の完成範囲に含めない。
