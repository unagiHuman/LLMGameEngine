# 物理Consoleの固定時間更新ループ v1

2026-10-08。[進捗と確認](../plans/physics-fixed-timestep-loop-progress.md)。物理を呼び出す試遊用の外側ループを追加する。既存の1 Tickの固定dt、Solver、保存形式、手動Stepによる検証経路を維持し、実時間に応じて0回または複数回の固定Stepを実行する。

## 固定時間と実時間

ConsoleはGameの保存契約にある`TickHz`を使う。現在の物理Gameは64Hzなので、1 Tickは1/64秒、15.625msである。実時間の遅れを長い可変dtとして物理へ渡さず、既存の固定Stepを必要な回数だけ呼ぶ。

[Unity 6.3のFixed updates](https://docs.unity.com/en-us/engine/6000.3/manual/scripting/managing-time-and-frame-rate/fixed-updates)は、描画より速い固定更新が1 frameに複数回実行され、追いつきを試みる時間に上限があることを説明している。本実装はその固定更新と上限付き追いつきの仕組みを試遊hostへ追加する。UnityのPlayer Loop全体、`Time` API、既定の更新頻度や補間の再現を意味しない。

更新を呼び出す時刻の間隔と、物理が積分するdtは別である。描画、IPC、保存などで実時間が進んだ場合にも、物理の各Tickは同じdtで積分する。処理能力が長く不足する場合、上限を超えた時間は破棄され、Simulationが実時間よりゆっくり進む。

## 公開のhost accumulator

`Engine.Development.DevelopmentFixedStepLoop`は単一host threadで使う。自身では時計を読まず、呼出側が単調な`long` timestampとそのfrequencyを渡す。Consoleは`Stopwatch.GetTimestamp()`と`Stopwatch.Frequency`を使う。

```csharp
var loop = new DevelopmentFixedStepLoop(
    Stopwatch.Frequency, tickHz: 64, maximumCatchUpSteps: 8);
loop.Reset(Stopwatch.GetTimestamp(), paused: true);

// Play成功後に、停止していた実時間を捨てて開始する。
loop.Resume(Stopwatch.GetTimestamp());
DevelopmentFixedStepFrame offered = loop.Advance(Stopwatch.GetTimestamp());
// offered.StepCount > 0 のとき、既存Runnerへ固定Step batchを送る。
// batchの成功応答後だけ loop.ConsumeSteps(offered.StepCount) を呼ぶ。
```

正規のcreditは`Int128`で保持する。timestamp差分に`TickHz`を掛け、1 Tickを`TimestampFrequency` creditとする。浮動小数点の累積dtや丸めで更新回数を決めない。初回`Advance`は時計の起点を設定するだけで、Stepを要求しない。

総残時間を`MaximumCatchUpSteps × TimestampFrequency` creditへ制限する。前回の端数や未消費分もこの総量へ含める。超えたcreditを次frame以降へ持ち越さず、破棄した実時間として記録する。既定8回、64Hzでは125ms分が上限となる。1秒の停止後も64回を要求せず、最大8回を要求する。

`DevelopmentFixedStepFrame`は次の非保存の診断を返す。

|値|意味|
|---|---|
|`StepCount`|現在のcreditで実行できる固定Stepの回数。0〜指定上限|
|`InterpolationAlpha`|要求した全Stepが成功した後に残る1 Tick未満の端数率。0以上1未満|
|`ElapsedSeconds`|今回観測したtimestamp差分の実秒。停止中も観測できる|
|`CappedElapsedSeconds`|今回の経過時間のうち、上限内でcreditへ受理した実秒。停止中は0|
|`DiscardedElapsedSeconds`|今回、上限超過で破棄した実秒。停止中は0|

loopの`PendingStepCount`、`InterpolationAlpha`、`TotalDiscardedElapsedSeconds`から現在値と破棄時間の累計を取得できる。doubleは表示・診断だけに使う。`InterpolationAlpha`を返すが、今回のConsoleにはPoseの描画補間を追加していない。

`ConsumeStep()`／`ConsumeSteps(count)`は成功した固定Stepを明示して消費する。正数以外、不足したcredit、停止中の消費は例外となり、creditを変更しない。負timestampと通常操作中の逆行timestampも、状態変更前に拒否する。frequency、TickHz、追いつき上限は正数を要求する。

## Play・Pauseと編集境界

`Pause(timestamp)`と`Resume(timestamp)`は残creditを消去して時計を設定し直す。停止中の時間を再開時に取り返さない。上限超過時間の累計は保持する。`Reset(timestamp, paused)`は新しいhost epochとして時計、credit、破棄累計を初期化する。Resetは新しい時計の起点を許し、保存されたSimulation時間の復元を表さない。

ConsoleのPlay／Pause、手動Step、Load、Replay、Reset、Restart、Method、Build／Reloadの操作境界では試遊時計を設定し直す。手動検証や復元、候補構築の待ち時間を自動追いつきへ加算しない。通常の移動入力やBodyへの操作に要した時間は次の`Advance`へ含める。

UI threadはidle時だけ`Advance`を呼ぶ。実行中のrequestと重ねて自動Stepを送らない。固定Step batchの拒否・失敗時は消費を行わず、Consoleの試遊時計を停止して残creditを消す。物理側の失敗を更新回数や可変dtで回避しない。

Pauseはrequest実行中にも受け付け、進行中の上限付きbatchが完了した後でRunnerへPauseを送る。すでに候補で進めているbatchを途中取消しする契約ではない。停止要求後に次の自動batchを開始しない。

## 固定Step batchと保存

`DevelopmentOwner.PrepareFixedSteps(int count, Func<long,long,long> logic)`はplaying中にだけ、1〜32回の固定Step候補を準備する。既存の`Prepare(new("step", []), logic)`を順番に繰り返すため、同じplaying初期状態から引数なしの手動StepをN回実行した場合と、Game、journal、revisionを含む完全`DEVHOST1`が一致する。

途中の候補だけを元ownerへ公開しない。N回目のStep、ECS、保存上限などで失敗した場合、元ownerの受理済みStateとcontrolを保持する。count範囲外は`DEVELOPMENT_FIXED_STEP_COUNT`、停止中は`DEVELOPMENT_FIXED_STEP_PAUSED`で拒否する。

`DevelopmentRunner`のrequest action `fixed-step`は、canonicalな十進整数1個をargumentとして受け取る。Sourceや復元payloadを同時に渡せない。すべての固定Stepと既存の候補検査が成功した後、batchの最終Stateについて一度だけcapture／checkpoint／replyを作る。journalには個々の既存`step`を残し、再生に壁時計を要求しない。captureや公開の失敗は既存Runnerの候補保持・poison判定契約を使う。

時計、credit、追いつき上限、破棄時間、補間率は`DEVHOST1`や物理snapshotへ含めない。保存版、Physics fingerprint、Game contract、wire schemaの上限を変更しない。同じ初期Stateと同じTick順の入力から同じ物理結果を得る契約を維持する。実時間の入力到着そのものの一致はこの契約に含めない。

## Console入口と適用範囲

```powershell
pwsh -File eng/physics-console.ps1 --output C:/absolute/new-run `
  --profile ragdoll-mixed-converged --max-catch-up-steps 8
```

`--max-catch-up-steps`は1〜32、省略時8。Consoleのstatusには固定Hz、直近の自動更新数／上限、破棄時間の累計を表示する。上限変更はhost設定であり、保存を読み込んだ際に数値WorldのdtやSolverを変更しない。

今回、自動試遊を変更するのは物理ConsoleのUI経路。手動Step、headless検証、Labの更新ループは既存どおりである。更新した`Engine.Development`を参照してビルドするSDK projectは同じhost経路を使う。既存SDKのRunner／DLLを自動更新せず、配布SDKのDLL再exportは今回行わない。一般的な描画補間、timeScale、独立した描画／物理thread、長期の実時間64Hz性能受入は後続工程である。

## 必要な確認

合成timestampによる端数保持、0／複数Step、上限と破棄、停止・再開、逆行・不正値の失敗保持を確認する。実Gameは同じ64 Tick入力から手動Stepと固定batchの完全Game／DEVHOST1保存を比較する。Runnerでは後半Stepとcaptureの候補失敗時保持、一度の最終capture／checkpointを確認する。Consoleはfocused経路でPlay／Pauseと操作境界を確認する。CoreCLRの時計＋実Game94、Runner65、native Console CPU9確認とProduct範囲は[進捗](../plans/physics-fixed-timestep-loop-progress.md)へ記録した。全event配列の独立比較や新mode GPU確認を、このhost境界の確認に含めない。
