# Combat starter

`pwsh -File eng/play-combat.ps1`で確認済みCoreCLR製品を起動する。NativeAOTは`-Runtime NativeAOT`。

- 1／2：発射元。1は赤い標的、2は壁に守られた黄色い標的。
- Space：Sphere Projectile、E：短いSphere Hitbox。紫の輪郭点がHitbox範囲。
- I：赤い標的の無敵切替、H：回復、P：全simulation停止再開、R：リセット。
- F5／F9：飛行中の弾・hit ledger／cooldown、Physics、HP Logicをまとめて保存／復元。
- 右drag・WASD／QE：自由Camera、F10：終了。

公開DLL参照のみ、Compile4・Engine ProjectReference0／Engine source Compile0。`eng/verify-combat-window.ps1`でEngineProductRoot／ShadersRoot／新しい出力を指定して両runtimeを再検証できる。新SDK templateには未統合。

`CombatArena`はgame-ownedな3domainのcandidateを作り、全Step成功後に交換する。後段domainのRestore失敗でも既存Arenaを保持する。保存はこの例のPhysics／HP／Combatであり、Camera、発射元のUI選択、累計HUD／表示flashは含めない。一般の全game checkpoint形式ではない。

各Presentにfixed 1/64秒のsimulationを1tick進める機能Lab。実時間accumulator／大量戦闘の性能認証は対象外。毎tickのcandidate構築／3domain保存復元を含むCPU費用を進捗へ記録する。Primitive標的はHP0でも形状を残し、死亡animation／Root Motionは扱わない。Knockbackは描画位置の擬似移動ではなく、実BodyImpulseから同期する。

自己検証は自身のWindowへのWin32 message入力で行う。人によるdevice／gamepad操作確認とは区別し、通常プレイでは強制foreground取得を行わない。契約は[Combat v1](../../spec/scene-combat-v1.md)。
