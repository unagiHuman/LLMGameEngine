# エフェクトの確認の場 v1（`engine effect`）

2026-12-26。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Looking at one effect」。編集画面は作らない（ユーザーと合意）。設定は普通の JavaScript のファイルに書き、LLM は絵と数値を見て直す。

- `eng/binary-sdk/view-effect.ps1`：ゲームの隣に専用の製品 `.build/<名前>/js-effect` を持つ。C#・TypeScript・package・SDK が変わったときだけ作り直す。毎回 `src` を写し、写しの `index.html` だけを確認用のページに替える。
- `js/engine/effect.js`：確認用のページ。エフェクトを作り直しながら、大きさを測る、時刻ごとに描く、の順に動く。1/60 秒の固定の刻み。夜と昼は同じ状態を描く。ブラウザー向けの書き出しには入れない。
- 白飛び：エフェクトが 60 以上明るくした画素のうち、RGB すべてが 240 以上の割合。煙などの暗い部分は数えない。
- GPU の時間：1920x1080 で、エフェクトあり・なしの `gpuPageMs` の中央値の差。
- 未対応：画面全体の後処理（Bloom など）を通した絵、音。
