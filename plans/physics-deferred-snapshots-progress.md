# 毎Tickの保存用データ生成を遅延

2026-10-09。ユーザー依頼に従い、[接触準備Job化](physics-coupled-contact-jobs-progress.md)の`80a6f7b`を基準に、一般ECSと共有`RagdollEcsSession`の保存byte生成を必要時へ移した。物理専用`codex/physics-controller-next`を再利用し、長期8／9章、W44の完全保存・復元、W46のworker数非依存と費用、W47の混在Sceneを対象とする。[公開契約・範囲](../spec/physics-deferred-snapshots-v1.md)。

## 実装

意味検査と正確な保存容量の検査は候補公開前に行い、保存byte列とSHA256だけをSaveまで遅らせる。一般ECSは受理Storage identityと正確な保存長を保持する。Componentの上限検査の一時serializationも除去した。共有Sessionは既存の物理→Pose mirror→ECS→pair検査を維持し、成功Stepでは完全pairの保存長だけを保持する。

数値Worldの長さは成功Stepのidentity receiptと変更不能prototypeの完全byte長から、warm cache／Trigger pairの可変長差分を使って算定する。Legacy120／Shape・Material・Test256 128bytes、Trigger8bytesの形式を区別する。Bone／Animation／Recovery、root bindingとdigest、子形式の容量も検査する。対応条件が成立しなければ旧Saveで検査する。数値計算やSolver／Jobsを変えない。

最初のSaveで旧writer・hashを実行し、成功byte列だけをowner内へ保持する。公開Saveの独立配列、外部Load／Restoreの全検査、Forkの可変状態独立性を維持する。失敗候補は公開せず、dirty／cached両状態で元のpairと保存receiptを保持する。

## 必要な確認

Windows x64、SDK10.0.401／CoreCLR10.0.12、Release最小6project、警告0／error0。対象は変更した所有・容量境界と、既存mixed Coupled643 Sceneの短い比較。GPU／Console／SDK／Native／CI／全旧mode／長期運転は追加実行していない。数値kernelの既存focused54を再実行する変更ではない。

|確認|最終結果|
|---|---|
|新focused126項目|全ECS値型、UTF-8、null／非null参照、slot再利用、全FIFO kind、Fork、公開Save copy、dirty／cached失敗とretry、Job drain、Restoreを確認|
|保存容量|Component8192bytes受理／8193拒否、World4MiBの直前／一致／1byte超過を逐次・Jobsで確認。Save前のStep／Setで拒否し、旧状態を保持。大きい境界byte列はprocess内だけ|
|数値保存長|Legacy／Shape／Material／Test256／Legacy＋Triggerの実warm cache、成功receipt／失敗保持／Fork・Restore失効、prototype差分と旧writer一致。実Trigger Enter／Exitの8bytes、Recovery2stateの216bytes差分も一致|
|保存しない128Tick|逐次と4 workerを各128Tick進め、途中の保存byte未生成、実event計256比較と最後の完全pair2比較が変更していない元原本と一致|
|毎Tick保存と再開|逐次128／2 worker128／4 worker128／Tick64保存から64Tick再開、完全pairとevent各448比較一致。位置反復536／最大11／fallback0、両workerの接触準備73成功batchを維持|

初回の61確認と短いECS4比較は[initial原本](../artifacts/physics-deferred-snapshots/initial/report.json)、profile確認を追加した最終126確認・36短区間は[final原本](../artifacts/physics-deferred-snapshots/final/report.json)。最終短窓の実event288Tick、終端Physics36・完全pair16比較も一致。元の受理済みcheckpointと全128Tick reportを変更していない。最終値は[独立集計](../artifacts/physics-deferred-snapshots/analysis-final.json)を参照する。

## 短い比較と限界

同一hostで変更前・後を別ALCへロードし、同じ受理Tick90からwarm91～92、timed93～100。AB／BA／BA／AB各4組、各cell32Tick。`DOTNET_TieredCompilation=0`、ServerGC=false、setup／warm後に強制GCする比較用条件。外部Save・event encoding・hash・JSONはStepの計測区間外。MBは10進の全thread managed割当であり常駐容量ではない。

