# js-three の粒子 v1（`js/engine/particles.js`）

2026-12-26。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Fire, smoke, sparks, rain」、見本は `src/Samples.ThreeJs/js/pages/campsite`。

## 方式
- 粒子の位置は、生まれたときの値と年齢だけで決まる式（重力・抵抗・風は厳密解、揺れは正弦の和、着地と跳ね返りは最大 4 回）。頂点シェーダーが計算し、JavaScript は生まれた粒子と、消えた所へ移した粒子だけを送る。
- 1 粒子 20 個の float を、1 つの InstancedInterleavedBuffer に置く。足りなくなると倍にする（`max` まで）。
- JavaScript の `positionOf()` はシェーダーの `FLIGHT` と同じ式。**片方を変えたらもう片方も変える**。campsite の `?check=1` が画素の重心で比べる。
- 着地の時刻は生まれたときに求める（24 区間で符号の変化を探し、二分する）。地面に着く粒子は、高さ方向の揺れを受けない。
- 風・重力・抵抗が変わると、今の位置と速さから飛び直す。跳ねている途中の粒子は、次の接地で `onLand` がもう一度呼ばれる。
- `sort` は前の絵のカメラ（または `update` に渡したカメラ）で奥から並べ、前と違う粒子が入る場所から場所までだけを書いて送る。
- 時刻が 2000 秒を超えると、揺れの周期（20π 秒）の倍数だけ戻す。float の精度を保つため。
- 色は掛け済みアルファ。`glow` で加算と通常の間を選ぶ。

## 確認
`node eng/verify-js-particles.mjs`。画面は campsite の `?at=3`、`&day=1&rain=1`、`&check=1`、`&depth=1`、`&only=many&count=20000`。

## 対象外
物との衝突、粒子の影、粒子による照明、編集画面（軌跡は [impact](js-impact-v1.md)）、`logarithmicDepthBuffer` での `depth`、WebGPURenderer。
