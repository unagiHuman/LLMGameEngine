# Probe更新の停止時間削減

最新後続: [遅延分解・Console共有表示](development-probe-background-progress.md)。以下のConsole未接続と通常Draw未分解は本工程時点の履歴として読む。

2026-10-06。ユーザーの「次はこの停止時間の削減です」に対応。前工程のSetup／面Capture／同期候補反映の停止を対象に、[公開背景API](../spec/dynamic-probe-hitch-v1.md)を追加した。

## 変更と確認

私有Capture・積分・Asset確定を一つのworkerで実行し、TPB保存・受理値rebase・GPU候補初期化・全有限性検査も背景準備へ移した。描画側はSource／Revisionを再検査し、検証済みidle候補を採用する。旧Rendererの破棄はworkerへ戻す。process内一つの背景laneと内部の一回用owner ticketで、同じRendererの同時操作を防ぐ。

対象BuildとWindows CoreCLRの同Scene比較を完了した。原本は`artifacts/dynamic-probe-hitch/`。最終製品`products/core-v3`、CPU`api-core-v3.json`、GPU`gpu-core-v3/report.json`／`summary.json`、集計`gpu-core-v3/metrics.json`。Buildは0警告／0エラー、CPU50／GPU75検査passed。24 owner観測のCreated=Destroyed=3,581、live0／allocation0。Catalog v37／21契約／32,730 UTF8 bytes、Shader IR・Plan15・SPB1／SPV1／TPB2と既存容量上限は維持した。

従来の明示Advance＋同期TryApplyと、新背景Capture＋Prepare／Commitを同一process・GPU上で順に実行した。両経路で直接光増加→発光追加→扉移動の同じ3Sourceを使用し、全SPB／SPV bytes、主・追加出力の全HDR、最終RGBA、TPB全bytesが一致した。初期archive以後の受理済みgain .8を保持し、繰り返し更新のCook追加0、最終owned cold復元、通常Drawの画像転送0を確認した。summaryのCookCount4→8は各経路の初期構成Cookを含み、更新のCook増加とは数えない。

Source stale・Revision conflict・Ready Dispose後のCommitは旧Archive／画像／warm Historyを保持した。Captureの即時取消、候補の非同期破棄、採用後の旧owner回収もCompletion後に確認した。独立read-only監査でDispose→Commitの競合とCommitted保持を修正し、追加の重大な所有・CAS・解放問題は見つからなかった。

## 測定

48×32の間接光receiver、16×16 Capture、Diffuse3／GGX8／16samples。CPU wallの一回の代表比較で、GPU timestamp・実Present・1080p性能測定ではない。baselineを先に実行しており、初回JIT／warmupと順序の影響を含む。性能の閾値をpass条件にせず、前工程の別run約291〜314msとも直接比較しない。

|Source変更|従来のUI Setup|従来のUI候補反映|背景開始|候補準備依頼|背景候補採用|
|---|---:|---:|---:|---:|---:|
|直接光|747.8872ms|590.1606ms|0.8098ms|3.8614ms|1.5079ms|
|発光|312.9603ms|395.1292ms|0.5856ms|1.1256ms|0.3996ms|
|扉|255.0671ms|362.5546ms|0.7327ms|1.0108ms|0.2806ms|

背景経路のUI poll最大0.3928ms。workerのCapture全体は331.3641／399.3709／330.4854ms、TPB保存を含むGPU候補準備は317.0278／408.1312／360.4101ms、旧owner破棄は21.8604／24.9479／24.6222msだった。これらはUI採用時間とは別であり、総仕事量やGPU費用を同率削減したとはしない。各待機中も通常Drawを進め、worker結果の即時同期Wait／Joinは呼出し側へ置いていない。

|通常DrawのCPU wall|回数|中央値|p95|最大|16.667ms超|
|---|---:|---:|---:|---:|---:|
|従来のCapture slice間|108|0.7843ms|3.3347ms|10.5505ms|0|
|背景Capture／候補準備／旧owner回収中|794|0.8281ms|2.5422ms|36.8084ms|7|

p95はnearest rank。通常Drawのみの表には従来の長いAdvance／同期Apply停止を含めない。背景経路ではCapture中最大36.4021ms、候補準備中最大36.8084ms、回収中最大14.6842msを観測した。長い同期停止は除去したが、同時GPU作業・driver・host schedulingによる残る外れ値の原因別寄与は未分解で、安定60FPSを達成したとはしない。小Sceneの結果を一般Scene・1080pへ外挿しない。

## 再実行と残務

```powershell
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-hitch/products/core-v3/Engine.Rendering.PipelineProbe.dll dynamic-probe-hitch-api-probe
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-hitch/products/core-v3/Engine.Rendering.PipelineProbe.dll probe-dynamic-gi-hitch --engine-root . --output artifacts/dynamic-probe-hitch/retry-new --shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed --gpu
# 公開wrapperはCoreCLR製品を必要に応じて準備する。
./eng/engine.ps1 render probe dynamic-gi-hitch --output artifacts/dynamic-probe-hitch/cli-new --shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed
```

公開wrapperは構文確認済み。GPU確認はbuilt製品の直接入口で行い、wrapperの再Build／GPU runは追加していない。初回build-core-v2はfixture編集と開始が交差したため、凍結後に新製品v3をBuildして使用した。v1／v2の製品・ログは混ぜず保持する。

次は残る通常Draw外れ値の切り分けと、Console scheduler／共有Game Viewへの背景準備の接続。現APIはoffscreen Session限定で、GPU Present／共有slot／profile中のowner移譲を拒否する。Source copy／hashと採用時再照合はUIに残り、大きなSceneの費用は別に測定する。Queueの背景自動統合、連続Source変化の明示最大age／遅延政策、GPU積分・非同期Capture・既存descriptor部分更新、1080p／長期60・一般品質、NativeAOT／SDK／他Target／全旧回帰／CI／LLM制作評価は今回未確認。R11の単一donor・単一bounce、2 Probe完全保存容量の延期を維持する。branch／commit／pushは行っていない。
