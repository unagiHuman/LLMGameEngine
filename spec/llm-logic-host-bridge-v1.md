# LLM制作層のHost境界：原子的な入力と読み取り専用Capture

2026-10-17。PR #2の制作APIと描画ID修正を含むmain `3a3d5b5a5a4fdc4c9c8debaa6fdb34b16ce882f9` を基点にした次工程。

## 目的と今回の終了条件

LLMがECSの内部を操作せず、Hostの入力をゲームロジックへ渡し、確定状態を描画・診断へ取り出せるようにする。主要確認は、入力が同じTickのルールから読めること、後続失敗で入力・全書き込み・RNG・Tickが公開されないこと、Captureがその後の更新から隔離されること。既存物理・描画・保存形式・依存version・性能予算は変更しない。

## 公開C#の最小例

```csharp
using Engine.Simulation.Authoring;

var controls = new LogicState("game.controls");
var drive = controls.Int64("drive", minimum: -1, maximum: 1);
var pose = new LogicState("game.pose");
var x = pose.Int64("x", unit: "raw-position");

var recipe = new LogicRecipe(controls, pose).Use("move", new LogicRule(
    new("game.move", 1, reads: [controls, pose], writes: [pose]), frame =>
    {
        foreach (var actor in frame.Query(controls, pose))
            actor.Write(x, checked(actor.Read(x) + actor.Read(drive)));
    }));
var world = recipe.Build(seed: 42);
var player = world.Spawn("player", "Player", controls.Create(), pose.Create());

// 一つの固定Tickへ渡す入力。Withは新しいbatchを返し、Worldを変更しない。
var input = world.CreateInput().With(player, drive, 1);
world.Step(input);

// 受理済み状態だけを読み取る。ECS ID・component配列・実行contextは不要。
LogicSnapshot view = world.Capture();
long acceptedX = view.Get("player").Read(x); // 1
long acceptedTick = view.Tick;              // 1
```

`CreateInput`と`Step`はWorldの所有threadで呼ぶ。入力を別threadで集めるHostは、まず自分の入力packetへまとめ、所有threadで型付きbatchへ変換する。今回のAPIはキーボード等のdevice pollingを行わない。

## 入力と失敗の意味

`LogicInputBatch`は不変。`With(actor, field, value)`の戻り値を保持する。既存batchを変更せず、同じActor/fieldへの二重代入は`LOGIC_INPUT_DUPLICATE`で拒否する。型・値範囲・既存State・Actor ownerを検査し、最大書き込み数は既存`EcsWorld.MaximumPendingCommands`（1024）を使う。

batchはWorldのowner、Restore epoch、対象Tickに結び付く。成功したTickのbatchを再使用すると`LOGIC_INPUT_TICK`、別Worldなら`LOGIC_INPUT_OWNER`、成功Restore前のbatchなら`LOGIC_INPUT_EXPIRED`となる。Actorの削除・再生成は既存のgeneration検査でも拒否する。失敗Restoreはepochを変えない。

`Step(input)`は既存`EcsWorld.Fork()`へ入力を`SetComponents`で適用し、そのcandidate上で既存のルールを実行する。**全て成功した後だけWorldの正本をcandidateへ切り替える。** 一時的に公開Worldを置き換えたり、失敗時にRestoreしてActorを失効させたりしない。成功・失敗とも、存続しているActorハンドルはそのまま使える。

同じActor/Stateへの異なるfield入力は一つのcomponent更新へまとめる。未指定fieldはStep時点の最新の受理済み値を残す。同Tick内でbatch作成後に行ったHostの別field編集も失われない。入力はルールの前、既存のpending structural commandは従来どおりルールの後に適用される。

入力またはルールに失敗したらWorld・RNG・Tickは変わらない。失敗の原因を解消した後、同じ対象Tick・epoch・Actor世代なら同じbatchを再試行できる。Host側の入力queueを消費するのはStep成功後にする。ルールが行う外部I/Oや可変closureの変更までrollbackする機能ではない。

