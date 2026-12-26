# 広い世界の分割読み込み（js-three）v1

three.js のゲームで、カメラの周りの区画だけを作り、離れた区画のメモリを返す。実体は `src/Engine.Js.Game/js/world.js`（JavaScript だけ。ブラウザーでも同じ物が動く）。

```js
import {World} from '../js/engine/world.js';
const world = new World(scene, {size: 64, distance: 200, farDistance: 600, nav, occlusion});
world.build = async (x, z, saved) => group;   // 区画の中心が (0, 0, 0)。中身は普通の three.js
world.far = (x, z) => mesh;                   // 任意：遠くの代わりの形
world.save = (group, x, z) => data;           // 任意：捨てる前に残す値（JSON にできる物）。次の build の saved に来る
world.entered = world.left = (group, x, z) => {}; // 任意：床までそろった時、離れる時
world.keep(material, geometry);               // 区画の間で共有し、返さない物
await world.load(camera.position, (done, all) => {});  // 始める前。瞬間移動の前にも
world.update(camera);                         // 毎コマ、render の前
```

## 決まり

- 区画 `(x, z)` は `x * size, z * size` を中心とする正方形。その端までの水平距離が `distance` 以下なら作る。捨てるのは `size * 0.4` だけ余分に離れてから（境目の往復で作り直さない）。
- 作る順は近い順。カメラの前を後ろより先にする。同時に作るのは `builds`（2）個（`load` の間は 16 個）。
- できた区画は、行列、texture、形、shader の順に 1 つずつ GPU へ送り、全部そろってから scene に入る。送る・捨てる・床を作る作業は 1 コマ合計 `budget`（3 ms）まで。1 つの作業（大きな texture 1 枚など）は途中で切れないので、その分は超える。
- 捨てるとき、その区画だけが使っていた geometry・material・texture・InstancedMesh を `dispose` する。他の区画も使っている物は、使う区画が無くなるまで残る。`keep` した物は残る。three.js の shader は、次の区画のために残す。
- `dispose` は世界の終わり。`load`・`open`・`build` の途中でもよく、後から届いた物はその場で返す。その後の `update` は何もしない。`open` で入れた共通の物（`common`）と、次の区画のために取っておいた shader の数も返す。`open` をやり直すと、前の `common` は外して捨てる。
- `nav`（`navigation.js`）：区画の床を少しずつ作る。道を選び直すのは、作り直した所を通る人だけ。歩かせない物は `userData.navigation = false`。
- `occlusion`（`occlusion.js`）：`userData.occluder = true`（自分の形）または隠す形の geometry を付けた mesh を登録し、捨てるとき外す。
- 区画の中の `InstancedLod` の `update` は world が毎コマ呼ぶ。
- `toJSON` / `fromJSON`：保存した値の全部。セーブデータへそのまま入れられる。`rebuild(x, z)`：作り直す。`at(place)`：その場所の区画。`stats`：数と時間。

## 診断

`JS_WORLD_SCENE`、`JS_WORLD_SETTING`、`JS_WORLD_BUILD`（build が無い、失敗した、Object3D 以外を返した。3 秒おきに 3 回まで試し、他の区画は続ける）、`JS_WORLD_SLOW_BUILD`（build が 30 ms を超えて止めた。1 度だけ知らせる）。

## 含まない物

- `build` の中の重い計算の分割。`await` で区切るか Worker に回す。
- （1 つの大きな GLB を分ける道具は別にある：`spec/js-world-split-v1.md`。）
- 高さ方向の区画、大きさの違う区画、原点の移動（数 km を超えると float の誤差が出る）。
- 区画をまたいで歩く者の管理。区画と一緒に消すか残すかは `entered` / `left` に書く。
- `three/webgpu`：区画の出入りは同じ。GPU へ少しずつ送る作業はせず、最初に描くコマで送る。

見本 `src/Samples.ThreeJs/js/pages/bigtown`、試験 `eng/verify-js-world.mjs`。
