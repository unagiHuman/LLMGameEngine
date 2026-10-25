# G6 Dialogue / Choice / 分岐・表示 — 2026-10-20

共通会話APIと日本語panel、独立DLLゲームを実装し、Windows CoreCLR／NativeAOTで確認した。[公開契約](../spec/scene-dialogue-v1.md)／[DialogueStarter](../examples/DialogueStarter/README.md)。G6の配布SDK／Webや49カテゴリ全体は未完了。

## 公開部品

Scene projectへ6fileを追加した。既存Inventory／Logic Event／GameplayScore、Physics、Font／UI、Rendererを変更せず接続する。

- `DialogueTypes`／`DialogueScript`：immutable graph、最大128node／64typed変数、Line／Choice／Branch／End、8choice／branch・entry／choice action各8。
- `DialogueCondition`：bool／int比較、内部状態／明示external facts、既存Event条件とAll／Any／Not。未供給eventはunknownとして扱う。
- `DialogueSession`：現在条件の再確認、instance／revision／restore epochを持つchoice handle、文字送り・Pause、branch予算、完全actor寿命と単一writer。失敗時に変数／once／node／eventの成功prefixを公開しない。
- `DialogueSnapshot`：`DIALOG01`・最大16KiB、grapheme表示数／Q32.32 remainder・内部変数／once履歴を含む保存。Restoreでeventを再発行せず古いhandleを無効化する。
- `DialoguePanel`：実DirectWrite文字とUiDocument Button／Pointer／Focus。条件変化／復元をまたぐ押下を取消し、disabled／非表示choice、全文表示／次へ／閉じるを共通化。

ゲームはPhysics／Logic／Inventory／Dialogueの4domainをcandidateに用意する。結晶の物理取得、条件付き受け渡し、Gem1個→Potion2個、event経由Score／実扉の削除を全成功後だけ公開する。受取失敗時は会話の選択／信頼／once履歴も旧状態を保持する。

## Buildと両runtime

証拠：`artifacts/instant-game-g6-dialogue-20261020`。Inventory工程の15DLLからSceneだけ3限定Build（35.51／29.35／8.51秒、各警告0／error0）。最終は`runtime-v3`、Scene1DLLだけ変更・他14DLLは同byte。各`build-scene*.targets`でProjectReferenceを固定DLLへ置換し、依存engine projectを再Buildしない。旧SDKは上書きしていない。

CPUは2Compile／9DLL参照、Windowは4Compile／13DLL参照。Engine ProjectReference0／Engine source Compile0。両runtimeでそれぞれゲームをBuild／NativeAOT publishし実行した。新SDK生成・Sourceなし空cache受入は次のSDK統合工程。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|CPU|`cpu-core-v3`・56条件passed|`cpu-native-v2`・56条件passed|
|実Window|`window-core-v5`・180Present|`window-native-v2`・180Present|
|会話操作|開始6／選択6／終了5／取消1、click1／Tab→Enter1|同じ|
|Gameplay接続|取得1、Potion2個の報酬signal1、扉signal1・実Entity／Collider削除|同じ|
|保存／失敗保持|文字送り途中の保存1／復元1、報酬失敗1、壊れた候補保存2、Pause切替2|同じ|
|Camera／回収|11pose・近遠／右drag＋D、renderer1418/1418・presenter23/23・NT9/9・Font852/852|同じ|
|通常表示画像転送|最終画像readback0／CPU画像転送0|同じ|

終了5回は分岐先への到達と、保存点から明示操作で再到達した履歴を含む。snapshotを読んだだけで終了eventを再発行したものではない。報酬と扉のonce signalは各1回に保つ。

CPUは日本語・ZWJ家族emoji／結合accentの文字境界、途中remainder保存、typed条件／external再検査、未供給eventとNot、古いchoice／actor／thread、branch循環・範囲失敗の保持、実Inventory／Logic報酬、panelの実Pointerと条件変更／Restore中の押下取消、checksum／状態拒否を確認した。無関係な全旧suiteは実行していない。

CPU6組＋Window21組＝27組の保存binary／trace／eventは両runtimeで全byte一致。PNG12組も全byte一致。`completion.json`へ17入力hash、DLL／Source境界と生profileを記録し、`eng/record-dialogue-completion.ps1`で集計する。試遊helperのNativeAOTも追加180Presentで完走した。

## 表示と代表費用

両runtimeの実1920×1080 near／travel／farを直接閲覧した。frame110／114／120、同じScene・runtime／Source・材質／照明／露出、同じ2actorと日本語choiceを表示し、移動中も時計を進めた。通常Windowは1280×720へのGPU共有表示。自己検証のキー／click／dragは自身のWin32 Windowへの送信で、人のdevice操作とは区別する。

最終近景では人物全体を上のHUDと下の会話panelの間に収めた。disabled報酬と、信頼により現れた4番目のchoiceを近遠の両方で確認する。Primitiveの静的Capsuleによる機能Labで、自然な人物表情・衣服接触／animation／写実品質は認証しない。既存の海等の画質未受理は継承する。

|180frame代表計測|CoreCLR|NativeAOT|
|---|---:|---:|
|game candidate更新CPU中央値|2.4613ms|1.2866ms|
|CPU Present中央値|7.1303ms|3.6497ms|
|Forward GPU中央値、warm20除外160標本|0.047104ms|0.041984ms|
|renderer peak allocation|82,962,784byte|82,962,784byte|

更新CPUは4domain候補構築・保存復元と実Physics／Logicを含む。GPUはForward passだけでoverlay／共有copy／presenterを含まない。別時刻の測定なのでruntime間の優劣は断定せず、全GPU frame／安定60FPSは未認証。

## 保持した失敗・修正と残務

- `cpu-core-v1`の日本語speakerがDirectWriteの高さ／padding制約で拒否された。見出し36px・padding0とlabelの内側幅へ修正し、実Font／panelを確認した。
- `window-core-v1`の扉厚0.22mが既存Physicsの最小寸法に届かず拒否された。形状・見た目とも0.25mへ修正した。
- `window-core-v2`は自己検証のforeground guardが拒否。承認済みの通常ユーザー環境で自身のWindowを取得し、同じ入力検証を完了した。通常試遊では強制foregroundを行わない。
- runtime-v2・両CPU各55条件、Core-v3／v4・Native-v1の機能結果も保持。復元epochをpanelの入力identityへ追加し、同じnode／revisionへRestoreしても押下が継続しないCPU1条件を追加した。近景Cameraを修正し、最終両runtimeを再確認した。失敗logと旧PNGを残す。
- 外部翻訳table／markup・voice／lip sync、graph editor、自動paging／任意panel layout、実時間accumulator、完全game checkpoint、SDK／Webは後続。例は1Presentで会話0.1秒／Physics1固定tickを進め、Camera／UI focus／HUD累積記録を保存しない。

```powershell
pwsh -File eng/play-dialogue.ps1
pwsh -File eng/play-dialogue.ps1 -Runtime NativeAOT
```

次はG6 Navigation／NPC・Combat・Spawn／Wave・Inventory・Dialogueを配布SDKへ統合し、Engine sourceなし・空cacheからの生成／Build／両runtime実動作を確認する。49カテゴリ全体は継続する。
