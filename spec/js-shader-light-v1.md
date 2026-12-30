# js-three の自作シェーダーに場面の光を渡す v1（`js/engine/light.js`）

2026-12-30。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「The light of the scene in a shader of your own」、見本は `src/Samples.ThreeJs/js/pages/shaderlight`、検査は同じページの `?check=1`。

## 目的
灯り・影・`Bounce` は three.js の標準の材質だけに効き、`ShaderMaterial` は自分で書かないと光を受けない。作者（LLM を含む）が fragmentShader に `#include <engine_light>` と書き、`engineLight(place, facing)` を呼ぶだけで、標準の材質と同じ光になるようにする。

## 方式
- `ShaderChunk.engine_light` は読むたびに組み立てる（getter）。three.js 自身の `lights_pars_begin`・`shadowmap_pars_fragment`・`lights_lambert_pars_fragment`・`lights_fragment_*` をその場で読むので、`lamps.js`・`lamp-shadows.js`・`bounce.js`・`clouds.js` が足した文もそのまま入る。計算を二重に持たない。
- 中で定義する名前は全部 `engineLit_` を付けて、ページの `PI` や `pow2()` とぶつからないようにする。three.js の uniform の名前は変えない。`lamps.js`・`bounce.js`・`clouds.js` の uniform は、同じ値を `engineLit_` の付いた名前でも渡す。
- 頂点から渡される影の座標（varying）は、場所と影の行列から画素ごとに計算する。頂点シェーダーには何も要らない。
- `lights = true` と足りない uniform は、three.js がシェーダーの鍵を作る時（`customProgramCacheKey`、`lamps.js` が包んでいる所）に足す。

## 確認（2026-12-30、Mac M3 の窓と Chrome）
`MeshLambertMaterial` と同じ場面を比べる。環境光、太陽、灯り 5 個・70 個、絵付きのスポットライト、平行投影、影 4 方式、影付きの灯り 8 個、`Bounce`：差は最大 1 段。つや（`MeshStandardMaterial`、粗さ 0.4）は、丸い物のふちの 285 値が 6 段を超える（three.js が画素ごとの向きの変化で粗さを足すため）。

## 黙って違う所
- `RectAreaLight` と `scene.environment` の映り込みは無い（`MeshLambertMaterial` と同じ）。
- 頂点を動かすシェーダーの影は、`customDepthMaterial` が無ければ動かす前の形。

## 未確認
Windows、iPhone、書き出したブラウザ版（`publish-js-web.ps1` に 1 行足したが、この Mac では動かせない）。
