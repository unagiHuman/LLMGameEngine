# 計算で作る炎・煙・爆発 v1（`engine bake`、`Film`）

2026-12-26。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Fire, smoke, explosions that look real」。

ノイズで揺らした形の数値調整では、白飛びは消えても炎らしくならなかった（ユーザー評価）。動きを流体として 1 回計算し、連番画像にして再生する。

- `tools/effect/bake.mjs`（Node、CPU の複数 thread）：3 次元の格子で、移流（MacCormack）、浮力、渦の補強、圧力（赤黒 SOR 36 往復）を解く。結果は thread の数によらず同じ。
  - 炎：燃料と空気の混ざり具合だけを運び、ちょうど燃える濃さの境目を光らせる。煙・爆発：熱と煙を別に運び、上からの光の届き方も焼き込む。
  - 赤：熱の平方根、緑：煙の濃さ、青：煙に届く光。炎は赤だけの 1 色の PNG。
  - 炎と煙は終わりを始めへ重ねて繰り返す。爆発は後半で消える。
- `js/engine/film.js`：直立した板をカメラへ向け、急な見下ろしでは寝かせる。隣の 2 コマを混ぜる。大きさの平方根に反比例して遅くなる。炎は時刻と左右を変えた 2 枚を重ねる。`Particles` の `film` は 1 粒ごとに寿命に沿って再生する。
- エンジン：画像からの `texImage2D` で `RED` と `RG`（three.js の `RedFormat`、`RGFormat`）を受け取る。
- 確認：`node eng/verify-js-film.mjs`。exe と Chrome の絵は平均差 0.01（255 段階）以下、最大 63。
- 未対応：横から見た別の姿（どの向きからも同じ絵）、地形や物を避ける煙、光源としての明るさ。実写との並べた比較はしていない。iPhone・Mac 未確認。
