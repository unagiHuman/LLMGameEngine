# 負担軽減 v4

基点 engine `005a37b`。作業指示の1〜5を順に実施し、各項目を独立commitする。課題・replay・期待値・正式30秒枠は変更しない。

## 1. find-api

表示ループの `$member` を `$entry` に変更し、型付き `$Member` 引数との衝突を解消。第3回公開SDK `20261025-124012-1292d4c` の索引を使い、同じ `-Type Engine.Rendering.UiCanvas` の通常表示を比較、実署名を含むJSONを確認。旧SDKの正常表示と修正表示は一致。候補が実索引に存在することと通常／JSON署名の一致を既存検証へ追加。

## 2. selfcheck／正式評価

manifest v6（旧v5の原本とSHA256を `spec/eval-manifests/manifest-v5.json` に保存）。selfcheckは毎回現在のゲームを新製品へBuildし、正式のfrozen Runner/replayと同じ30秒監督で実行。GPU既定は正式の設定を継承。Build時間・製品SHA256・各caseのSimulation／SaveRestore／Capture／Dispose時間を記録し、timeoutでも進行stageと開始時刻を保存。正式にもBuild／Runner時間とhashを追加。**異なるmanifest版の結果は同一条件として比較しない。**

確認：既存の正式引数6条件成功。汎用fixtureの実Runner compile、成功・保存復元・Capture・Disposeの4stage、製品hash、正式GPU既定、31秒停止による30秒timeout／exit124と途中証拠を確認（item2-probe-v2/summary.json）。fixture初回のAOT非互換なJSON生成は修正し、新runで再実行。課題・replay・期待値・判定条件のhashはv5と同一。新LLM評価は起動していない。
