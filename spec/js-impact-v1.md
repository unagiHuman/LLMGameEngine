# js-three の軌跡・着弾・跡・カメラの揺れ v1（`js/engine/impact.js`）

2026-12-26。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Sword trails, bullets, hits, marks, a shaking camera」、見本は `src/Samples.ThreeJs/js/pages/impacts`。

## 方式
- **Trail**：対象の 2 点（刃）または 1 点（線）の世界座標を毎フレーム記録し、時刻つきの Hermite 曲線で補間して帯にする。1 フレームに 25 度回っても弧の誤差は 1.2 % 以内。記録の間隔は 1/125 秒か寿命の 1/240 の長い方で、最新の 1 点だけは対象と一緒に動く。帯は毎フレーム作り直して全部送る。
- 対象が見えないか、同じ scene に無いときは何も残さない。見えたまま飛ぶときは `cut()`。`end()` は薄れた後に自分を外して解放する。
- **Marks**：当たった mesh の三角形を、跡の箱（縦横は大きさ、奥行きは大きさの 0.7 倍）で切り出す。面の傾きが約 75 度を超えるものは除く。当たった mesh だけで足りないときは、同じ親の mesh と InstancedMesh の他の個体も調べる。切り出した片ごとに物を覚え、動いたら書き直す。skin のある mesh は、当たった三角形の近くだけを今の姿勢で切り、最も重い bone に付ける。
- 跡は「下の色 × 2 × 値」で重ねる（0.5 が変化なし）。影や光は下の面のまま。
- **Shake**：`camera.updateMatrix` を包み、行列にだけ揺れを掛ける。`position` と `rotation` は変わらない。`matrixAutoUpdate = false` のカメラは拒む。
- **Impacts**：種類ごとに `Particles`・`Marks` を最初から scene に置く。種類は引数、当たった物とその親の `userData.surface`、`kind` の順で決める。知らない名前は `IMPACT_KIND`。`film` を渡すと、爆発の火の玉と煙を `engine bake explosion` のフィルムにする。

## 同時に直したもの
`Particles` のフィルムと連番画像（`film`、`frames`）：コマ番号が整数に重なると、画素ごとの誤差で隣のコマや最小の mip が混ざり、しま模様が出た。1/64 コマに丸める。

## 確認
`node eng/verify-js-impact.mjs`。画面は impacts の `?view=blade&only=blade&at=1.02`、`?view=walls&only=guns&at=1.5&day=1`、`?view=near`、`?view=wheel`、`?view=boom&only=boom&at=.65`、`&film=`（自分で作ったフィルム）。

## 対象外
熱や衝撃波による画面のゆがみ、BatchedMesh の面に沿う跡（平らな板になる）、関節の曲がりに沿って曲がる跡、WebGPURenderer。
