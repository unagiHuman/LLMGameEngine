# js-three の画面のゆがみ v1（`js/engine/distort.js`）

2026-12-27。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Hot air, shock waves, shields」、見本は `src/Samples.ThreeJs/js/pages/haze`。

## 方式
- **背景の写し**：ゆがむ物の `onBeforeRender` で `behind()` がそれまでに描いた絵を写す。canvas は `copyFramebufferToTexture`、描画先（`EffectComposer` など）は同じ形式の描画先へ `blitFramebuffer`（多標本はここでまとまる）。後処理の pass や順番の指定は要らない。
- **共有**：同じ `render()` の中で、ゆがむだけの物が続く間は 1 枚を使い回す。`renderer.info.render` の frame と draw の数で、間に別の物が描かれたかを知る。色を持つ `DistortionMaterial` の後は、材質が違えば写し直す（次の物に消されないため）。
- **色**：写しは canvas なら tone mapping と sRGB の後、描画先ならその値のまま。だから変換せずに書き戻す。アルファは変えない。
- **ずれの量**は世界の長さ（m）で決め、投影行列で画面の割合に直す。遠いほど小さい。画面分割では自分の viewport の外を見ない。
- **Heat**：カメラを向く直立の板 1 枚に、上へ流れる 2 段の雑音。`Film` の `heat` は同じ物を炎の大きさに合わせて子に持つ。
- **DistortionMaterial**：物の座標の 3 次元の雑音、面の傾き（`lens`）、縁の光、`hit()` の輪（同時に 4 つ）。両面は裏を先に描く（`forceSinglePass: false`）。skin・morph・instance・batch に対応。
- **Particles の `distort`**：形ごとのずれ（`ring` は衝撃波、`dot` は水滴、`map` は法線マップ、ほかは揺らぎ）。`ring` は球の手前の面とみなし、見た目を変えずにカメラ側へ寄せるので、地面で半分に切れない。`renderOrder` は 900（炎や煙もゆがむ）。

## 確認
`node eng/verify-js-distort.mjs`。画面は haze の `?at=.62`、`?view=fire|shield|pool|boom|ghost`、`?composer=1`、`?split=1`、`?log=1`、`?more=1`（実行ファイルと Chrome の差は輪郭だけ）。1080p で全部を載せた画面（写し 4 回）の GPU は約 1 ms、メモリは 8 MB 増。

## 対象外
重なったゆがみの足し算（手前だけが見える）、ぼかし、手前の物の縁の写り込みの除去（`Particles` に `depth` を渡したときだけ防ぐ）、水面の波・泡・反射、WebGPURenderer。Mac・iPhone は未確認。
