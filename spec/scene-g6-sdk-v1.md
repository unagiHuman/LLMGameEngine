# G6 gameplay binary SDK v1

Windows x64 / .NET SDK 10.0.403 / net10.0。CoreCLRとNativeAOTで同じ公開Scene APIを利用する。NativeAOTは既存のMSVC工具、描画はVulkan driverを要する。

|Template|Schema|生成game C#|主な状態owner|
|---|---:|---:|---|
|scene-navigation-npc|26|3|NpcController / NavigationAgent|
|scene-combat|27|4|CombatSystem / Physics / Logic|
|scene-spawn-wave|28|4|SpawnDirector / Physics / Logic|
|scene-inventory|29|4|ItemInventory×2 / CombatSystem / Physics / Logic|
|scene-dialogue|30|4|DialogueSession / Inventory / Physics / Logic|

## 生成と実行

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template scene-dialogue -Name MyDialogue
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyDialogue
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyDialogue -Runtime NativeAOT
```

Buildの最終行に出た製品のMyDialogue.dllを固定dotnetで、またはNativeAOTのMyDialogue.exeを実行し、SDKのshadersディレクトリと新しい出力ディレクトリを渡す。`--self-test`を末尾に付けると180回の実Window Present、操作・途中保存復元・候補失敗時の保持・近景／遠景／Camera移動を検査する。省略時は通常の手動操作。右dragで自由視点、WASD／QEで移動、F10で終了。各gameの画面内に固有操作を表示する。

全templateは11公開assemblyのscene-window familyを使う。descriptorのID・Factory・serializer・移行名・Source／Content／公開assembly／shader列を固定し、不一致を生成前に拒否する。ゲームはSDK manifest SHA256／profileを固定し、engineRoot空・ProjectReferenceなしで自分のC#だけをCompileする。SDKの参照用sourcesは削除可能で、ビルドには使わない。NuGet.Configは同梱packagesのみを参照する。

自己検証は各frameの開始時に実foreground／focusを確認し、未取得時は25ms間隔・最大40回の試行で取得する。取得中のWin32入力thread接続はfinallyで解除する。取得できなければ検査を止める。前frameの入力を排出・取消してから、自分のHWNDへ同期キー／Pointer messageを送り、次のqueue pumpより前に公開ActionMapからsnapshotを採る。Window adapterを経由する自動検査であり、人間の物理device操作の認証とは区別する。通常playは既存のPumpEventsによるlive入力のまま。

## 範囲

NavigationはGrid／Waypoint A*、実Physics遮蔽、5状態NPC。CombatはSphere sweep／Hitbox・team・cooldown・damage／knockback。Waveは時間／Event条件・seed・pending確定／世代付きlive。Inventoryはstack／移動／2bag転送・3部位装備・回復／攻撃補正。Dialogueはtyped条件分岐・grapheme文字送り・一度の副作用・日本語UIのPointer／Focus選択を例で接続する。

保存は例が明示的に所有する複数domainの契約。任意ゲームの完全checkpoint、Navmesh／動的回避、Character／武器とanimationの一般結合、一般Pool、crafting／重量／耐久、voice／外部翻訳table、Webは含まない。Present・資源回収・個別GPU pass時間から、全GPU frame／60FPSや写実画質の受理を推定しない。
