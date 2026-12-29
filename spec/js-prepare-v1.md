# js-three のシェーダーの先読み v1（`js/engine/prepare.js`）

2026-12-28。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Every shader before the first picture: prepare」、見本と検査は `src/Samples.ThreeJs/js/pages/prepare`。

## 方式
- three.js の `compileAsync` を、物 1 つずつに分けて頼む。約 50 ms 働いたら次のフレームを待つので、読み込みの絵が動き続ける。
- 同じ材質・頂点の並び・影の有無の物は 1 種類とみなし、各種類の 1 つ目を先に、残りを後に頼む。
- 隠れた物、画面の外の物、LOD の全段も作る。消えている光は数えない（光の数が違うと別のシェーダーになる）。
- `WebGLRenderer`：物だけを渡し、光・霧・環境は `targetScene` から取らせる。
- `WebGPURenderer`：r174 は scene 全体を渡さないと霧と環境を忘れるので、他の物を一瞬だけ `layers` で外し、同じ関数の中で元へ戻す。canvas へ描く時の中間の描画先（tone mapping、色空間）も合わせる。
- WebGPU が断った pipeline は、three.js の約束が永久に終わらない。その間だけ `createRenderPipelineAsync` を包み、名前を出して先へ進む。10 秒間 1 つも進まない時も、名前を出して終わる。
- `--capture` と `--self-test` では待たない。待つと、始まるフレームが毎回変わる。

## 黙って違う所・無い物
- 影と全画面の pass のシェーダー、テクスチャの転送は、最初の 1 枚で行われる。
- `BundleGroup` の中の物は頼まない。
- 終わる前に scene を描くと、その場で作るので止まる。

## iPhone の実機（2026-12-28、iPhone 16 Pro Max、engine 10d1edc0、確認用ページ、各 1 回）
- 最後まで動き、エラーなし。絵は prepare の有無で同じバイト。
- 最初の描画の中の仕事は減る（WebGLRenderer 58 → 16 ms、WebGPURenderer 517 → 21 ms）。
- 入れて最初の起動の長い停止は減らない（WebGLRenderer 約 1.5 秒、WebGPURenderer 約 3.8 秒）。iPhone が描画パイプラインを作る時間で、prepare の外にある。2 回目の起動ではほぼ無い。
- WebGPURenderer の回は、一覧（`pipelines.txt`）が WebGLRenderer の実行で作られていて使われなかった。`target`・TSL の `pass`・拒否されるシェーダー・実際のゲームは未確認。