**未消費batchはHost所有であり、`World.Save()`へ含まれない。** プロセスを跨ぐ入力tapeの保存・再生、複数Tickのqueue、edge入力の自動消費は今回追加していない。押下edgeはHostが対象Tickでtrueを渡し、次のTickでfalseを明示する。未指定fieldが自動的にzeroへ戻る契約ではない。Hostは全Stateへの入力権限を持ち、未信頼コードのsandboxではない。

パラメーターなしの`Step()`の処理は変更していない。空batchの経路と従来Stepで同じECS保存bytesになることを付属テストに含める。

## 描画・診断へ渡すCapture

`Capture()`は受理済みTickの全Actorデータを所有する読み取り専用`LogicSnapshot`を返す。`Get(key)`／`Get(EntityId)`／`Query(states)`／`Actors`で読み出す。Actor側は`Has(state)`と型付き`Read(field)`を持つ。実行context、live World、live Actorは保持せず、write APIも公開しない。

`Actors`／`Query`が返す配列はcaller所有。内部は既存の不変`EcsComponent`と私有配列を使い、返却配列の変更、次Tick、Actor削除、Restoreから過去Captureを隔離する。作成後は別threadで読める。State/field宣言のownerは維持し、同名の別宣言を混ぜない。Actor順は永続EntityId順。

Captureは表示用データであり、`Save`の代替や復元可能なSnapshot codecではない。field値は元のInt64等を保持し、描画都合のfloatをSimulationへ逆流させない。作者は描画側で明示的に単位変換し、その値を既存のScene／Material／Camera APIに渡す。例えば、上記のxが作者契約として1/1024表示単位なら、描画側だけで`(float)(view.Get("player").Read(x) / 1024.0)`へ変換する。

描画側でどのpropertyへ対応させるかは固定していないので、位置・色・材質パラメーター・演出を通常のC#ロジックで取捨選択できる。今回、特定のRendererへの自動配線、画像生成、GPU uploadは追加していない。GPU失敗の旧画面保持は引き続き既存`RenderAuthoringJob.TryApply`の境界であり、Simulationの成功Tickとは別である。

ルールの実行中にlive Worldの`Capture`や入力編集へ戻ると`LOGIC_REENTRANT`になる。候補の途中状態を読み取るのではなく、ルールでは`LogicFrame`を使う。

## テストと実行入口

`tests/LogicAuthoring/LogicHostChecks.cs`を既存Programから呼ぶ。元の44条件のテストを削除・緩和せず、新規条件の実行数を合算して表示する。

```powershell
pwsh -File eng/verify-logic-authoring.ps1 `
  -OutputDirectory artifacts/logic-authoring/host-bridge-new-run
```

既存`-BuildRendering`とPR #2の描画CPU66条件は変更しない。本工程は描画sourceを変えないため、描画を再検証済みと扱わない。新しいpackage、依存lock、workflow、固定更新Hzは追加・変更しない。未マージの固定50Hz PR #1へ依存しない。

追加テストは入力の不変性・合成・同Tick反映・重複／owner／世代／epoch拒否、空batchの旧経路一致、後続失敗時の全状態・RNG保持と同じbatchでの再試行、dangling referenceの原子拒否、Captureの型付き読取・別thread・配列隔離・過去状態保持を含む。故障注入のboolはテスト専用で、ゲーム側の外部副作用がrollbackされるという意味ではない。

## 作成時の検証状況と残務

今回の編集環境には.NET／PowerShellがなく、containerからのGitHub名前解決も失敗したため工具を導入できなかった。コードと既存APIの静的照合・テスト実装までで、**新規C#のBuild・テストは未実行**。PR #2のWindows成功結果を新規変更へ流用しない。固定Windows工具で上記の新規runを実行してから結果を記録する。CIは`[skip ci]`で起動しない。

入力のあるTickでは、Fork後の一括入力検査とStep検査という追加処理がある。速度向上や通常描画の無割り当てを保証しない。Captureも必要時に明示実行する全Actorコピーであり、毎Tickの暗黙処理やGPU readbackはない。大規模性能は未測定。

次は、必要なPhysics Session入力と姿勢出力をこのHost境界へ接続し、選択可能なScene bindingと小さな可視サンプルを作る。既存Game host／Physics Session／Reloadの自動接続、入力tapeの保存、独立SDK、NativeAOT／Web／実GPU、LLM制作成功率は未完了。
