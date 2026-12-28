# js-three の空気の中で見える光 v1（`js/engine/volumetric.js`）

2026-12-28。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Light in the air: VolumetricLight」、見本は `src/Samples.ThreeJs/js/pages/volumetric`（`?view=sun|torch|fire|mist|all`）、検査は `eng/verify-js-volumetric.mjs`。

## 方式
- 場面を、奥行きのテクスチャが付いた描画先（half float、4 サンプル）へ 1 度描く。
- 光 1 つごとに、半分の大きさの画面で視線をたどり、散乱した光を足す。太陽は等間隔、スポットライトと点光源は光源の近くに多く点を置く（equiangular）。スポットライトは円すいの内側だけをたどる。
- 影は three.js が作った影の絵を読む（点光源は 6 面を並べた配置、VSM は平均の深さ）。影の絵の外は、地面と同じく光が当たる物とみなす。
- 視線の始まりを 4×4 画素で 16 通りにずらし、奥行きの近い画素だけで平均する。
- 元の大きさへ戻す時、輪郭の画素では手前と奥のサンプルに別々の光を足す（`gl_FragDepth` と深度比較で分ける）。1 つの奥行きで足すと、輪郭に暗い点線が出た。
- 明るさの単位は three.js の光と同じ。`density` は 1 m あたりの散乱の割合。

## 黙って違う所・無い物
- 場面が描画先を通るので、`scene.fog`・背景の単色・`toneMapped: false` の物も tone mapping を受け、色が少し変わる。
- 光を足すだけで、奥の物を暗くしない（`scene.fog` の役目）。半透明の物は、その奥にある物までの光を受ける。
- `over()` は輪郭のサンプルを分けられない。
- 細い物の上や、物と物の狭いすき間では、光が少しざらつく。
- WebGPURenderer、対数・反転の深度、`RectAreaLight`、`SpotLight.map` は対象外。

## 確認（Windows、NVIDIA）
- engine と Chrome の絵の比較、カメラを 1 コマずつ動かした絵と細かい計算（`size=1&steps=128`）との比較。
- 焚き火のゲームの写し（1080p、火 1 つ、流れるもや、各 1 回）：GPU の中央値は光なし 4.1 ms、あり 6.4 ms。描画用のメモリは 231 → 約 450 MB（軽くする前の版で測定）。
- 軽くする前は 8.7 ms だった。もやの模様を 32×32×32 の絵から読み、サンプルごとの足し込みを輪郭の画素だけにした（ほかの画素は最後の pass で足す）。もやの模様の形は前の版と違う。
- 未確認：Mac、iPhone、ほかの GPU。
