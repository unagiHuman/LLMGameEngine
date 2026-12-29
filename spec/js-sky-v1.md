# js-three の空・時刻・天気 v1（`sky.js`）

2026-12-28。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「The sky, time of day and weather」、見本は `src/Samples.ThreeJs/js/pages/land`（`?time=`、`?weather=`）。

## 方式
- **空の色**：空気中の散乱（Rayleigh・Mie・ozone）を CPU で 64×32 の表にする。太陽の高さが変わった時だけ作り直す。
- **光**：太陽か月の `DirectionalLight` 1 つと `HemisphereLight`、`FogExp2`。どれも同じ表から出すので、空と地面と霧の色が合う。影の範囲はカメラの前を、影の画素の単位で動く。
- **暗さへの慣れ**（`adapt`）：全部の光を同じ倍率（1〜14）で明るくする。実際の明るさの比ではない。
- **天気**：雲・雨・雪・霧・風・雷の 6 つの数。地面の濡れと雪は時間をかけて増減し、同じ scene の `Terrain` へ毎 frame 渡す。
- **雨・雪**：カメラの周りの箱の中を GPU で繰り返す。

## 確認
- `node eng/verify-js-sky.mjs`：太陽の高さと方角、1 日の光の連続性、天気の移り変わり、濡れと雪、屋根、雷、決定性（GPU なし）。

## 黙って違う所・無い物
- `setShelter()` に渡していない屋根は、雨が通り抜ける。箱で判定する（16 個まで）。
- 虹は無い。中を飛べる雲・谷の霧・雲の影は `volumetric: true`（[js-clouds-v1.md](js-clouds-v1.md)）。既定は平らな雲。月の高さは簡略化した式。
- 夜は `adapt` により、実際より明るく見せる。
- 画質は未受理。

