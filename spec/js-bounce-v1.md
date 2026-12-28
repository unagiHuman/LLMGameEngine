# js-three の照り返しの光 v1（`js/engine/bounce.js`）

2026-12-29。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Light that surfaces give back: Bounce」、見本は `src/Samples.ThreeJs/js/pages/bounce`（`?view=room|lamp|kinds|house|in|garden`）、検査は `eng/verify-js-bounce.mjs`。

## 方式
- 場面の中に点の格子を置き、点ごとに 100 本の光線を飛ばす。当たった面の色・光る色・光源（影の光線つき）・そこへ届いている照り返し（前の回の格子から読む）を集め、向きごとの放射照度と、向きごとの距離の平均・二乗平均を持つ（DDGI の形）。
- 光線の向きは 16 組。点は見るたびに次の組を使い、平均する。乱数は使わず、同じ手順なら同じ結果になる。
- 計算は `js/bounce-solve.js` に 1 度書き、`eng/make-bounce-cs.mjs` が `JsBounceSolve.cs` を作る。exe では描画の裏で複数スレッドが計算し、次の `update()` で受け取る。同じ `budget` なら exe とブラウザの数値は同じ。
- 物は「形ごとの三角形の木」と「物の木」の 2 段。テクスチャは 32×32 に縮めて GPU から読み戻す。
- 三次元の格子は半端な位置（升目の .381）に置く。壁や床は切りのよい数に立つので、点が面の上に乗るのを避ける。物の中に入った点は外へ動かし、出られなければ使わない。
- 場面が `points` に収まれば全体を覆い、収まらなければ 2 m 間隔でカメラに付いて動く。残った点は計算し直さない。
- 材質は `ShaderChunk` の間接光の所で、平らな光（ambient・hemisphere・probe・environment の拡散分）を格子の値に置き換える。`new Bounce` を作るまで `ShaderChunk` は変えない。印（`defines.ENGINE_BOUNCE`）の付いた材質だけが使う。テクスチャは 1 枚（`DataArrayTexture`、half float、256 点で 1 層）。
- 反射は、照り返しと平らな光の比で暗くする。
- 明るさの単位は three.js と同じ。開けた空の下の床は、three.js の hemisphere と同じ値になる。

## 黙って違う所・無い物
- `MeshPhong`・`MeshLambert`・`MeshToon` も `scene.environment` の光を受ける（three.js では受けない）。
- 光源の減衰 `decay` は 0.5 刻みに丸めて計算する。
- 同じ向き・同じ強さの平行光源は 1 つと数える（CSM の分割のため）。
- 植物（`InstancedLod`）・水・人物・`BatchedMesh`・`RectAreaLight` は光を返さない。動いている物も、止まって半秒たつまで同じ。
- 自分で書いた `ShaderMaterial` は照り返しを受けない。光線には灰色に見える。
- 材質 1 つにつきテクスチャの口を 1 つ使う。

## 未受理・未確認
- 光の変化が 9 割届くまで、部屋（2,640 点）で exe は 77 回の `update()`（1.3 秒）、ブラウザは 816 回（14 秒）。ブラウザは画面と同じスレッドで計算するため。Worker へ移すのは残件。
- 画質は未受理。点の間隔より細かい陰は出ない。奥の壁に格子の模様がわずかに見える。
- Mac・iPhone は未確認。
