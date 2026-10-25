# Spawn / Wave starter

`pwsh -File eng/play-spawn-wave.ps1`で確認済みCoreCLR製品を起動する。NativeAOTは`-Runtime NativeAOT`。

- G：第2WaveのEvent gateを開く。第3Waveは既存LogicのWave完了数2を条件に開始。
- B：配置を塞ぐ／開ける。T：18tick後の自動despawnを切替。
- K：最古の敵を削除、C：全敵削除、P：停止再開、R：全Arenaを初期化。
- F5／F9：生成途中のDirector・Physics・Logic・乱数・寿命timerを保存／復元。
- 右drag・WASD／QE：自由Camera、F10：終了。

青5体→黄4体＋赤Box2体→緑4体の3Wave。最大4体を実MutableRigidSessionで生成／削除する。Box／Points範囲、実Physics＋予約のclearance、生存上限・条件待機を共通APIから使う。Collider IDは4枠を再利用するが、各Entity UUIDは新しいticketから生成し、ECSの世代を再取得する。

`WaveArena`はgame-owned candidate内でdirector・Physics・既存GameplayScoreを更新し、全部成功後に交換する。`spawn.accepted`と`wave.completed`は既存Event→Logic経由で集計する。保存はこの例の3domainとgate／despawn設定・寿命timerであり、Camera、HUD累計、すべてのゲームに共通するcheckpointではない。

独立ゲームはDLL参照のみ、Compile4・Engine ProjectReference0／Engine source Compile0。再確認は`eng/verify-spawn-wave-window.ps1`へEngineProductRoot／ShadersRoot／存在しないOutputDirectoryを渡す。配布SDK templateには未統合。

機能Labとして1Presentごとにdirector0.1秒／Physics1固定tickを進める。実時間accumulator／大量生成／一般Object Pool・NPC／Combatの自動構成は別工程。Primitiveの機能表示で、人物animationや自然な接触品質の認証ではない。self-testは自身のWindowへWin32 messageを送り、通常プレイでは強制foreground取得をしない。契約は[Spawn／Wave v1](../../spec/scene-spawn-wave-v1.md)。
