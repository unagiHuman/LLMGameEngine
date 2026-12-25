# 1 つの GLB を区画に分ける道具 v1

街や島が 1 つの `.glb`（`.gltf`）でできているとき、`World`（`spec/js-world-v1.md`）が読む区画の folder に分ける。実体は `tools/world/split.mjs`（Node 22 以降。追加の install は無い）。

```
engine split town.glb src\town            （SDK の split-world.ps1。-Size 64 -Far 2.5）
```
```js
const world = new World(scene, {distance: 160, farDistance: 760, nav, occlusion});
await world.open('./town/', new GLTFLoader());   // 区画の大きさ、build、far が決まる
await world.load(camera.position);
```

`world.build` を自分の関数で包めば、敵や扉を足せる：`const made = world.build; world.build = async (x, z, saved) => { const g = await made(x, z); … return g; }`（何も無い区画は null）。

## 分け方

- 物は、その箱の真ん中がある区画に丸ごと入る。区画より大きい mesh（地面、街全体で 1 つの建物の mesh）は、境目で三角形を切る。両側の角は同じ位置になる。
- 動く物（animation が動かす node とその下、骨の付いた mesh とその骨）は切らず、1 つの区画に丸ごと入る。animation は、その区画の `group.animations` に入る。
- 2 つ以上の区画で使う形（2 KB を超える物）と、画像は、1 つの file にして全区画で使う。読み込みでも、形・材質・texture は使う区画がある間 1 つだけ持つ。
- `directional` の光とカメラは区画に入れず、`common.glb` に入れて最初に置く（`world.common`）。点光源と、名前だけの空の node（出現位置など）は区画に入る。
- 名前と extras は残る（three.js の `userData`）。Blender の custom property で `occluder` や `navigation: false` を付ければ、そのまま `World` に伝わる。
- 遠景：`-Far`（m）より近い角を 1 つにまとめた簡単な形を、画像の色を平均した単色の面で作る。`-Far 0` で作らない。
- meshopt と Draco の圧縮は解いて書く。KTX2 と WebP の画像はそのまま。

出力は `world.json`、`<x>_<z>.glb`、`far/`、`images/`、`shared/`、`common.glb`。同じ folder へもう一度分けると、前の file は消える。ほかの物が入った folder は断る。

## 知らせ

止まる：`JS_SPLIT_FILE`、`JS_SPLIT_FOLDER`、`JS_SPLIT_SIZE`、`JS_SPLIT_FAR`、`JS_SPLIT_DRACO`、`JS_SPLIT_THREE`、`JS_SPLIT_NODE`、`JS_SPLIT_OPTION`。続ける：`JS_SPLIT_NOTE`（区画より大きいまま残した物、色を読めない画像、省いた材質の variants、中心から 4 km を超える世界）。読み込み側：`JS_WORLD_OPEN`、`JS_WORLD_LOADER`。

## 元と違う所

- 親子は、動く物の中を除いて無くなる（どの物も区画の直下に入る）。親の空の node は、extras がある物だけが残る。
- 切った mesh は、区画ごとに 1 つずつの mesh になる（同じ名前）。描画の回数は増える。
- 位置が変わるので、同じ平面に重なった面のちらつき方は変わる。
- 遠景に、半透明の材質、骨の付いた mesh、`-Far` より小さい物は出ない。画像の色を読めるのは PNG と JPEG だけ（KTX2・WebP は材質の色）。
- 圧縮を解くので file は大きくなる。file の数が多すぎるとき（itch.io は 1,000 個まで）は `-Size` を大きくする。

見本 `src/Samples.ThreeJs/js/pages/splittown`（`make.mjs` が街を作って分ける）、試験 `eng/verify-js-world-split.mjs`。
