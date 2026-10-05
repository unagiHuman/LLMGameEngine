# 開発ConsoleのMaterial・Post・Pipeline保存統合

2026-10-03。ユーザーの「次の作業にうつって」に従い、[描画拡張](rendering-expansion-progress.md)の次の依存であるConsole／Reload／SDKへのPipeline保存・復元を実装した。[事前範囲](../spec/development-pipeline-v1.md)に対するWindows主要経路確認であり、ロードマップ1〜8全体や正式保存点の受入ではない。

## 使える機能

|領域|実装と境界|
|---|---|
|保存されたPipeline|設定、検証済みMaterialのVertex／Fragment／Shadow／HDR製品、任意のPost、固定UI／effect製品をDPV1へ所有。Cook元のファイルを実行時依存にしない|
|Console／SDKのVisual|既存8assetのschema1を維持。任意の9番目 `render-pipeline/render-pipeline` をVisualHash・RenderEpoch・asset journalへ追加。SampleとSDK v2テンプレートへ同じ実装を接続|
|効果とTexture|HDR、Bloom、露出／彩度／contrast、FXAA、Cook済みMaterial／Post、Texture v2 linear、Mesh交換をConsoleで利用できる|
|完全診断|同じGPU描画のfinal Color、native Depth／ObjectId／Shadow。設定、Package／payload hash、実Passの出所をFrameへ記録|
|Preview|ColorのみGPU readback。Pause／Capture／選択／Sourceで完全FrameとSnapshotへ戻す|
|復元|完全SnapshotにPipelineの実payloadを保持。同Buildの別RunnerでRendererを再構築し、Stateと全planeを再現。原payloadファイルを一時退避した状態でも復元を確認|
|候補の採用|候補Rendererの完全Capture・有限値・返信予算を確認後にState／Frameと一緒に交換。失敗・古いepoch・不正payloadでは旧ペアを保持し、候補資源を回収|

Console用の内部描画と出力は同じ寸法、各辺16〜256。Renderer単独APIの独立extent／16〜512とは別の契約である。DPV1は512KiBまで。既存のasset 1MiB、Snapshot／要求／返信4MiBを維持した。

Shadowは同描画の完全float32 bytesを `renderer-evidence/shadow-depth/<sha256>.f32` へ保存し、Frameにはhash・extent・bytes・参照を出す。Snapshotはこの診断ファイルに依存せず、復元先で再生成する。新Pipeline中の旧fragment単独Reloadは拒否し、Material製品一式を交換する。敵対的GPUコードのsandboxではなく、開発者がCookしたShaderの実行経路である。

通常Data／advance／methodのCaptureには、実際のCapabilities・Transactions・CodeUpdate・Timingをprocess内Contextで渡し、compact／通常の両返信を4MiB−64KiB以内で事前計測する。Context追加項目はSnapshot／wireへ保存しない。Dataの予算拒否後も同Serverで継続できる。既にlive methodを書き換えた場合は従来の不可逆更新のエラー方針を維持する。既存の巨大なcompile失敗診断を含む全エラー経路の上限保証まで一般化していない。

## CLIと公開API

Cook済みのMaterial／Postをまとめてから、通常のプロジェクトオープンへ渡す。Postは省略できる。出力先は毎回新しいディレクトリを指定する。

```powershell
# Material/PostのCookは shader material build / shader build を使用する
pwsh -File eng/engine.ps1 render pipeline build --material artifacts/my-material/package.json --post artifacts/my-post/package.json --width 192 --height 128 --exposure 1.2 --bloom true --fxaa true --output artifacts/my-pipeline
pwsh -File eng/engine.ps1 render pipeline verify --payload artifacts/my-pipeline/pipeline.dpv1 --output artifacts/my-pipeline-checks
pwsh -File eng/engine.ps1 project open --path src/Samples.GravityGate/Samples.GravityGate.csproj --pipeline artifacts/my-pipeline/pipeline.dpv1
```

詳細設定は `--settings <RenderPipelineSettingsのJSON>` で指定できる。上記のwidth／height／exposure／bloom／fxaa引数とは併用できない。未知・重複JSON memberを拒否する。frontendは固定compiler／固定UI・effectの準備を行い、標準出力をJSON、準備情報を標準エラーへ分ける。`project open` はDPV1の存在／長さ／magicを起動前に調べ、全closureの検証とGPU採用はConsole側で行う。

公開境界は [DevelopmentPipelinePackage](../src/Engine.Rendering.Vulkan/DevelopmentPipelinePackage.cs) の `Create`／`Load`／`CreateRenderer`、[RenderPipeline](../src/Engine.Rendering.Vulkan/RenderPipeline.cs) の `CapturePipelineDevelopment`／`CapturePipelineDevelopmentPreview`。直接操作する場合も既存のasset candidateと期待RenderEpochを使用する。一般EditorのPipeline専用UI、任意Stage編集、Undoの全資産対応を今回完成扱いにしない。

