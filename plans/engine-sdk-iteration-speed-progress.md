# SDK試行時間の区切り1

2026-11-10。共通rootの `plans/engine-sdk-iteration-speed-workorder.md` に従い、`origin/engine` `ac8107c` 基点の `codex/sdk-iteration` で、Bソースの隔離コピーと公開SDK `20261107-015646-ac8107c` の計測・記録分析を実施した。Bの完全検証は初回1132.90秒／再実行1135.49秒で、両回integrity・CLI・audit成功、実入力9/9。ZIP検証は354.14／364.05秒で両回成功。Aの代表Build・撮影は合計9.49秒だが、BとはSceneと撮影時刻が異なる。

測定条件、失敗原本、工程内訳、5候補の効果と危険、未確認範囲は共通rootの `artifacts/engine-sdk-iteration/stage1/report.md`。単回測定でありOS／driver完全coldは制御していない。エンジン本体の変更、engineへのmerge、push、SDK公開は行わない。区切り2は追加指示を受けてから行う。
