# 別セッションの採用版統合とWindows海デモ

2026-10-15。ユーザーの指定により、「エンジンのビルド高速化を検討」の採用済み変更を本checkoutへ統合し、今の泡を維持したCoreCLR／Vulkan製品を再Buildする。

## 採用境界と保持対象

donorは別Git checkoutの `artifacts/webgpu-generic-local/source`、branch `codex/webgpu-ocean-local-20261011`。活動中のSourceを無条件にコピーせず、最新採用 `WebGpuReceiptLatency-v1/CandidateSdk-v3` のsource-manifestとSHA、Cook／Source／Toolの採用snapshot、committed `540f1fb` を照合して取り込んだ。Chrome／DawnのLOD packet候補は不採用・復元済みであり、候補のC／WASMを採用版へ混ぜない。

現在の泡は[旧v8保存点](../artifacts/tidal-foam-porosity-20261015/candidate-v8/receipt.json)の32入力を維持。Source SHA `d4acd76fa5b19253ff3d8bee8db73ac494e365fe0b92400953722a573118819a`、作者C#・manifest・共通Labの入力を変更していない。[入力の原本](../artifacts/engine-adopted-integration-20261015/foam-inputs.json)と、[最終候補](../artifacts/engine-adopted-integration-20261015/candidate-engine-v2/receipt.json)を保存した。泡の既知の画質未受理も継承する。

## 統合した内容

- 共通C#のMesh内容hash、法線生成の私有scratch／Topology検査、描画準備の診断・検査証明、明示inline Jobsを取り込んだ。通常worker ctorと既存検査・失敗処理を維持する。
- WebGPUのCook／Source／Tool、Browser Host、Geometry LOD／History・Motion／検査／queue結果待ちの採用実装、SDKとCLI入口を統合した。WindowsでBrowser専用の近似を暗黙に有効化しない。
- rootのMasked／Identity、前成功GPU Geometry、Premultiplied Layer、LayeredRows、Shader部品・診断とCook再利用を保持して衝突を解消した。rootのstorage guardとFreeCamera入口を保持し、物理／肉sampleの別作業は取り込まない。
- Liveの公開契約を `Engine.Rendering.Live.Contracts` へ分離。root独自のCompilationResult／ModuleLoadTimingはHost assembly側へそのまま移し、collectible candidate／CoreCLR compilerをBrowserの共有契約へ持ち込まない。Moduleの既存interfaceと数値更新契約を維持する。
- Browserの明示scoped water-colourとrootのeagerな独立donor coverageを同時指定する組合せは、`WATER_SCOPED_DONOR_COVERAGE_UNSUPPORTED` で具体的に拒否する。Windowsの通常経路には影響せず、callbackを黙って省略しない。

原本・3way・変更SHAは[共通Rendering](../artifacts/engine-adopted-integration-20261015/core-agent/published-manifest.json)、[Vulkan／Browser runtime](../artifacts/engine-adopted-integration-20261015/runtime-applied.json)、[CLI／SDK／tool](../artifacts/engine-adopted-integration-20261015/eng-agent/changed-manifest.json)、[Core inline](../artifacts/engine-adopted-integration-20261015/core-inline-integration.json)へ分けて保存。rootの新しい泡APIを古いdonor本文で置き換えない。branch切替／reset／commit／pushは行っていない。

## 実Buildと製品

[最終runtime receipt](../artifacts/engine-adopted-integration-20261015/build-v6/runtime-receipt.json)は本rootの実Sourceから、Core／Rendering／Vulkan／Live.Contracts／Live／GraphicsShowcase.Liveの6project閉包をRelease・CoreCLR・win-x64でCompileした。SDK全体・物理・全suiteはBuildしていない。最終Buildは46.80秒、警告0／error0。新Contracts依存によりruntimeは旧23から26fileとなり、15file変更／11file同byte。新しい[products26](../artifacts/engine-adopted-integration-20261015/build-v6/products26/Engine.GraphicsShowcase.Live.dll)へ固定し、過去の製品は変更していない。