## 確認結果

最終 [integration-v2](../artifacts/development-pipeline/integration-v2/report.json) は90 script検査／40 command成功。Windows x64／RTX 4070 Laptop GPUで次を確認した。

|経路|結果|
|---|---|
|Package CPU CoreCLR／NativeAOT|各16検査。版／長さ／順序／closure／hash／所有コピーの境界|
|Sample CPU CoreCLR／NativeAOT|各18検査。旧Texture／Snapshot互換に加え、実Serverの有効な256件Unicode Data結果をCapture Contextへ渡す、予算拒否時の旧State／Frame保持、同Server再適用|
|Sample CoreCLR 実GPU|31検査、7 Renderer回収|
|Sample NativeAOT 実GPU|29検査、6 Renderer回収|
|SDK v2生成ゲーム CoreCLR 実GPU|29検査、6 Renderer回収|

実GPU3経路の計19 Rendererはlive0／allocation0、deviceWaitIdle成功、deviceDestroyedを確認。候補追加、settings変更、linear Texture／Mesh交換、7Tick Preview→完全Capture、別PID復元と9Tick続行、選択／Source、古いepoch／不正候補／旧fragment拒否を含む。CoreCLRでは実Cook済みPostがNaNを出す候補も拒否し、旧ペア保持と候補Disposeを確認した。Previewの1plane／完全診断の4plane readback、全Snapshot／返信の4MiB以内を確認。Sample CoreCLRの保存Snapshotは634,951 bytes。CPU mock pixelsを実GPU証拠とは扱わない。

直接Package／Rendererの [CoreCLR](../artifacts/development-pipeline/package-gpu-v1/report.json) と [NativeAOT](../artifacts/development-pipeline/package-gpu-native-v1/report.json) は各16 CPU＋13 GPU検査成功。同描画診断、通常出力とPreviewのColor一致、native Depth／ID／Shadow、Graph barrier、資源回収を確認した。

実frontendの [cli-v2](../artifacts/development-pipeline/cli-v2/report.json) では全settingsのbuild／verify、不正headerの起動前拒否、CoreCLR Sampleの通常可視 `project open --pipeline` とCLI終了後の存続まで成功した。唯一の失敗判定は `Process.MainWindowHandle` がIMEの `UAC Input Indicator` を選び、終了要求がConsoleへ届かなかった検証側の問題。実PIDの `LlmGameDevelopment-*` 窓へWM_CLOSEを送ると正常終了した。[追跡確認](../artifacts/development-pipeline/cli-close-v3/report.json) に実Console `closed`、launcher終了コード0、Renderer live0／allocation0を保存した。起動・描画成功の再測定や失敗reportの上書きは行っていない。

初期 [integration-v1](../artifacts/development-pipeline/integration-v1/report.json) は実返信Contextを追加する前の結果として保持。読み取りレビューで256件の有効なUnicode結果が固定余裕64KiBを超え得ることを検出し、実envelopeを計測する修正版をintegration-v2で確認した。Cookが成功するNaN候補の [direct GPU失敗](../artifacts/development-pipeline/nonfinite-gpu-v1.result.json) は期待する有限値拒否であり、成功runへ置換しない。途中のprobe Buildのusing不足は修正後に再Buildした。

NuGet監査endpointは未取得。test processでは `NuGetAudit=false` とし、依存lockを変更せずlocked restoreした。脆弱性監査を確認済みにせず、frontendの既定監査を恒常的に無効化していない。未commitの共有working treeに対する今回の証拠であり、HEADだけで本実装を再現できる保存点を宣言しない。

日常の変更範囲確認:

```powershell
pwsh -File eng/verify-development-pipeline.ps1 -OutputDirectory artifacts/development-pipeline/run-<new> -Gpu -SdkV2
```

## 次の依存と未確認範囲

次は内部／出力／診断extentを分けたView契約と選択座標の対応。その上でNeural／HistoryのConsole保存へ進み、照明データ・環境IBL／GI／反射／depth整合Fogへ拡張する。今回のPipelineは同一extentから始めることで、別サイズColorに誤ったIDを結び付けることを避けた。

NeuralのConsole統合、異なるextent、Temporal History／Motion／TAA、複数View、GPU Present、frame in flight、描画Thread、性能／安定60FPS、長時間、SDK v2 NativeAOTでの本Pipeline、他GPU／ARM64／Android／Quest／iOS／Metalは今回未確認。全旧回帰／fresh clone／hosted CI／正式保存点を追加条件として繰り返していない。float描画結果を固定Simulationへ戻さない。
