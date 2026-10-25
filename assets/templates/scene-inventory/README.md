# InventoryStarter

公開Item／Inventory／装備APIを使う独立DLLゲーム。Engine sourceをCompileせず、固定15DLL製品のうち13assemblyを直接参照する。CoreCLR／NativeAOTの製品・確認結果は[進捗](../../plans/instant-game-inventory-progress.md)、公開契約は[Item／Inventory v1](../../spec/scene-inventory-v1.md)。

```powershell
pwsh -File eng/play-inventory.ps1
pwsh -File eng/play-inventory.ps1 -Runtime NativeAOT
```

|キー|操作|
|---|---|
|1～6|所持slotを選択|
|G / B|Chestの先頭の品を1個受け取る／選択品を1個返す|
|L|近くの緑Potionを実Physics overlapで取得。全5個が入った場合だけEntity／Colliderを削除|
|J / U|選択品を装備／その部位を外す|
|V|選択PotionをPlayerへ使用|
|M|選択品1個を最初の空slotへ移動|
|F / H|装備に応じた実Combat攻撃／敵からの実被弾|
|P / R|ゲーム進行の停止／Arenaリセット|
|F5 / F9|メモリへの保存／保存から復元|
|右drag・WASD/QE・Shift|自由Cameraの回転・移動・加速|
|F10|正常終了|

最初は6slotのbagにPotion2個、ChestにSword／Armor／Axe／Gem5個。Lの取得はPotionを5個追加する。Potionは3個stackで25HP回復、Swordは攻撃+8、Axeは+14、Armorは防御6。装備はbagのslotを占有し、外すまで削除／返却／移動できない。同部位の交換は旧品をbagへ残す。

満杯／空slot／満タンHP等の操作失敗はHUDに理由を表示し、受理済みの全Arenaを保持する。物理・Logic HP・Combat cooldown・2つのbagはcandidate上で処理し、成功時だけ交換する。F5/F9も同じ5domainとPauseを保存する。Camera／選択slot／HUDの累積記録は保存対象外。

青Player／赤Enemyは静的Capsule、武器とarmorは装備に合わせて実instanceを追加／解除するPrimitive表示。人物animation／bone socketや自然な衣服接触の例ではない。攻撃定義はimmutableで、装備に応じて対応するCombat定義を選ぶ。ゲームtickは1Presentあたり1/64秒、実時間accumulatorは後続。



## Binary SDK game

Generate with -Template scene-inventory and build with the pinned SDK build-game.ps1. The generated game owns its C# files and uses SDK DLLs; engine source is not required. Run the product with two arguments: the SDK shaders directory and a new output directory. Append --self-test for 180 real window presents, input, save/resume, rejected candidates, near/far/travel captures and resource checks. Omit --self-test for manual play. NativeAOT uses the same arguments. The game-sdk-manifest.json pins the SDK hash and profile.

Self-test only: acquire and verify real foreground with bounded retries; drain prior input, send synchronous HWND messages, then take the ActionMap snapshot before the next message pump. Normal play continues to use the regular window pump and live input.
