# 共通Game Host v1

2026-10-21。G7の最初の公開単位。`Engine.Gameplay`にplatform非依存の`GameFixedStepClock`・`GameHost`・`IGameHostClient`を置き、`Engine.Platform.Windows`の`WindowsGameHost`を既存GameWindowへ接続する。ゲームのsimulation・描画・音・保存はclientが所有する。

## 時間とcallback

`GameHostSettings`はtimestampのfrequency、固定TickHz（既定64）、catchup上限（既定8）、保留frame数（64）・pointer数（4096）を明示する。`Advance`へ非負の単調timestampを渡す。最初の観測はanchorだけ。時計はInt128の整数creditを蓄積し、成功した`FixedUpdate`ごとに1stepだけ消費する。`Fix64`のdtは常に1/TickHz。Physicsの既定64Hzを変える機能ではない。

表示frameごとの更新回数は0〜上限。`Present`は有効なsurfaceで1回。`GameHostFrame`に実行tick、成功step数、fractional補間率、観測elapsed、今回捨てたelapsedを返す。補間率は情報であり、geometryを自動補間しない。余った時間負債は上限で切り、無制限catchupしない。時計はsimulationの保存データへ混ぜない。

## 入力

既存`InputActionMap`のbindingsを宣言し、単調に増えるframe番号のsnapshotと順序PointerSample列を渡す。action名の集合、surface、pointerの型・有限性・単調sequenceを事前検証する。snapshotは既存のimmutable型を再利用、pointer列はcopyして保有する。

0stepの表示frameも順序を維持して保留し、次の最初の固定stepの`Inputs`へまとめて渡す。複数catchup stepで同じPressed／Released／Delta／pointerを再発火しない。`HeldActions`は最新snapshotのbutton／axis値だけで、edgeをfalse・Deltaを0にする。短いtap、複数tap、pointerのDown→Upは各batch内の順序でclientが処理する。

clientはPresent用のraw入力を`GameHostFrame.Input`から利用できる。simulation用入力をPresentでも適用すると二重実行になるため、ゲームの所有区分を明示する。最新held値をcatchup全stepに適用する契約であり、任意のwall時刻付き入力を異なる表示頻度で同じtickへ割り当てる機能ではない。既存記録再生と組み合わせる場合は、同じsnapshot列・timestamp列を供給する。

frame／pointer容量超過は`GAME_HOST_INPUT_CAPACITY`で拒否し、既存保留を黙って捨てない。拒否前のtick・時間・保留入力を保持する。呼出側は明示Reset等で復帰する。Windows側の既存pointer queueのoverflow取消は別の観測であり、Hostにより容量が拡張されるわけではない。

## Pause・保存・失敗・所有権

手動Pause、非active、0×0surfaceで時間負債と保留入力を破棄し、epochを変える。復帰時にも時計をrebaseし、停止していた壁時計時間をsimulationへ積み増さない。0surfaceではPresentも呼ばない。非activeでもvisibleなら停止中の表示は可能。clientのgesture／UI captureはepoch変化を見て取消し、adapterのheld解除も併用する。

ゲームcheckpointはclientがatomicに検証・復元する。その後`Reset(timestamp, restoredTick)`で時計・保留入力をrebaseする。全game ownerの自動保存、Pause前入力の再生、旧壁時計creditの保存は提供しない。Resetは入力frame／pointer sequenceの新しいepochも許す。

FixedUpdateがthrowしたstepはtick・時計を消費しない。以前成功したstepは保持する。Present失敗でも成功したsimulationは巻き戻さない。いずれもHostはFaultedとなり、その後のAdvanceを拒否する。client内の途中変更をHostがundoする契約ではない。clientを復旧／復元してから明示Resetする。

所有thread以外の更新とcallback中の再入を拒否する。正常に構築されたHostはclientを所有し、Disposeで1回だけ破棄する。clientの構築失敗とHost構築失敗前の資源は呼出側の責任。Windows adapterはWindow／Hostを借用し、Host→Windowの順に破棄する。

## Windows adapterと互換性

`Pump()`はStopwatchとGameWindowの実入力を使い、設定frequency一致を要求する。`PumpAt(timestamp, snapshot?)`は明示clock／既存snapshotの駆動用。snapshotを渡さなければWindowをpumpする。pointer列と実surface／focusをHostへ渡す。既定`app.exit`のPressedでWindowを閉じ、そのframeをsimulationへ渡さない。`Run()`は通常連続駆動の補助入口。

`Engine.Development.DevelopmentFixedStepLoop`の旧公開名・型・診断を維持し、内部時計を共通APIへ委譲する。DevelopmentからGameplayへの依存を追加した。旧Development DLL単独を新DLLへ置き換える配布はせず、新Gameplay DLLと組にする。

この単位はWindows/CoreCLR・NativeAOTまで。Web adapter／WASM公開・audio接続・SDK生成template・Hot Reload・Light／LODは次の単位。既存G6 SDKを変更せず、限定runtimeと独立DLL参照の使用例を先行提供する。
