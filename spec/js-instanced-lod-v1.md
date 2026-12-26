# 大量の物の描き分けと、解像度の自動調整（three.js のゲーム・v1）

## InstancedLod（`js/engine/instances.js`）

木・草・岩・サンゴのように同じ物を大量に置く時、カメラに写る物だけを、画面での大きさに合った細かさで描く。
選ぶ計算は C#（`Engine.Js.Game/JsInstances.cs`）で動く。C# の無い環境（ブラウザ）では、同じ手順の JavaScript が動き、同じ結果になる。

```js
import {InstancedLod} from '../js/engine/instances.js';
const trees = new InstancedLod(20000, [
  {geometry: near, material, pixels: 60},      // 画面での半径が 60 CSS px 以上
  {geometry: middle, material, pixels: 15},
  {geometry: far, material, pixels: 1},        // 1 px 未満は描かない（0 なら常に描く）
], {maxDistance: 300, shadow: {level: 2, distance: 40}, colors: true});
trees.setMatrixAt(i, matrix); trees.setColorAt(i, color);   // InstancedMesh と同じ。needsUpdate は要らない
scene.add(trees);
// 毎コマ、カメラを動かした後、renderer.render の前
trees.update(camera, renderer);
```

| 指定 | 意味 |
| --- | --- |
| `maxDistance` | これより遠い物は描かない |
| `maxTriangles` | 三角形の上限。足りない時は遠い物から粗くする。物は消さないので、全部を最も粗くしても足りない時は上限を超える |
| `shadow: {level, distance, depthMaterial, distanceMaterial}` | 影だけに描く。カメラに写らない物の影も出る。`level` の形の影になる（本体の細かさとは別） |
| `colors: true` | `setColorAt` を使う |
| `attributes: {名前: 個数}` | 材質の shader が読む、1 個ごとの値。`setAttributeAt(i, 名前, ...値)` |
| `margin` | 頂点を動かす shader のための余裕（元の形の単位） |
| `native: false` | JavaScript で選ぶ（比較用） |

- `meshes[level]` は `InstancedMesh`。`receiveShadow` や `renderOrder` はここに指定する。
- `setVisibleAt(i, bool)`。当たり判定は `indexOf(raycast の結果)` で元の番号が分かる（描いている物にだけ当たる）。
- 壁や丘の裏の物を省くには、scene に `Occlusion`（[js-occlusion-v1](js-occlusion-v1.md)）を置く。
- 近い物から順に描く。半透明の重なり順には向かない。
- 細かさの切り替えは、行き来でちらつかないよう 13 % の幅を持つ。切り替えを徐々に混ぜる機能は無い。
- group の移動・回転・均一な拡大に対応。均一でない拡大は、1 個ごとの行列で行う。
- 1 つの物を動かしても、全部を測り直して送り直す。全部が毎コマ動く物には向かない（`Engine.Js.Ecs.Fast` を使う）。
- 誤った指定は `JS_INSTANCED_LOD_*` で止まる。

GPU の置き場は、段ごとに「いま描く数の 1.25 倍」（最少 256 個）で取り、足りなくなったら取り直す。数の計算に使う配列は全数分の広さだが、書かない所は実メモリを使わない。
色・属性・表示の有無だけを変えた時は、球の測り直しをしない（`input[25]`：1 = 行列、2 = 色と属性、4 = 表示の有無。足して入れる）。

確認：`node eng/verify-js-instances.mjs`（three.js の frustum・行列・raycast と比べる）、見本 `src/Samples.ThreeJs/js/pages/forest`（`?mode=check` は C# と JavaScript を毎コマ比べる）。

## 解像度の自動調整（`JsScreenGameOptions.LeastPixelRatio`）

`JsScreenGame`（iPhone）で、GPU が原因でコマが遅れた時だけ、描く画素を減らす。既定は 0（使わない）。

```csharp
protected override JsScreenGameOptions Options => base.Options with { LeastPixelRatio = 1 };   // 1 ポイントあたり 2 → 最少 1 画素
```

