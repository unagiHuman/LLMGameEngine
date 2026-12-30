# 映画のようなぼけ・使い込んだ素材・「見た目を良くする」入口（Astra への作業指示）

2026-12-30。作業場所は worktree `engine-e8`、枝 `codex/js-look`（最新の `engine` から）。

## 目指すもの
AI が作った 3D ゲームは、部品がそろっていても「安っぽいスマホゲーム」に見えることが多い。よくある原因の 5 つのうち、光の筋（`VolumetricLight`）、水面の反射（`Ocean` の `mirror`）、大気の霞（`Sky`）は、js-three にもう部品がある。足りない 2 つと、AI が部品の存在に気付く入口を作る。

作者（主に LLM）が three.js を普通に書く流れの中で、1〜2 行足せば効き、細かい値を知らなくても自然に見えること。値を全部省いた時の絵が、そのまま使える絵であること。

## 1. 被写界深度（レンズのぼけ）
- 書き方の目安。名前と細部は、既存の部品にそろえて決めてよい。
  ```js
  import {Lens} from 'engine/lens';
  const lens = new Lens(renderer, {focus: hero});   // 人なら目に合う。物、点、関数も
  lens.render(scene, camera);                       // renderer.render の代わり
  ```
- 人型のモデルを渡すと、目（見つからなければ頭）に焦点が合う。焦点の対象が替わる・動く時は、カメラマンが送るように滑らかに移る。何も渡さない時の挙動も決める。
- 量は、写真の言葉（F 値、焦点距離、センサーの大きさ）か、それに近い分かりやすい 1 つの値で決める。1 単位 = 1 m。
- 目に付く失敗を避ける：手前のくっきりした物の色が、ぼけた背景へにじむ。手前のぼけた物の縁が、刃物で切ったように固い。明るい点が、丸い玉にならず薄く消える。細い髪や葉の縁がちらつく。
- `VolumetricLight`、`Sky`（霞・立体の雲）、`Ocean`、`Particles`、半透明の物、`EffectComposer` を使うページと、どう組み合わせるかを決め、説明に書く。`VolumetricLight` とは、場面を 2 度描かずに併用できること。

## 2. 使い込んだ素材
- 書き方の目安。
  ```js
  import {wear} from 'engine/wear';   // `Sky` の天気と紛れない名前にする
  wear(model);                               // three.js の素材のまま、傷・すり減り・汚れが付く
  wear(crate, {edges: .6, dirt: .3});
  ```
- `MeshStandardMaterial` / `MeshPhysicalMaterial` に足す。出っ張った角がすり減って下地が見え、へこみと下の方に汚れやほこりがたまり、細かい傷と粗さのむらが付く。金属・塗った金属・木・石・革・布・プラスチックで、減り方が違う。素材の種類は、分かる範囲で自動、作者が言葉で指定もできる。
- UV やテクスチャがなくても効く（箱・円柱・GLB のどれでも）。動く物・骨で動く物で、模様が泳がない。同じ物を並べても、同じ傷が並ばない。`InstancedMesh`・`BatchedMesh` での可否を決める。
- 近くで見て粗くならず、遠くでちらつかない。元の `map`・`normalMap`・`roughnessMap` を生かす。
- 効かない素材は、黙って何もしないのではなく、はっきり伝える。

## 3. 「見た目を良くする」入口
- `eng/binary-sdk/docs/js-backend.md` の早い所に、短い表を置く。「こう見えて困っている」→「使う物」→「1 行」。例：プラスチックに見える、のっぺりしている、遠くまでくっきりして模型に見える、水が青い板に見える、影が浮いて見える、暗い所が真っ黒、明かりが光って見えない。業界の言葉（volumetric lighting / god rays、PBR、planar reflections、atmospheric perspective、DOF / bokeh、AO、bloom、tone mapping）からも引けること。
- three.js に標準である物（`Reflector`、`UnrealBloomPass`、`GTAOPass`、`BokehPass` など）は作り直さず、エンジン上で動くことを実際に確かめてから表に載せる。動かない物が見つかったら、直せるなら直し、直さないなら事実を書く。
- 新しいゲームのひな形で AI が最初に読む物から、この表にたどり着けること。

## 事実
- 場面全体を自前の描画先に描いてから仕上げる作りの手本は `src/Engine.Js.Game/js/volumetric.js`（`render` と `over`、標本ごとの扱い、`discardTarget`、`WebGLRenderer` だけの対応）。素材に手を加える手本は `outdoor.js`（ほかの人の `onBeforeCompile` と共存する）、`plants.js`、`sky.js`。灯りは `lamps.js`・`light.js`・`bounce.js` が、素材のコードに割り込む。これらと一緒に使えること。
- 人型の頭と骨は `human.js` が見つける。
- 新しい部品ファイルを足す所：`src/Engine.Js.Game/js/`、`eng/modules/js.json`（所属は `addons/…`。決め方は `eng/modules/README.md`。`node eng/modules/check.cjs`）、`eng/binary-sdk/publish-js-web.ps1` と `eng/verify-js-web.mjs` の一覧、`JsGame.cs` の一覧に要るか。エラーコードは `eng/binary-sdk/docs/errors.md` に説明を足す。`node eng/verify-js-errors.mjs` には、別の作業の `SDK_MODULE_*`・`ENGINE_SDK_*`・`ENGINE_INSTALL_*` の不足が既に 21 件あり、これには手を付けない。
- 同じ JavaScript が、exe（V8 + Vulkan）、ブラウザーの WebGL2、iPhone の Web 版で動く。exe とブラウザーの両方で確かめる。
- three.js のファイルは変えない。検査の許容値も変えない。

## 目安
- 1920 × 1080、この PC（RTX 4070 Laptop）の exe で、レンズは GPU 2 ms 以内、素材は画面の大半を占めても 1 ms 以内の増加。
- 使わないページの絵と速さは、今とまったく同じ。

## 見本と確認
- ページ `src/Samples.ThreeJs/js/pages/` に 1 つか 2 つ。人（`eng/binary-sdk/examples/js-character/src/hero.glb`）と、箱・金属の樽・石・木・革を思わせる物が並ぶ場面で、レンズと素材をそれぞれ切り替えられること。`?at=` で時刻を決めると、同じ絵と同じ計算値になること。
- 近く・中くらい・遠くの 3 か所と、短いカメラ移動の連続画像を、自分の目で見て直す。効かせた絵と効かせない絵を並べて残す。良く見えない所は、正直に「未受理」と書く。
- `eng/verify-js-lens.mjs`・`eng/verify-js-wear.mjs`（各 1 分以内）。既存の検査は互いに独立なので並べてよい。
- GPU を使う前に札を取る（`GPU_OWNER=js-look; . artifacts/gpu-lock/gpu-lock.sh`）。ページを Chrome で描く例は `artifacts/js-animal/web.sh`、exe と Chrome の両方は `artifacts/js-animal/run.sh`。
- 裏のスレッドで pipeline を作る時に、NVIDIA のドライバーの中でまれに落ちる既知の問題がある（約 70 回の起動に 1 回。記録は `artifacts/js-crowd/crash/`）。起動直後に何も出さずに落ちたら、まずこれを疑う。この仕事では直さない。

## 残すもの
- 変更した source、`spec/js-look-v1.md`（方式・測った値・黙って違う所・できない事）、説明書。コミットは依頼側がする。
- `artifacts/js-look/report.md`：前後の絵の場所、GPU の時間と増えたメモリ、確かめた事と確かめていない事、未受理の所。
