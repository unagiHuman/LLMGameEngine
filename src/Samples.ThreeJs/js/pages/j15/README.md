# J15：普通に書いた three.js の重さを測る page

`src/` は js-three の template で作ったゲーム（`new-game.ps1 -Template js-three`）の `src/` にそのまま置いて使う（`index.html` の importmap はゲームの `node_modules/three` を指す）。この folder の中からは開かない。

- `src/index.js`：場面 A〜D（`?scene=A&n=10000`）。three.js の普通の書き方（物 1 個に `Mesh` 1 個、`animate()` で動かす）。
- `src/measure.js`：`?stats=1` の時だけ読む。three.js は変えず、page の側で `updateMatrixWorld`・一覧・並べ替え・発行を包んで時間を取る。`count=1`（WebGL の呼び出しの数）、`probe=glcost`（呼び出し 1 回の費用）、`probe=nogl`（物ごとの 3 つの呼び出しを空に）、`probe=profile`（engine の CPU profile、未完）。
- `measure/`：engine（`Samples.ThreeJs page-stats --query`）と Chrome（puppeteer）を交互に測る script。`run.sh`・`main.sh`・`phase2.sh`〜`phase5.sh`、集計の `table.py`・`estimate.py`・`profile.py`。path はこの PC の物。
- 結果と報告：`artifacts/js-j15/report.md`（commit していない）。
