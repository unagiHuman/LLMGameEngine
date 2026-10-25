# Combat starter


- 1／2：発射元。1は赤い標的、2は壁に守られた黄色い標的。
- Space：Sphere Projectile、E：短いSphere Hitbox。紫の輪郭点がHitbox範囲。
- I：赤い標的の無敵切替、H：回復、P：全simulation停止再開、R：リセット。
- F5／F9：飛行中の弾・hit ledger／cooldown、Physics、HP Logicをまとめて保存／復元。
- 右drag・WASD／QE：自由Camera、F10：終了。


`CombatArena`はgame-ownedな3domainのcandidateを作り、全Step成功後に交換する。後段domainのRestore失敗でも既存Arenaを保持する。保存はこの例のPhysics／HP／Combatであり、Camera、発射元のUI選択、累計HUD／表示flashは含めない。一般の全game checkpoint形式ではない。

各Presentにfixed 1/64秒のsimulationを1tick進める機能Lab。実時間accumulator／大量戦闘の性能認証は対象外。毎tickのcandidate構築／3domain保存復元を含むCPU費用を進捗へ記録する。Primitive標的はHP0でも形状を残し、死亡animation／Root Motionは扱わない。Knockbackは描画位置の擬似移動ではなく、実BodyImpulseから同期する。

自己検証は自身のWindowへのWin32 message入力で行う。人によるdevice／gamepad操作確認とは区別し、通常プレイでは強制foreground取得を行わない。契約は[Combat v1](../../spec/scene-combat-v1.md)。


## Binary SDK game

Generate with -Template scene-combat and build with the pinned SDK build-game.ps1. The generated game owns its C# files and uses SDK DLLs; engine source is not required. Run the product with two arguments: the SDK shaders directory and a new output directory. Append --self-test for 180 real window presents, input, save/resume, rejected candidates, near/far/travel captures and resource checks. Omit --self-test for manual play. NativeAOT uses the same arguments. The game-sdk-manifest.json pins the SDK hash and profile.

Self-test only: acquire and verify real foreground with bounded retries; drain prior input, send synchronous HWND messages, then take the ActionMap snapshot before the next message pump. Normal play continues to use the regular window pump and live input.