初回の既存Core lockとRID／AOT依存の不整合は `build-v1/restore.log` に保存。既存helperと同じprivate-offline経路を使い、固定SDK／手元のpackageで復元し、repositoryのlockは更新していない。`build-v2`のscoped refraction引数、`build-v4`の契約型からHost Candidateへの参照不足、`tool-build-v1`のinline依存不足は途中失敗として保持。修正後のSourceと各Build入力SHAを記録し、失敗を成功数へ含めない。中間成功v3／v5は最終製品として使わない。

採用CLIのSource／Tool（Cook依存含む）も本rootでCoreCLR Build成功、警告0／error0。[別Build記録](../artifacts/engine-adopted-integration-20261015/tool-build-v2/build-receipt.json)。Browser WASM再Compile／Browser GPU受入は今回行っていない。

## 確認範囲

- 新Rendering DLL参照のMesh hash34条件／64 raw sample、Normal generator33条件／128乱数sampleがpassed。原本は `core-agent/HashCpu-final`／`NormalCpu-final`。最終runtimeのRendering DLLはこの検査製品と同SHAである。
- Node構文32、SDK XML／PowerShell、pure CPU FramePreparation54／Topology runtime38がpassed。60project／109 ProjectReferenceに欠落0。[静的集約](../artifacts/engine-adopted-integration-20261015/eng-agent/integration-static-result.json)。mock検査を実Browser GPU成功とは扱わない。
- 最終製品の近景375frameは旧v8と全PNG byte一致、最終atlas／tile4も同byte。[近景比較](../artifacts/engine-adopted-integration-20261015/comparison-near-v2/comparison.json)。Source／実Camera／照明／clock .04／全5Historyとruntime26を照合した。

遠景375frameも全PNG byte一致、最終atlas／tile4も一致した。[遠景比較](../artifacts/engine-adopted-integration-20261015/comparison-far-v2/comparison.json)。近遠の計750画像は旧版から変更がなく、描画手法や質を変えずに統合できた有限runの証拠である。[実行・回収集約](../artifacts/engine-adopted-integration-20261015/final-run-summary-v2.json)はpassed、5History各376completed、通常表示画像転送0、終了2runのproducer／consumer／共有slot／handleを回収した。

[新DLLによる近景15秒GIF](../artifacts/engine-adopted-integration-20261015/near-engine-v2/motion-review/wave-continuous.gif)／[遠景15秒GIF](../artifacts/engine-adopted-integration-20261015/far-engine-v2/motion-review/wave-continuous.gif)。1920×1080の実PNG全frameから640×360へ縮小・符号化し、時間補間なし。作者clock .04秒の25Hz再生は実測FPSではない。

旧v8の広い灰白面・白V筋・青い角壁・孤立孔網／薄片は未解決。今回の目的は採用エンジンの統合・反映と既存泡の保持であり、泡の新画質改善やWindowsのGPU高速化／安定60FPSを主張しない。Browser GPUやWASMの再受入も別工程である。

## 海デモの起動先

`demo-engine-v2-window` をScene camera・wall clock・FreeCameraありで起動する。WASDで移動、右マウスを押しながら視点操作、SpaceでPause、Fで作者Cameraへ戻す。実行中の資源は所有中で、終了2runの回収とは区別する。再起動時は旧windowを通常終了し、新しいrun名を指定する。

```powershell
& artifacts/engine-adopted-integration-20261015/run.ps1 -Name demo-engine-v2-next -Stage candidate-engine-v2 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep 0
```

このtaskのhelperは26製品receiptを検査する。旧porosity taskの23製品helperは過去の検証記録として保持し、新エンジン起動に流用しない。次の泡制作ではこの最終runtimeを基準にし、古いDLLへ暗黙に戻さない。

実際に `demo-engine-v2-window` を起動し、running・表示window可視・973 Present／973 GPU completed、FreeCamera有効、failureなしをCapture要求後の実reportで確認した。wall clockで動く操作用windowは起動を維持する。[観察原本](../artifacts/engine-adopted-integration-20261015/demo-engine-v2-window-observation.json)と[次工程用保存点](../artifacts/engine-adopted-integration-20261015/latest-checkpoint.json)を記録。表示中の資源は所有中であり、閉鎖済み近遠2runの全回収と混同しない。
