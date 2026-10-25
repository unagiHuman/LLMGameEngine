# 負担軽減 v4

基点 engine `005a37b`。作業指示の1〜5を順に実施し、各項目を独立commitする。課題・replay・期待値・正式30秒枠は変更しない。

## 1. find-api

表示ループの `$member` を `$entry` に変更し、型付き `$Member` 引数との衝突を解消。第3回公開SDK `20261025-124012-1292d4c` の索引を使い、同じ `-Type Engine.Rendering.UiCanvas` の通常表示を比較、実署名を含むJSONを確認。旧SDKの正常表示と修正表示は一致。候補が実索引に存在することと通常／JSON署名の一致を既存検証へ追加。

## 2. selfcheck／正式評価

manifest v6（旧v5の原本とSHA256を `spec/eval-manifests/manifest-v5.json` に保存）。selfcheckは毎回現在のゲームを新製品へBuildし、正式のfrozen Runner/replayと同じ30秒監督で実行。GPU既定は正式の設定を継承。Build時間・製品SHA256・各caseのSimulation／SaveRestore／Capture／Dispose時間を記録し、timeoutでも進行stageと開始時刻を保存。正式にもBuild／Runner時間とhashを追加。**異なるmanifest版の結果は同一条件として比較しない。**

確認：既存の正式引数6条件成功。汎用fixtureの実Runner compile、成功・保存復元・Capture・Disposeの4stage、製品hash、正式GPU既定、31秒停止による30秒timeout／exit124と途中証拠を確認（item2-probe-v2/summary.json）。fixture初回のAOT非互換なJSON生成は修正し、新runで再実行。課題・replay・期待値・判定条件のhashはv5と同一。新LLM評価は起動していない。

## 3. 実ウィンドウ入力の共通化

`run-game.ps1 -Script <json> -Frames N` と共通window-script helperを追加。PIDのvisible Window検出／30秒起動待機／focus、意味キー・client pixel pointer操作、送信時刻、正常終了監督をlauncherへ集約。最終入力後N event-pump frameの同じ状態をowner-threadの `GameWindow.InspectState=game.Inspect` から取得し、receiptへJSONを記録。scene-window templateに既存LogicWorldのInspectを接続。既存Smokeと分離し、上限・検査は維持。契約／汎用JSONは docs/window-input.md。

確認：実GameWindowの汎用fixture Build（0 warning/error）、キーpressとpointer down各1、時刻付き4操作、5frame後Inspect、通常Dispose／exit0、Inspector未設定の具体的拒否を確認（item3-window/summary.json）。GPU描画は最終公開SDK smokeで確認する。
追記：Window表示から初回event pump開始までの準備完了handshakeを追加。GPU初期化中に送信しない。item3-window-readyで同じ主要確認を再実行し成功。

## 4. 短い独立入口

QUICKSTART.mdは3,172byte（6KiB以下）。getting-startedは27,513→14,943byteでv2の16,558byte以下。v3詳細をapi-authoring／sdk-location／physics-preview／text-input-preflight／physics-adjustment-guide／run-receiptsへ移動し、既存アンカーは短いリンクを保持。APIは削除せず、find-apiも新しい詳細ページへ誘導。生成READMEの先頭はQUICKSTARTのみを案内し、追記していた重複ガイドを外す。SDK exportにQUICKSTARTを追加。

確認：byte数とv2基点比較、生成README wrapperの入口と locator／manifest保持を確認（item4-docs.json）。最終通常SDK Buildは成功（artifacts/binary-sdk/burden-v4-final、export report 872c4ddc2bda4442856ae02f2f4d55f5）。公開SDKの生成／Build／実GPU smokeは下記の最終証拠へ記録する。


## 5. Text advice／物理診断

TextAssetException(advice) は元の完全なMessageと構造化Advice（必要幅／高さと再計測済み提案）を保持する。small-text例と独立API説明をこの書き方へ更新。既存APIの検査は維持。物理例外はWithContextでCode/causeの入れ子と同一フィールドの反復だけを除き、異なる局所値とprofileは残す。6箇所の再throwを接続し、guideリンクを独立ページへ向けた。

確認：Text51条件・native86/86全回収。物理の入力超過／遅い位置超過／角速度超過／36接触（上限32）を拒否し、tick/substep/body/actual/maximumを維持、全て失敗後のSave bytes一致。PhysicsPreviewとproduction Step一致・first-failure tick／旧World保持も確認。Codeとguideが各1回、causeの入れ子なし。既存launcher receipt7経路も成功。

## 統合と公開の証拠

ソース作業は5項目の独立commit。engineへ--no-ffで統合し、通常SDK Build成功後にorigin engineのみへ通常pushする。公開はengine worktreeで eng/publish-engine-sdk.ps1 -KeepStaging を実行する（削除禁止のためstaging保持）。

**公開SDK id・merge commit・生成ゲームBuild／GPU smokeの最終結果は、[publication.json](publication.json) と [final-checks.json](final-checks.json) に記録する。** これらは公開後にengine worktreeの本reportと同じdirectoryへ書く実行証拠であり、SDK sourceに事後の時刻を埋め込まない。

項目4の最初の通常SDK BuildはWindow fixtureが共有lock2本を意図せず変更したためgeneratorのlocked restoreでNU1004。2本は基点bytesへ復元し、fixtureはSDK DLL参照へ変更して再検証成功。初回runとBuildログは専用worktreeのartifacts/binary-sdk-export/b744eb56db894b9982e500648fbe3a91へ保持。制限やlocked検査を無効にしていない。元ファイルの混在改行も未変更行のbytesを維持した。

manifestはv6、旧v5 archiveは原本とSHA256一致。task.md／replay／期待値・正式30秒枠は変更なし。新LLM run、正式な制作成功率比較、NativeAOTゲーム実行、全Target／画質／性能の正式受入は未実施。

統合時の追加確認：timeoutの停止中stageも開始時刻から観測までの経過を正式／selfcheck共通で補完し、timingIncompleteを付ける。Runnerの途中checker.json原本は変更しない。timeout-stage-finalでSimulation約30秒とexit124、4stage成功経路を確認。
