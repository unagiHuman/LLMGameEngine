# 汎用Action／Pointer記録とLogic接続 v1

2026-10-19。P0-07と横断目標「独自Input ActionからLogicRuleへの接続」の追加契約。既存のGravity固有InputTape／InputRouter／保存形式は変更しない。

## 記録する境界

`Engine.Gameplay.InputRecording`は、hostがゲームへ渡した`InputActionSnapshot`、順序付き`PointerSample`、実際に使用した`float deltaSeconds`、そのframeのsurface幅／高さ、累積`DroppedPointerSamples`を保持する。raw hardware packetの全記録ではなく、Action Map集約後の値・edgeを記録する。未binding controlや同一frame内の全Action遷移は復元できない。一方、PointerはMoveを含め順序通り保持し、往復drag・同frame click・取消を潰さない。

```csharp
var tape = new InputRecording(actions.Bindings);
// Pump後、ゲームが受け取るものを一度だけ取り出す。
var snapshot = window.PumpEvents();
var pointers = window.TakePointerEvents();
tape.Append(snapshot, usedDeltaSeconds, pointers,
    window.Width, window.Height, window.DroppedPointerSamples);
// 同じsnapshotとpointersを、通常のCamera／Pointer／Logicへ渡す。
tape.Save("input.json");
```

記録はhost threadから操作する。Appendは検査と単frameのencode後に公開し、失敗で以前のframe・sequence・byte数を変更しない。返すframe／Pointer／Action collectionはread-only、Binding配列はcopy。生きた`Frames` viewと、作成時点のframe配列を持つ独立`InputPlayback` cursorを区別する。

## bounded format

JSON schema1／contract `engine-input-actions-pointer-v1`。全Bindingと、そのcanonical UTF-8配列のSHA-256を格納する。Binding順もidentityに含む。`RequireBindings`で現在のゲームの設定と照合する。ゲームのlogic version・seed・初期scene・状態をこのhashだけで保証しない。

- ActionのQ32.32 raw値、frame、Pointer sequence、累積loss counterはcanonicalな10進文字列。JavaScriptの安全整数範囲へ丸めない。
- dt／Pointer座標はIEEE754 floatのsigned int32 bitsをJSON numberで格納。負のzeroも保存する。dtは有限の0〜60秒、座標は有限。
- Actionは名前のordinal順、Pointerは受信順。Enumは定義された大文字小文字を含む名前。再encodeはcanonical化する。未知／重複property、不正shape、不正な数値文字列、非有限、未知enum、Action集合不一致を拒否する。名前は日本語・補助平面Unicodeを保持し、不正なUTF-16を置換文字で黙って別identityへ変えず拒否する。
- Bindingは既存Mapの1〜256件。Action rawは非Delta ±1 Q32.32、Delta ±1,000,000 Q32.32。Deltaのedgeを拒否し、CancelledにはReleasedを要求する。押し直しを含む同frame edgeの組合せを保持する。
- 全体16MiB、65,536frame、frame毎Pointer4,096件。byte数はenvelope／commaを含むcanonical UTF-8の正確な長さ。Append時に全履歴を再encodeしない。全owned memoryが16MiBに収まるという契約ではない。
- frameは最初1以上、以後連続。Pointer sequenceは全frameを通じて正で厳密増加、overflowによるgapは許可。累積lossは非負で減少不可。surfaceは0×0の未指定、または各1〜32,768の組。Pointer内の寸法はそのmessage時点、frame寸法は最終状態。

長時間streaming／圧縮／任意入力Mapの再binding移行は今回の形式に含めない。Readはfile長を確認し、FromUtf8はparse前に全体上限を適用する。

## 再生

```csharp
var tape = InputRecording.Read("input.json");
tape.RequireBindings(gameBindings);
var playback = tape.CreatePlayback();
while (playback.TryRead(out var frame))
{
    // frame.Actions／frame.Pointers／frame.DeltaSecondsを通常のgame updateへ渡す。
    // hardwareのAction Mapには再投入しない。
}
```

同じ初期world／scene／camera／PointerInteractionと更新手順をcallerが用意する。Pointer hit／world座標／Render handle／incarnationは保存せず、保存画面座標からその再生sceneで選び直す。Pointerごとのmessage時点surfaceを使用し、最後にframe寸法でRefreshする。0×0はcallerのviewport規約に従いfallbackまたはCancelAllへ処理する。

途中のframeからの記録開始／`Seek`はcursor操作であり、ゲーム／camera／captureを復元しない。途中再開にはcaller側の対応checkpointが必要。InputRecordingとLogicWorld.Saveはそれぞれ入力履歴とECS状態であり、まとめて全ゲーム保存済みとは呼ばない。非入力の外部変更・実時間・乱数・asset更新などもcallerの再現条件に含む。GPU画像やfloatによるworld dragのTarget間完全一致は保証しない。

## Logicへ渡す

`Engine.Gameplay.Scene.LogicInputActions`は既存`LogicWorld.CreateInput`／`LogicInputBatch.With`だけを使う。新しいmutable game stateや別のrule実行器を持たない。

```csharp
var bridge = new LogicInputActions(world)
    .BindRaw("move.x", player, driveRaw)
    .BindBoolean("決定", player, usePressed, InputActionSignal.Pressed)
    .BindPointerCount(PointerInteractionKind.Click, player, clickCount,
        e => e.Target.ObjectId == 7);
world.Step(bridge.CreateInput(snapshot, derivedPointerEvents));
```

BindRawは`LogicField<long>`へQ32.32 rawをそのまま渡す。fieldのunitとRuleの計算はgameが定義する。boolはActive／Pressed／Released／Cancelledを選ぶ。Pointerは同frameの複数Clickをcountへ保ち、空event列なら0。filterはpureとする。未登録Actionは暗黙zeroにせず拒否する。

作成時とStep時に既存batchのworld所有権・actor世代／restore epoch・state所有権・field範囲・同field重複・Tickを検査する。構築失敗はworldへ書き込まない。Rule失敗は既存atomic Tickのrollbackに従う。Restore後はactorをResolveし、bridgeを作り直す。Pointer filterの登録ObjectId／Entity対応もcallerが現在のsceneから確認する。

snapshot.FrameとLogic Tickの自動対応やedgeの自動消費は行わない。例は一入力frameにつき一Tick。複数simulation Tickを持つhostはPressed等を適用するTickを決め、同じedgeを毎Tickへ再適用しない。失敗時は未commitの同batchを再試行できる。

## 対応範囲

独立DLL例は[InputReplayStarter](../examples/InputReplayStarter/README.md)、検証は[進捗](../plans/instant-game-input-replay-progress.md)。新しい描画方式は追加していない。この契約のCPU検査は実device入力・GPU表示・Web・新SDK同梱の認証ではない。
