# G6 SDK統合

2026-10-20。Navigation／NPC・Combat・Spawn／Wave・Inventory・Dialogueを通常binary SDKの5templateとして提供し、エンジンソースを持たない消費環境の空cacheから生成／Build、CoreCLR／NativeAOTの実Windowまで確認する。

仕様は[G6 SDK契約](../spec/scene-g6-sdk-v1.md)。schema26〜30、既存scene-window familyの11公開assembly、29profile。エンジンAPI／保存形式の変更はなく、既存のG6 APIと独立DLL例を生成器へ接続する。

SDKの参照sourcesは出力時のsnapshot。最終の実行結果・製品・失敗原本とhashはcheckout側の `artifacts/instant-game-g6-sdk-20261020` と本進捗へ記録する。

## 確認手順

- 通常入口 `eng/engine.ps1 sdk build --output <new-directory>` からSDKを出す。
- 従来24templateの全生成fileを比較し、G6不正descriptor30件を拒否する。
- SDKのmanifest対象binary payloadだけをcheckout外へコピーし、src／sourcesを置かない。
- 5game×2runtimeそれぞれに新しいgame・空NuGet cache／CLI homeを割り当てる。同梱local feedだけから復元し、Compile列・DLL解決先・package folderを照合する。
- 配布DLLへCPU fixturesを接続し、生成製品で各180Presentの実入力／保存再開・失敗保持／近遠／Camera移動と全資源回収を検査する。
- 画像と保存原本を両runtimeで比較し、近遠・短い移動を目視する。性能・写実画質の認証と区別する。

## 出力と互換性

2026-10-20着手、2026-10-21に最終確認。通常入口から出した最終SDKは `artifacts/instant-game-g6-sdk-20261020/EngineSdk-v3`。29profile／642payload・参照Source2246file。manifest SHA256は `a0df3c24abc1e8afb5ba29ea7278755ae1f15cecbc9cea53d593cfb7effae8f1`。出力後のSDKは変更していない。SDK内sourcesは出力時のsnapshotであり、最終確認結果と文書補足はcheckout側へ記録する。

新しい5templateはschema26〜30。既存G6 APIのScene Window familyへ接続し、エンジンAPI／保存形式は追加していない。最新Dialogueの限定runtime-v3に比べ通常SDK経路のScene DLLが異なり、他14DLLは両runtimeとも同byte。確認対象は配布SDKの実DLL。

生成器は旧G5 SDKと比較し、従来24templateの全230生成file（Contentを含む）が全byte一致した。不正な新descriptor30件はgame file0で拒否。`generator-compat-v1/report.json`。比較に使った生成器DLL閉包と最終SDKの同byteをcompletionで照合した。既存24templateの全gameを今回再Buildしたという認証ではない。

## ソースなし・個別の空cache

最終消費環境は `C:/Users/tiger/AppData/Local/Temp/lg6-42de0e1e`。SDKのmanifest対象binary payloadだけを`S/`へコピーし、`src/`／参照用`sources/`を置いていない。`G/`の5game×2runtimeそれぞれに新しいgame、空の`P/<game-runtime>` NuGet package cacheと`H/<game-runtime>` CLI homeを割り当てた。HTTP／scratchも各home配下。10個のcacheを共有せず、CoreCLR各8package／NativeAOT各13packageを同梱local feedだけから復元した。

`consumer-v3/report.json`に全50commandとexit0、10gameの生成・Build／Publish・Window・Compile列・参照解決を記録した。各gameのC#はNavigation3file、他4fileだけ。Engine ProjectReference0／engineRoot空、11engine assemblyは全て消費SDK内のruntime別DLL。project.assetsのpackage folderは各game専用の1個だけで、全nupkg metadataの取得元もSDK packagesへ一致した。固定.NET hostとMSVCは外部工具として使用する。

NativeAOTはエンジンC#のCompileを省くが、エンジンILとgameを全体ILC／linkする。SDK pin・生成fileと、CoreCLR製品へコピーしたDLLのhashもcompletionで照合した。

## 実行結果

|Template|各runtime CPU条件|各runtime Present|確認した主な動作|各renderer／Font回収|
|---|---:|---:|---|---|
|scene-navigation-npc|61|180|5状態／攻撃要求19・実壁迂回／遮蔽・音刺激5・途中復元|514/514・566/566|
|scene-combat|53|180|弾6／Hitbox2・HP80→0・無敵／壁停止・飛行中復元|370/370・346/346|
|scene-spawn-wave|56|180|15体生成削除／3Wave・最大生存4／Collider ID再利用11・途中復元|426/426・554/554|
|scene-inventory|60|180|取得1／使用3／装備5／転送6・回復75／実damage・5domain復元|422/422・792/792|
|scene-dialogue|56|180|選択6／報酬・扉各1発火・click／Tab→Enter・文字送り途中4domain復元|1418/1418・852/852|