|経路|平均ms：前→後|最大ms：前→後|15.625ms超：前→後|割当MB/Tick：前→後|
|---|---:|---:|---:|---:|
|World逐次|10.10→10.09|15.11→15.28|0→0|1.572720→1.572719|
|World4 worker|11.14→12.56|19.06→18.76|4→9|1.720504→1.720432|
|共有ECS逐次|11.24→10.61|16.89→15.17|3→0|3.054181→1.878483|
|共有ECS4 worker|12.73→10.67|23.62→15.21|5→0|3.218297→2.042565|

共有ECSの割当は約1.176MB/Tick減り、短窓平均は逐次約5.6%／4 worker約16.2%短くなった。初回ECS4も平均10.60→9.78ms、割当3.22→2.04MB/Tickだった。独立Worldの保存生成は今回の対象外で、World4の時間は悪化している。全経路の速度改善や一般改善率に外挿しない。

最終共有ECSは逐次／4 workerとも4組中3組で平均が短い。共有ECS4の中央値11.705→10.001ms、p95（nearest-rank）23.339→14.931ms。8Tick区間のwhole-process CPU平均は共有ECS逐次82.031→82.031ms、4 worker125→82.031ms、World4は121.094→152.344msだった。初回共有ECS4のCPUは70.313→125msと悪化しており、OS計測粒度と短窓・別runの制約から一般CPU負荷改善を認証しない。初回から最終でproduction sourceは同じで、追加profile fixtureだけが変わっている。

共有ECS最終32Tickの最大は15.625ms内だが、自然GC、通常tiered、描画／host込み、別配置、長期安定64Hzは未確認。raw phase4区間はタイマー付き補助観測として分離する。保存要求時には延期したbyte生成・SHA・公開copyを実行するため、毎TickSaveする利用やcommand末尾でSaveするGame1Tickの全応答改善を、このStep計測から主張しない。Sessionの作成・明示編集・Load／Restore、独立Bridgeの公開Stepはeager経路を維持する。

## 記録・再現・整理

CoreCLR専用CostProbeへ`--mode deferred-snapshots`を追加した。新focusedは常に実行し、全cellでは毎Tick保存の既存128Tick continuationも実行する。`--cell shared-ecs-session:4`はそのcellだけの短窓を選び、全cellのcontinuation／raw phaseを省く。公開物理へReflectionを追加していない。

```powershell
$env:DOTNET_TieredCompilation = '0'
& .tools/dotnet/dotnet.exe $currentHostDll --mode deferred-snapshots `
  --before $beforeProductDirectory --after $currentProductDirectory `
  --before-name before80a6f7b --after-name deferred-snapshots `
  --checkpoint $absoluteOriginalTick64Path --reference $absoluteOriginalPassedReportPath `
  --output $newAbsoluteOutputDirectory
```

pathは絶対path、出力は未作成directory。最小6projectとlinked混在fixtureをmirrorし、beforeのproduction8fileをGit`80a6f7b`からrawで復元、新production2fileを除外する。診断sourceはbefore／after同一。Buildは`-c Release -r win-x64 -m:1 -nr:false -p:EnableGameDevelopment=true -p:PublishAot=false -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path <task-private>`。

4つの`product-*.json`が初回／最終のsource・DLL manifest。実行後にBridgeの既存コメント1行だけを、encodingから意味／保存長検査の説明へ更新した。実行対象のsourceはmanifestに保持し、文言変更を新たな実行結果として扱わない。

完了・入力hashは[completion.json](../artifacts/physics-deferred-snapshots/completion.json)、私有Build／mirror／CLI cache750file・28,076,587bytesの削除は[cleanup.json](../artifacts/physics-deferred-snapshots/cleanup.json)へ記録する。reportは数値・確認結果を保持して空白だけを圧縮し、[storage.json](../artifacts/physics-deferred-snapshots/storage.json)へ元hash・圧縮後hashと`JsonElement.DeepEquals`を残す。共有NuGet／工具と受理原本を保持する。

今回の結果は10個のJSON・計568,947bytesだけを残した。実行用DLL／mirror／CLI cacheと境界fixtureの大きなbyte列は保存していない。
