# js-three の広い地形と草木 v1（`terrain.js`・`plants.js`・共通部 `outdoor.js`）

2026-12-28。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Wide land with grass and trees」、見本は `src/Samples.ThreeJs/js/pages/land`。

## 方式
- **高さは 1 枚の格子**。描画、足元、ray、物理、海の岸が同じ格子を読む。`heightAt()` は GPU と同じ三角形の上の高さ。
- **網**：32×32 の板を並べた四分木。細かさは「カメラからの x の距離、z の距離、地面からの目の高さ」の最大で決め、届く範囲の .8→.98 で粗い網へ動かす。隣と段が 1 つ違う時も、すき間ができない。
- **地面の層**：最大 8。傾きと高さの条件、関数、塗りで重さを決め、上の層ほど優先する。
- **草**：6 m の板ごとに instancing。遠いほど葉の数を減らし、残りを太くする。
- **草木**：木・岩は `InstancedLod` を通す。形が 1 つだけの model には、三角形を減らした形を作る。幹は葉（`alphaTest`・透明）を除いて測り、柱として当たる。
- **置いた物**（`land.lay()`、`lying.js`）：カメラの周り 48 m を 1024×1024 の絵 1 枚（2 MB）にし、草の減りと地面の暗さを書く。物の箱から、長い方に沿った四角で決める。書き直すのは、置いた物が変わった時と、カメラが 4 m 動いた時だけ。15〜20 m で消える。
- **手前の葉**（`land.reveal()`）：カメラと主人公の間の筒に入った葉を、木の位置に固定した模様で房ごとに消す。影は消さない。
- どちらも、呼ぶまで shader は変わらない。最初に呼んだ時に作り直すので、読み込み中に呼ぶ。
- **当たり**：`land.solid` は、必要な所の三角形だけをその場で作る。Character・Ragdoll・Cloth・Sight・Occlusion・Ocean は地形をそのまま受け取る。

## 確認
- `node eng/verify-js-terrain.mjs`（GPU なし）。
- 置いた物・手前の葉・霧の向きの見本は `src/Samples.ThreeJs/js/pages/thicket`（`?plain=1` で 3 つとも無し）。
- 見本（草・木 9,000 本余り・空・川、約 130 万三角形）を候補 SDK の NativeAOT で 1920×1080・カメラ移動中に 6 秒ずつ測った GPU の中央値：遠景 5.0 ms、海と河口 7.3 ms、近景の嵐 6.7 ms。JavaScript は 1 frame 1.4〜2.3 ms。描画用のメモリは 225〜278 MB。

## 黙って違う所・無い物
- 洞窟、せり出し、終わりの無い地形は無い。
- `scene.overrideMaterial` を使う pass（`GTAOPass` の法線など）は、地形の頂点計算を通らず平らに見る。深さだけは `customDepthMaterial` がある。
- `land.lay()` は地面の材質の texture を 1 つ増やす。層の絵を 8 枚とも自分で渡すと、16 個の上限を超えることがある。
- `land.reveal()` は `land.plant()` で植えた `alphaTest` の葉だけ。scene に直接置いた木、幹、透明な葉は消えない。
- `NavMesh` は 1 辺 400 マスまで。木の形の切り替わりは見える。
- エンジン（Vulkan）と Chrome（D3D）の絵は、草の縁・細かい模様・影の縁で画素の 1〜2 割が 3/255 以上違う（平均 1〜2/255）。形と色の目に見える違いは見つかっていない。
- 画質（近景・遠景とも）は未受理。