- ページには、ブラウザと同じ形で伝わる。`devicePixelRatio` が変わり、`resize` が起きる。ページは `resize` で
  `renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight)` を呼ぶ。後処理の画像の大きさも同じ所で変える。
- 従わないページは変わらず、`JS_SCREEN_RESOLUTION_IGNORED` を一度出して、調整を止める。
- HTML の文字とボタンは、元の解像度のまま。
- 下げる条件は、1 秒の間に「コマが遅れた」と「GPU 時間が 1 コマの 8 割を超えた」の両方。暇な GPU は遅く動くので、GPU 時間だけでは判断しない。スクリプトが遅い時は下げない。
- 余裕が 10 秒続くと 1 段（最大の 1/12）戻す。戻してすぐまた遅れたら、次に戻すまでの時間を倍にする（最長 160 秒）。
- 窓で動く `JsGame`（Windows・Mac）には無い。

## 少ない画素で描いて、くっきり拡大する（`JsGameOptions.Upscale`）

ページは普通の three.js のまま、描く画素だけを減らす。拡大はエンジンが、ページの絵を画面へ写す時に行う。既定は `Linear`（これまでと同じ、均等に伸ばす）。

```csharp
using Engine.Rendering.WebGL2;
// iPhone：1 ポイントあたり 1.5 画素で描き、画面の 3 画素へ拡大する
protected override JsScreenGameOptions Options => base.Options with { PixelRatio = 1.5, Game = new() { Upscale = CanvasUpscale.Fsr1 } };
// 窓（Mac・Windows）
JsGame.Run(args, new() { Upscale = CanvasUpscale.Fsr1 });   // ページは renderer.setPixelRatio(devicePixelRatio / 2)
```

- 方式は AMD FidelityFX Super Resolution 1（輪郭に沿って拡大する EASU と、くっきりさせる RCAS）。動きの情報も、前のコマも使わない。ページは何も渡さない。
- `UpscaleSharpness`（0〜1、既定 0.8）：くっきりさせる強さ。細い物がちらつく時は下げる。
- HTML の文字とボタンは、画面の画素のまま描く。`LeastPixelRatio` と一緒に使える（下がるのはページの絵だけ）。
- ページの絵は仕上がった色（トーンマップ済みの sRGB、three.js の既定の出力）であること。拡大は縦横 2 倍まで。それ以上も動くが、ぼやける。
- 細すぎて描かれなかった物は戻らない。ページが自分で付けた粒子のノイズは、くっきりさせる時に強く見える。
- ページの絵が画面と同じ大きさか、それより大きければ、何もしない。
- シェーダーは `Engine.Rendering.WebGL2.dll` の中にある。ゲームが集めたり、同梱したりする物はない。直した時は `eng/build-canvas-upscale.sh`（`--check` は比べるだけ）。

Mac の道具では、環境変数 `UPSCALE=fsr1`（`fsr1:0.5` は強さ付き）で、自分の C# を持たないゲームにも試せる。

## 動いていない物の行列を省く（`js/engine/matrices.js`）

three.js は、描くたびに全部の物の `matrix` と `matrixWorld` を計算し直す。JIT の無い iPhone では、これが重い。
次の 1 行で、位置・向き・大きさと親が前と同じ物の計算を省く。計算は three.js の関数のままなので、結果は最後のビットまで同じになる。

```js
import {skipStillObjects} from '../js/engine/matrices.js';
skipStillObjects(THREE.Object3D);                  // ページで 1 回
skipStillObjects(THREE.Object3D, {check: true});   // 省かずに確かめ、違いがあれば JS_STILL_MATRIX_WRITTEN で名前を出して直す
```

- 呼ばないページは、これまでと同じ動き。
- three.js と違う所：`matrixAutoUpdate` が true のまま `matrix` や `matrixWorld` を直接書き換えると、その物か親が動くまで書いた値が残る（three.js は次の描画で元へ戻す）。直接書く物は `matrixAutoUpdate = false` にする。その物は three.js と同じ手順で扱う。
- `updateMatrix` や `updateMatrixWorld` を上書きした物も、three.js と同じ手順で扱う。

確認：`node eng/verify-js-reuse.mjs`。
