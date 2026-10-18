# 観察・継続捕獲の実装検証

2026-10-18。[制作の経緯・製品・再実行](../../../plans/river-observation-loop-progress.md)、[操作／比較試遊契約](../../../spec/river-observation-loop-v1.md)。

`evidence.json` は元root保持、Sourceのbyte照合、各機能検査、Site反映のreceipt。`cpu-*`、`windows-*`、`wasm.json`、`node-host.json` は機械検査。`browser-ui.json` は実Chromeでの機能操作の確認であり、人が魚を理解したという評価ではない。回答のテキストは機能検査用。

`near.png` と `overview.png` は同Tick64の実1920×1080画像、`near-clear.png` は同じ近景で水だけを外した診断。Nativeの連番・全20比較画像は生artifact側、hashと条件は `native-capture-receipt.json`。`published-comparison.jpg` は本人限定Site反映後の実ページ。

水面の規則筋、魚体の見分けにくさ、単純な岸を残す。機能passedを自然な画質・面白さ・安定60FPSの認証としない。人の比較試遊は未実施。

巨大な入力テープと各frameの完全Stateは生artifactへ保持し、この保存物では省略した。元reportのpath・SHA-256・件数を併記し、画像hash一覧と結果は残す。
