# DialogueStarter

灯台守との日本語会話を、公開Dialogue／Choice／Branch／DialoguePanelで構成した独立DLL例。[実装・確認](../../plans/instant-game-dialogue-progress.md)／[公開契約](../../spec/scene-dialogue-v1.md)。CoreCLR／NativeAOTに対応し、Engine sourceをゲームのCompileへ含めない。

```powershell
pwsh -File eng/play-dialogue.ps1
pwsh -File eng/play-dialogue.ps1 -Runtime NativeAOT
```

|操作|挙動|
|---|---|
|T|話しかける。終了／取消後も再開できる|
|Space|文字送りの全文表示、次の文章へ|
|1～4、選択肢click、Tab→Enter|現在有効な選択肢を選ぶ|
|Escape|会話を閉じる|
|L|Player近くの青い結晶を実Physics overlapから取得|
|B|報酬の受取停止／再開。停止中に渡すと会話／Item／Logic／Physicsを全保持|
|P / R|会話とゲーム進行を停止／Arenaをリセット|
|F5 / F9|メモリへ保存／保存から復元|
|右drag・WASD/QE・Shift|自由Cameraの回転・移動・加速|
|F10|正常終了|

結晶がない間の「渡す」はdisabled、信頼2未満の「信頼の道」は非表示。結晶を渡すとGem1個を消費してPotion2個を受け取り、信頼2になる。後の「信頼の道」では実扉Entity／Colliderを削除する。報酬／扉signalはonce履歴を持ち、再会話や途中保存の復元で複製しない。

Physics／Logic score／Inventory／Dialogueと受取停止をgame candidateで保存する。Game tickは1PresentにつきPhysics1固定tick・会話0.1秒で、実時間accumulatorは未実装。Camera／UI focus／pointer／HUD履歴は保存対象外。復元ではUI captureを取り消す。

黄NPC／青Playerは静的Capsuleの機能Lab。本文とchoiceは実日本語FontのGPU表示、選択は既存UiDocumentのButton／Focus／Pointerを使う。人物animation／voice・自然な描画品質の認証例ではない。自己検証のキー／click／dragは自身のWin32 Windowへの送信で、人のdevice操作とは区別する。通常試遊ではforegroundを強制取得しない。

既存配布SDKはG5まで。G6 templateへの統合は後続。


## Binary SDK game

Generate with -Template scene-dialogue and build with the pinned SDK build-game.ps1. The generated game owns its C# files and uses SDK DLLs; engine source is not required. Run the product with two arguments: the SDK shaders directory and a new output directory. Append --self-test for 180 real window presents, input, save/resume, rejected candidates, near/far/travel captures and resource checks. Omit --self-test for manual play. NativeAOT uses the same arguments. The game-sdk-manifest.json pins the SDK hash and profile.

Self-test only: acquire and verify real foreground with bounded retries; drain prior input, send synchronous HWND messages, then take the ActionMap snapshot before the next message pump. Normal play continues to use the regular window pump and live input.
