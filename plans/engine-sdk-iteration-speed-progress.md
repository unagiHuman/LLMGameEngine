# SDK試行時間の区切り1

## 2026-11-11：統合 I1／I2

3系統を統合し、GPU2 local window に package・device・driver を照合する明示 pipeline cache を接続。破損・不一致、失敗時の旧 owner／History 保持を CoreCLR／NativeAOT で確認した。Bの単回計測では旧／統合のロジック変更から撮影13.77／14.22秒、Shader変更から撮影48.35／45.13秒。生成ゲームのロジック変更では Scene key 不一致で再 Cook、Shader cache は全 hit だったが34.85秒。比較条件・負荷の欠測・失敗原本は共通rootの `artifacts/engine-speed-parts-integration/I2/report.md`、反映・公開は `I3/report.md` を参照。Scene identity と authoring／Build の短縮、WebGPU cache 総量管理は継続。

## 2026-11-11：区切り2c

browser-surfaceの通常Cookにゲーム所有 `.cache/shader` を接続し、nativeの既存互換 `ShaderCookCacheBudget` とWebGPUの既存内容hash cacheを利用する。完全世代の照合・Scene identity・既定上限は維持。WebGPU cacheには総容量／件数の自動退役がなく、Shader変更で増え得る。

新SDKの新規ゲームはカメラ操作のみ変更後、Scene差で新世代を作りながらnative 5 hit／WebGPU 7 hit、compiler起動0。再Build全体35.153秒、固定作者入力を使うwarm Cook単独7.152秒、cacheなしCook15.703秒。両者の27 fileは同byte。照明Shader変更時は各backendとも1 miss／compiler 1、変更後のcacheあり／なし出力も27 file同byte。両cacheの破損拒否、旧世代保持、WebGPU工具100条件と完全世代再利用の対象verifyを確認した。時間は並行作業中の単回値。詳細は共通rootの `artifacts/engine-sdk-iteration/stage2c/report.md`。engine merge・push・SDK公開なし。

## 2026-11-11：区切り2b

Cook再利用receiptにplan／scene／SDK／工具／環境／device等の要素別hashを追加し、不一致時に差分を表示する。新SDKから生成したbrowser-surfaceゲームはカメラ操作だけの変更後、Sceneのmotion identityが変わったと診断して安全に再Cookした。同じ作者入力を明示した別wrapperでは再利用、環境差の負例は値を表示せずhash差を診断した。区切り2の旧receiptには要素別hashがなく、その時の固定入力不一致は遡って特定できない。

motion identityはCook世代のscene.json／reload.jsonに依存し、実行時Historyにも関わるため固定・無視しなかった。SDK文書に既存ShaderCookCacheBudgetの明示例を追記し、Bコピーで2 MiBを指定した再Cookはpersistent 14 hit／compiler 0、4.515秒、coldとpackage hash一致。既定値は維持。

SDKの新しい配布入口は日常Build／check receiptを拒否し、ゲーム固有の完全監査とZIP後検証のadapterを両方必須とする。B既存scriptを実行するadapterは別途必要。実行証拠・失敗と設計案は共通rootの `artifacts/engine-sdk-iteration/stage2b/report.md`。engine merge、push、SDK公開はなし。

## 2026-11-11：区切り2の実装と残件

`codex/sdk-iteration` でpackage入口のRenderer初期化時間診断とdevice／driver／package別pipeline cache、browser-surface templateのcache path、標準SDK Cookの厳密一致時の世代再利用、出力衝突の案内、日常Build／checkと配布検証の区別を追加した。B診断コピーの実測はcacheなし撮影30.757秒、再利用3.133秒。cache破損・内容不一致の拒否、画像hash一致、資源回収、対象Renderer verifyを確認した。単回測定で他作業と同時のため参考値。

Bの独自Cookはdisk 13 hitと1つの1 MiB上限超過を確認した。Bの大きいDeviceBudgetとmaterial fieldは標準の作者出力／SDK Cookでは扱えず、Bに対する自動完全世代再利用は未達。別コピーのカメラ操作のみの変更では既存packageを手動指定してCookを省き、変更前後の撮影hash一致を確認したが、自動照合の証拠ではない。

新SDKから生成したbrowser-surfaceゲームの通常Buildは成功したが、ロジックだけの変更後もScene ownerのmotion identityが毎回変わり自動再利用は不成立。さらに固定したSceneを明示してもkey不一致で再Cookしたため、原因の切り分けと日常経路の確認が残る。状態履歴のidentity検査は緩めていない。SDKは検証用にworktree内へ作成し、engineへのmerge、push、SDK公開はしていない。詳細と失敗原本は共通rootの `artifacts/engine-sdk-iteration/stage2/report.md`。区切り3以降の判断は追加指示後。

2026-11-10。共通rootの `plans/engine-sdk-iteration-speed-workorder.md` に従い、`origin/engine` `ac8107c` 基点の `codex/sdk-iteration` で、Bソースの隔離コピーと公開SDK `20261107-015646-ac8107c` の計測・記録分析を実施した。Bの完全検証は初回1132.90秒／再実行1135.49秒で、両回integrity・CLI・audit成功、実入力9/9。ZIP検証は354.14／364.05秒で両回成功。Aの代表Build・撮影は合計9.49秒だが、BとはSceneと撮影時刻が異なる。

測定条件、失敗原本、工程内訳、5候補の効果と危険、未確認範囲は共通rootの `artifacts/engine-sdk-iteration/stage1/report.md`。単回測定でありOS／driver完全coldは制御していない。エンジン本体の変更、engineへのmerge、push、SDK公開は行わない。区切り2は追加指示を受けてから行う。
