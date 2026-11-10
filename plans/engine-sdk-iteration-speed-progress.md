# SDK試行時間の区切り1

## 2026-11-11：区切り2の実装と残件

`codex/sdk-iteration` でpackage入口のRenderer初期化時間診断とdevice／driver／package別pipeline cache、browser-surface templateのcache path、標準SDK Cookの厳密一致時の世代再利用、出力衝突の案内、日常Build／checkと配布検証の区別を追加した。B診断コピーの実測はcacheなし撮影30.757秒、再利用3.133秒。cache破損・内容不一致の拒否、画像hash一致、資源回収、対象Renderer verifyを確認した。単回測定で他作業と同時のため参考値。

Bの独自Cookはdisk 13 hitと1つの1 MiB上限超過を確認した。Bの大きいDeviceBudgetとmaterial fieldは標準の作者出力／SDK Cookでは扱えず、Bに対する自動完全世代再利用は未達。別コピーのカメラ操作のみの変更では既存packageを手動指定してCookを省き、変更前後の撮影hash一致を確認したが、自動照合の証拠ではない。

新SDKから生成したbrowser-surfaceゲームの通常Buildは成功したが、ロジックだけの変更後もScene ownerのmotion identityが毎回変わり自動再利用は不成立。さらに固定したSceneを明示してもkey不一致で再Cookしたため、原因の切り分けと日常経路の確認が残る。状態履歴のidentity検査は緩めていない。SDKは検証用にworktree内へ作成し、engineへのmerge、push、SDK公開はしていない。詳細と失敗原本は共通rootの `artifacts/engine-sdk-iteration/stage2/report.md`。区切り3以降の判断は追加指示後。

2026-11-10。共通rootの `plans/engine-sdk-iteration-speed-workorder.md` に従い、`origin/engine` `ac8107c` 基点の `codex/sdk-iteration` で、Bソースの隔離コピーと公開SDK `20261107-015646-ac8107c` の計測・記録分析を実施した。Bの完全検証は初回1132.90秒／再実行1135.49秒で、両回integrity・CLI・audit成功、実入力9/9。ZIP検証は354.14／364.05秒で両回成功。Aの代表Build・撮影は合計9.49秒だが、BとはSceneと撮影時刻が異なる。

測定条件、失敗原本、工程内訳、5候補の効果と危険、未確認範囲は共通rootの `artifacts/engine-sdk-iteration/stage1/report.md`。単回測定でありOS／driver完全coldは制御していない。エンジン本体の変更、engineへのmerge、push、SDK公開は行わない。区切り2は追加指示を受けてから行う。