各runtime計286CPU条件／900Present。全10gameのBuild／Publish成功、警告／errorなし。全runで候補失敗時保持・保存再開と近遠／マウス移動を確認し、presenter各23/23・NT handle各9/9、renderer／Fontを全回収。通常最終画像readback／CPU画像転送0。診断Captureは別。

CPU検査は出力済みv1 DLLで実行し、最終v3の30DLLとの全byte一致を照合して証拠を引き継いだ。CPU状態28組、最終Windowの保存／trace等88組、計116組がCoreCLR／NativeAOTで全byte一致。PNG49組も全byte一致。数値や画像を一致させる書き換えは行っていない。`completion.json`に製品・入力・保存・画像・コードのhashと確認結果を保存した。

## 近遠・移動と範囲

全5templateのnative1920×1080で近景／短い移動／遠景を直接閲覧。NavigationとCombatは130／138／156frame、Waveは114／118／124、InventoryとDialogueは110／114／120。9枚は先に閲覧したv2の実画像と最終v3画像の全byte一致で同じ画素を確認し、残る6枚はv3を直接閲覧した。対応runtimeの全49PNGも同byte。`visual-review.json`に実際の閲覧path・frame・hash・観察を記録する。

同じSDK／各gameのSource・Scene／照明・色処理、作者Temporal Historyなし。Camera移動中もsimulationや会話の表示は進むため、Camera以外に時刻差がある定性的確認。NPC／弾／Waveの生存個体、装備の表示と6slot HUD、日本語の無効／有効choice4行を確認し、大きな形状の欠落やUIの文字切れは観察しなかった。壁上部がhelp HUDに重なる構図は残る。

単色Primitiveの機能Labであり、接触影・人物／装備の自然な接地や写実表現を受理するものではない。骨への装備・人物animation結合は未対応。全GPU frame時間／60FPSの再認証は実施せず、海の泡の画質未受理も継承する。

## 保持した失敗と自己検証の補強

- export-v1は出力中の参照文書更新によりSource整合性検査で停止。原本を保持し、参照Sourceを固定してv2／v3を通常入口から出力した。
- consumer-v1は先頭4gameのWindow機能検査が通った後、Combatの保存比較で停止。CoreCLRでは予定外のframe5に発射があり、knockbackの時刻と保存が異なった。入力源の特定はしていない。同じ製品の独立180Present再実行はNativeAOTの保存と一致した。`combat-core-repeat-v1`も保持する。
- consumer-v2はSpawn NativeAOTでmanaged focus=true／実foreground=0を検出して停止。旧SDK・画像・trace・製品を保持する。

v3ではtemplateのself-testだけを補強した。既にforegroundなら取得操作を繰り返さず、未取得時は25ms間隔・最大40回の試行。実focus／foregroundが確認できなければ失敗し、thread接続はfinallyで解除する。前frameのqueue／入力を排出してから、自分のHWNDへ同期messageを送り、次のpump前にActionMap snapshotを取る。予定外入力を自己検証のgame tickへ混ぜない。通常playのlive PumpEventsは変更していない。

新しい自己検証はDialogue CoreCLR／Wave NativeAOTの各180Present補助確認後、v3の新しいソースなし消費環境・10個の空cacheから全件再実行した。値や条件を緩めて通したものではない。これはWindow adapterへmessageを送る自動検査で、人による物理keyboard／mouse操作の認証とは区別する。

## 起動

```powershell
pwsh -File eng/play-g6-sdk.ps1 -Game dialogue
pwsh -File eng/play-g6-sdk.ps1 -Game inventory -Runtime NativeAOT
```

選択はnavigation-npc／combat／spawn-wave／inventory／dialogue。検証済み消費製品と固定SDKを起動し、新しいrun出力を作る。右drag自由視点・WASD／QE移動、F10終了。Temp環境が消えた場合は最終SDKの`new-game.ps1`／`build-game.ps1`から再生成する。

起動helperも`-Game dialogue -Runtime NativeAOT -SelfTest`で別途180Present・選択6／報酬・扉各1と全回収を確認した。`play-helper-native.log`と`artifacts/g6-sdk-play/dialogue-4cf3c88c12cf428b9491a68686ca7f8c`。この補助実行は前述900Present／runtimeに含めていない。

Navmesh／動的回避、一般Pool、Character／武器とanimationの一般結合、crafting／voice／外部翻訳table、Web、全game checkpoint、P1-31 Controllerの照合とG7等、[49カテゴリ](instant-game-capability-roadmap.md)の残務は継続する。
