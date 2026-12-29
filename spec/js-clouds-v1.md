# js-three の立体的な雲と霧 v1（`clouds.js`）

2026-12-29。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「The sky, time of day and weather」の `volumetric: true`。見本は `src/Samples.ThreeJs/js/pages/land?volumetric=1` と `pages/clouds`、検査は `eng/verify-js-clouds.mjs`（GPU なし）。

## 方式
- 書くのは `new Sky({volumetric: true})` だけ。`renderer.render()` はそのまま。場面の最初に描かれる物（何も描かない Mesh）の `onBeforeRender` で、同じ雲から 3 枚の絵を作る。最後に描かれる物の `onAfterRender` で切るので、別の場面には掛からない。
- **far**：画面の半分の大きさ（最大で 960×540 と同じ面積）。視線をたどり、雲の無い所は長い歩幅、入った所から短い歩幅。空の dome が読む。4 通りの始点を 3×3 でならす。
- **near**：画面の 1/6（最大で 320×180 と同じ面積）を 32 の距離（4 m から等比）で。その距離までに足される光と、通る割合。three.js の `opaque_fragment` に足した 1 行で、`scene.fog` を受ける材質がどれも自分の距離で読む。場面の奥行きを読まないので、輪郭・半透明・点・線・4 サンプルがそのまま正しい。
- **shade**：真上から見た 16 km 四方・512×512 の、雲を通る日光の割合。`DirectionalLight` の色に掛ける。外は雲の量から決めた平均。
- 雲の形：128³ の模様（Perlin と Worley）と、512² の雲の量の絵を GPU で最初に 1 度作る。光は太陽へ 4 点たどり、広がり方の違う 3 つの項で多重散乱を近似する。地球の丸みを入れる。
- 霞（`scene.fog`）は tone mapping の前に、空と同じ色で掛ける。three.js の fog は色変換の後なので、これまで空と地面の霞の色が少し違った。fog だけを使う自作の `ShaderMaterial` では、three.js と同じく色変換の後に混ぜる。

## 黙って違う所・無い物
- 既定（`volumetric` なし）の絵は変わらない。`mist` を平らな空で使うと一様な霧になる。
- 自作の `ShaderMaterial` で光を自分で計算する物には雲の影が落ちない。加算合成の物は、three.js の fog と同じく、霧の色も足される（`fog: false` にする）。
- 雲の下の光の筋は無い。`VolumetricLight` は影の絵だけを見る。`sky.environment()` には平らな雲が入る。
- 近い雲が地面の物の手前にある所は、1/6 の大きさの絵なので縁が柔らかい。
- 鏡や `CubeCamera` など、カメラが増えるたびに 3 枚を作り直す。
- WebGPURenderer は対象外。

## 確認（Windows、NVIDIA）
- 負荷（1920×1080、`--stats` の GPU 時間の中央値、交互に 4 巡、同じ場面の平らな空との差）：晴れ時々曇り 3.8〜4.2 → 5.7 ms、曇り → 6.7 ms、谷の霧 3.5〜3.9 → 4.9 ms。山にかかる低い雲は合計 6.0 ms（平らな空との組は測っていない）。スクリプトの時間の差は 0.1 ms ほど。GPU のメモリーは 179 → 240 MB。
- `volumetric` なしの絵は、変更前の engine と 2 場面（川、雨の夕方）で全画素一致。
- exe と Chrome：9 場面とも GL エラー・警告なし。雲と霧の所の差は平均 0.3 段以下。木の細い縁では差が大きい（平らな空でも同じ場所に出る）。
- `VolumetricLight`・`Bounce`・60 個の灯り・別の場面・`environment()`・正射影のカメラと一緒に使える。隅に描いた別の場面には雲が掛からない。
- 動き（1/60 秒ごとの 3 枚）：雲の上を秒速 20 m で飛ぶと、行きつ戻りつする揺れが 4 段を超えるのは 0.02 % の画素。
- 残る見え方：近い雲の面に細い斜めの縞、近い雲の縁の柔らかさ、雲の中は一様な灰色に近い、雲の内側のごく弱い揺れ。
- 未確認：Mac、iPhone、ほかの GPU。画質は未受理。
