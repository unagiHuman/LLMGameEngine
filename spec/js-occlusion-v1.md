# 隠れた物を描かない処理（オクルージョンカリング、three.js のゲーム・v1）

`js/engine/occlusion.js`。壁・家・丘の裏に完全に隠れる物を、描く命令ごと省く。ブラウザでも同じ手順で動く。

```js
import {Occlusion} from '../js/engine/occlusion.js';
const occlusion = new Occlusion(scene);
occlusion.add(hill);                              // 隠す物。Mesh か InstancedMesh
occlusion.add(house, {geometry: box});            // 細かい物には、内側に収まる簡単な形を渡す
// あとは普段どおり renderer.render(scene, camera)
```

## 方式

- 描く直前に、隠す形だけを CPU で 256×128 の深度の画へ描き、それを順に縮めた画（2×2 の最も遠い値、全 8 段）と、物を囲む箱か球を比べる。前の frame の結果を使わないので、カメラを急に振っても物が遅れて現れない。GPU の結果も待たない。
- 画の外周の 1 画素は画面の外に置き、物の範囲は 1 画素広げて調べる。判定に迷う物は描く。
- 省く対象は、three.js が視野で省く対象と同じ：`frustumCulled` が true の mesh。頂点を動かす shader の物は、普段どおり `boundingSphere` を広げるか `frustumCulled = false` にする（形より大きい `boundingSphere` はそのまま使う）。`depthTest: false` の材質、線・点・sprite は省かない。子は親と別に判定する。
- 影は省かない（隠れた物の影は見えることがある）。`InstancedLod` の影も同じ。
- `InstancedLod` は、同じ scene に `Occlusion` があれば自動で使う（1 個ごと、C# と JavaScript で同じ結果）。`trees.hidden` が省いた数。省いた分の三角形は `maxTriangles` の余りになる。
- 反射や鏡のように同じ scene を別のカメラで描く時は、そのカメラで調べ直す。`{camera}` を渡すと、そのカメラの描画だけに働く。

## 隠す形の決まり

- 見た目より**内側**に収める。はみ出すと、見えている物が消える。
- 表の面だけが隠す（`geometry` を渡さない時は、材質の `side` に従う）。中に入ったカメラからは隠さない。
- 透ける材質（`transparent`・`alphaTest`・`wireframe` など）は `JS_OCCLUSION_SEE_THROUGH` で止まる。透けない部分の形を `geometry` で渡す。`SkinnedMesh`・`BatchedMesh` も `geometry` が要る。
- shader で頂点が動く物を隠す形にしない。穴や窓は形に開けておく。約 1/250 画面より細いすき間は、ふさがって扱われることがある。
- 三角形の上限 `maxTriangles`（既定 20000）を超える時は、画面で大きい物から使う。小さい物（約 4 画素未満）は使わない。

## 確かめる

- `occlusion.stats`：直前の画の `tested`・`hidden`・`triangles`（隠す形）・`ms`。`occlusion.enabled = false` で止めて、絵が変わらないことを見る。`occlusion.hides(camera, box3)` は自分の物を調べる時に使う。
- 試験 `node eng/verify-js-occlusion.mjs`（光線と比べる）。見本 `src/Samples.ThreeJs/js/pages/town`（`?off=1` で無し、`?mode=check` は C# と JavaScript を毎コマ比べる、`?open=1` は何も隠れない時の費用）。

## 無いもの

自動での隠す形の生成、`three/webgpu` での確認、C#（`Engine.Three`）の入口、間に合わない読み込みとの連携。効くのは手前の物が奥を隠す場面（街、室内、谷）。海や草原では、隠す物を登録しない方が速い。

## 隠す物の状態（2026-12-26 の見直し）
- 隠す物として足した後に、材質が透ける・描かれない（`visible`・`transparent`・`alphaTest`・`depthWrite`・`colorWrite` など）状態になれば、その間は何も隠さない。`{geometry}` を渡した物は、mesh の材質がすべて `visible: false` の間だけ隠さない。
- 位置や index の attribute を別の物に差し替えても、数と version が同じでも、読み直す。
