# Console／SDKの静的Probe Asset Reload

2026-10-06。「つぎよろ」の対象。[独立SPB1の保存・再Bake](static-probe-asset-progress.md)の次工程として、保存Probeを作者の描画Package、実Console、生成SDKへ接続する。[公開契約・C#例](../spec/development-probe-pipeline-v1.md)を参照する。

## 実装

- 公開`StaticProbePipelineAsset`が、owned DPV、1〜2 SPB1、Material default／Deferred lightingの明示Cube BindingをTPB1へ保存する。同じ位置・範囲・shapeでの`WithProbe`はCookやGPUを使わず、指定Cubeだけを置換する。
- Consoleの既存Visual slotに`render-pipeline` EncodingVersion2として接続する。旧DPVのEncodingVersion1、Asset数8／9、Snapshot／wire上限を維持する。TPB全体512KiB、内DPV512KiB、独立SPB1の1MiBは別の容量制約である。
- 通常Consoleの`Apply Probe`ボタンでSPB1を明示再読込する。同じProbeはAPI境界で元Archiveを返し、別圧縮の有効DPVでも全保存bytesを保持する。壊れたfileを修正して同じ操作から再試行できる。
- 候補受理は既存のAsset transaction、GPU検査、wire予算検査へ接続する。成功時にRenderEpochを進め、GPU共有表示を再接続する。失敗時には旧Snapshot／frame／warm History／共有接続を保持する。
- 完全SnapshotがTPB／SPB全bytes、recipe、Capture・Shadow出所を所有する。別PID復元とRunner再起動に元Probe fileやShader compilerを要求しない。GPU Historyは新Rendererでcoldから再開する。
- InspectでTPB全体hash、内DPVhash、SPB／CubeとBindingを区別する。保存物を表示しただけでCapture Sourceの最新性を認証せず、`SourceCurrentVerified=false`を示す。

## 確認の範囲

Build済みPipelineProbeのMaterial default／Deferred経路、実Bake／RebakeからのSPB更新と旧版保持を確認する。Consoleは小型Deferred＋Historyの同じowned入力を使い、Sample CoreCLR／NativeAOTと生成SDK2 CoreCLRを対象とする。Console frontendはCoreCLRである。

APIの最終確認はWindows CoreCLR／NativeAOT各154項目がpassed。各12 RendererでCreated=Destroyed=1,435、live／allocation0を確認した。Material defaultとDeferredで実Probe radianceの交換がColorを変え、旧版のwarm Historyを保持する。Pass／Resource／Target宣言と全Shader製品を保持し、DeferredのComposition Identityは新しいCube依存を反映して変わる。

Catalogはv19／21契約、全UTF8 32,673bytes・個別8KiB未満。全体32KiBの上限を維持する。実生成された限定6ファイル（16×16の元／更新RGBA4、Capture Cube2）のRuntime間全bytes一致も確認した。この同値を一般Scene・独立Bake品質の認証へ広げない。

Console統合は`integration-v1`でSample CoreCLR／NativeAOT、生成SDK2 CoreCLRが各24項目passed、helper138項目もpassed。各5 Runner接続・12 Renderer、実GPU producer／consumer各4接続を確認した。3構成合計36 RendererはCreated=Destroyed=6,555、12 consumerは267／267で、live／allocation0、共有NT／process handle正常回収を確認した。

同じ保存SPBの再読込は通信・再接続なしのno-op、実file更新は同Simulation／CodeEpoch／SimEpochのままRenderEpochを進めてColorを変更する。破損fileは旧frame／warm History／共有接続を保持し、修復後にretryできる。完全SnapshotのTPB／SPB全bytes・recipe・provenance、別PID2個のcold復元、exact Restart後のcold同順序出力一致と実1080p Presentを確認した。通常画像readback／CPU転送0であり、必要時診断の取得とは分ける。

実行ログ・失敗原本は`artifacts/probe-pipeline-development`へ保存する。初回API単体ビルドのローカル変数名衝突、Catalog32KiB超過、fixtureのCube方向属性漏れ、更新Cubeを含むComposition Identityを不変とした期待誤り、診断変数名衝突を修正した。失敗report／build logは保持し、productionの型検査・容量上限を緩めていない。fixtureの最終Coreビルドは依存製品を再利用し、Vulkan／Rendering DLLが成功済みv3と同hashであることを確認した。

最終API原本は`api-core-v5`／`api-native-v1`、製品は`products/core-v5`／`products/native-v1`、Console製品は`products/console-core-v1`。集計は[acceptance-v1.json](../artifacts/probe-pipeline-development/acceptance-v1.json)。変更16 sourceは固定後の最終照合で変更0。製品・fixed Shader・reportのhashを含む限定した事後receiptであり、全依存の独立snapshotではない。既存描画・物理・学習工程の変更を保持し、Commit／branch変更、Clone／ZIP／正式保存点は行っていない。

全旧suite、一般GI品質、長期60FPSや他Targetの認証へ広げない。

公開CLIの`project open --pipeline <TPB1> --probe-file <SPB1> --gpu-game-view`も生成SDK2で起動・通常終了を確認した。CoreCLR CLIビルド0警告／0エラー、実1920×1080の1 Present、通常画像転送0、producer188／188・consumer22／22、live／allocation0、共有handle回収とConsole OS exit0を確認した。記録は`public-cli-v2`とその`open.stdout.json`が指す実sessionにある。最初の`public-cli-v1`はNuGet監査用ネットワークへ到達できず準備failedで、既存のoffline確認設定`NuGetAudit=false`を引き継いで再実行した。初回の終了補助はUAC Input Indicator窓を選択したため未完了となり、PID・title・classを照合したConsole本体へ通常Closeを送り直した。両記録を保持する。

## 再現

API／GPU fixture生成はBuild済み製品から行う。GPU実行中にBuildや他GPU suiteを重ねない。

```powershell
./.tools/dotnet/dotnet.exe <PipelineProbe.dll> static-probe-pipeline-probe `
  --engine-root . --shaders artifacts/render-resources/shaders-v1/a `
  --output artifacts/probe-pipeline-development/<new-api> --gpu

./eng/verify-development-probe-pipeline.ps1 `
  -OutputDirectory artifacts/probe-pipeline-development/<new-integration> `
  -Pipeline <api-output>/baseline.tpb -UpdatedPipeline <api-output>/updated.tpb `
  -BaselineProbeFile <api-output>/baseline.spb -ProbeFile <api-output>/updated.spb `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a `
  -DevelopmentShaderDirectory artifacts/development-pipeline/integration-v2/development-shaders/a `
  -Runtime Both -SdkV2
```

通常の公開操作は次の入口を使う。`ProbeFile`はTPB1の`Pipeline`と`GpuGameView`を必要とし、起動後に`Apply Probe`で読み込む。

```powershell
./eng/open-development.ps1 -Runtime CoreCLR `
  -Pipeline <authored-pipeline.tpb> -ProbeFile <saved-probe.spb> -GpuGameView
```

Project CLIにも`project open --pipeline <pipeline.tpb> --probe-file <probe.spb> --gpu-game-view`を渡せる。位置／影響範囲／parallax／Cube shapeの変更は公開C#の宣言から再Buildして新Archiveを作る。

## 次の工程

Probe配置、複数donor、visibility／parallaxを実Sceneで評価し、品質とBake／更新budgetを公開制作側で選べるようにする。動的GI／多bounce／streamingは後続である。

自動file watcher／自動Bake、GPU History checkpoint、Consoleでの配置編集、1080p再Bake性能・長期安定60、一般GI品質、LLM制作pilot／DF5、他GPU・Target、全旧回帰／CI／正式保存点は別受入として残す。
