# Navigation / NPC starter

`eng/play-navigation-npc.ps1`で確認済みCoreCLR製品を起動する。NativeAOTは`-Runtime NativeAOT`。右drag＋WASD／QEで自由Camera、1で左の対象、2で壁の右、0で対象を非表示、3で同UUIDの世代更新、Nで1stepの音刺激、PでNPC停止再開、F5／F9でNPC保存復元、F10で終了。

青はPatrol／Chase／Investigate／Attack、緑はFlee、黄色は対象、床の小球は青の経路。動作を見やすくするため、この例の視野は360度に設定する。方向付きFOVは共通APIとCPU検証で対応する。音刺激はWindows device audioとは独立した明示fact。

ゲームは公開DLLだけを参照する（3 Compile item、ProjectReference 0）。EngineProductRootには今回のruntime-v3を指定する。新規SDK生成templateへの接続は未実施。`Program.cs`のself-testはゲーム自身のWindowへの入力のみを送る。通常の操作中に強制focus取得はしない。

NPCはfixed位置を表示するPrimitiveで、物理Character／歩行animation／root motionとは結合していない。壁と0.28m半径の余裕を毎step検査する。Damageは適用せず、cooldown付きのGameplayEvent攻撃要求を数える。F5保存はNPCのみであり全game checkpointではない。契約は[Navigation / NPC v1](../../spec/scene-navigation-npc-v1.md)。


## Binary SDK game

Generate with -Template scene-navigation-npc and build with the pinned SDK build-game.ps1. The generated game owns its C# files and uses SDK DLLs; engine source is not required. Run the product with two arguments: the SDK shaders directory and a new output directory. Append --self-test for 180 real window presents, input, save/resume, rejected candidates, near/far/travel captures and resource checks. Omit --self-test for manual play. NativeAOT uses the same arguments. The game-sdk-manifest.json pins the SDK hash and profile.

Self-test only: acquire and verify real foreground with bounded retries; drain prior input, send synchronous HWND messages, then take the ActionMap snapshot before the next message pump. Normal play continues to use the regular window pump and live input.
