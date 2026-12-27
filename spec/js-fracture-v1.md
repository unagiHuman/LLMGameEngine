# js-three の壊れる物 v1（2026-12-27）

`../js/engine/fracture.js` の `Breakable`。木箱・壁・ガラス・壺などの mesh が、当たった所から破片に分かれ、転がって積もる。物理の library も、分けて作った model も要らない。使い方は SDK の `docs/js-backend.md`「Things that break」。

## 書き方の約束

- three.js の mesh か group をそのまま渡し、当たったら `break({at, push})`、毎 frame `update(秒)`。壊れ方は `like`（`stone`・`wood`・`glass`）、無ければ `userData.surface`。
- 1 つずつ書いてよい。同じ scene の破片は 1 つの計算にまとめ、1 つの物の破片は材質ごとに 1 回で描く（破片 1 つに骨 1 本の `SkinnedMesh`）。同じ形・同じ大きさの物は破片の形を共有する。

## 切り方（`fracture-cut.js`）

- mesh を頂点の位置でつなぎ、閉じた立体にする。閉じていない皮（板・壺）は厚みを足す。種の点の Voronoi の領域ごとに切り、切り口をふさぎ、つながらない所は別の破片にする。
- 種の点は決まった乱数（`seed`）。`wood` は長い辺の向きに伸ばし、`glass` は当たった所を中心に放射と輪に並べる。
- 切り口の uv は、表面の絵と同じ縮尺の平面投影。

## 計算（`fracture-solve.js`）

- 破片は凸の立体として扱う（点と面は 16 まで）。1 秒 240 step。触れている所は frame に 1 度だけ探し、押す力は次の frame へ引き継ぐ。
- 0.5 秒のあいだ 1 cm より動かなければ眠る（3 秒を過ぎると、この幅を少しずつ広げる）。0.15 m/s より速く当たられるか、乗っている物が変わると起きる。
- `level` の動く物は、その frame の動きの速さで破片を押す。
- `reach` で残った破片は動かない。`fixed` から隣どうしでたどれない破片は落ちる。
- 押し出された破片は、0.25 秒だけ残った破片と当たらない。切り口が斜めなので、当てると穴の中に挟まって止まる。
- 数値：`fracture-solve.js` が原本。`JsFractureSolve.cs` は `eng/make-fracture-cs.mjs` が作る（`--check` で一致を確かめる）。exe の C# と JavaScript は最後の 1 bit まで同じ。

## 確認

- `node eng/verify-js-fracture.mjs`：23 項目（形と体積、止まるまで、めり込み、穴と支え、fps による差、動く物、間違いの知らせ）。GPU 不要。
- 見本 `src/Samples.ThreeJs/js/pages/breaking`（`?view=`、`?at=`、`?crowd=`、`?live=1`、`?js=1`）。

## 対象外

破片がさらに割れること、破片から `cannon-es`・`Ragdoll`・`Cloth`・人への力、skin や instance の mesh、morph target、曲がる金属、支えが足りずに倒れる壁、`WebGPURenderer`。
