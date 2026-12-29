# js-three のシェーダーの先読み v1（`js/engine/prepare.js`）

2026-12-28。使い方は [js-backend.md](../eng/binary-sdk/docs/js-backend.md) の「Every shader before the first picture: prepare」、見本と検査は `src/Samples.ThreeJs/js/pages/prepare`。

## 方式
- three.js の `compileAsync` を、物 1 つずつに分けて頼む。約 50 ms 働いたら次のフレームを待つので、読み込みの絵が動き続ける。
- 同じ材質・頂点の並び・影の有無の物は 1 種類とみなし、各種類の 1 つ目を先に、残りを後に頼む。
- 隠れた物、画面の外の物、LOD の全段も作る。消えている光は数えない（光の数が違うと別のシェーダーになる）。
- `WebGLRenderer`：物だけを渡し、光・霧・環境は `targetScene` から取らせる。
- `WebGPURenderer`：r174 は scene 全体を渡さないと霧と環境を忘れるので、他の物を一瞬だけ `layers` で外し、同じ関数の中で元へ戻す。canvas へ描く時の中間の描画先（tone mapping、色空間）も合わせる。
- WebGPU が断った pipeline は、three.js の約束が永久に終わらない。その間だけ `createRenderPipelineAsync` を包み、名前を出して先へ進む。10 秒間 1 つも進まない時も、名前を出して終わる。
- 出来合いのシェーダーだけを使う時（iPhone）は、一覧（`pipelines.txt`）のうち、頼んだシェーダーの分と、それより前に並ぶ分（同じ絵の影など）ができるまで待つ。`KHR_parallel_shader_compile` の「まだ」で知る。一覧に無い物は、描く時に作るので止まる。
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

### 初回の停止への直し（2026-12-29）
- 原因：iPhone では上の拡張を出しておらず、裏で作っている途中でも `prepare` が終わり、最初の描画がその残りを待っていた。一覧も最初の場面の分だけだった。
- 直し：一覧がある時は拡張を出す。`build-js-game-package.sh` は、指定した全部の場面の分を一覧に入れる。
- Windows の確認用ページで、1 個 150 ms 遅らせて真似た結果（各 1 回）：描画の中の待ち WebGLRenderer 959 → 0 ms、WebGPURenderer 600 → 0 ms。待つ間も読み込みの絵は 69、54 コマ進む。
- 作る時間そのものは減らない。その分、読み込みの絵が出ている時間が延びる。
- iPhone 16 Pro Max（commit 5b4b3c62、確認用ページ、入れて最初の起動、各 1 回）。待ちは 0 ms、エラーなし、絵は直す前と同じバイト。

| | 最初の描画の後の一番長いコマ | 最初の絵が出るまで | `prepare` の時間と、その間のコマ数・一番長いコマ |
|---|---|---|---|
| WebGLRenderer | 1478 → 21 ms | 0.9 → 3.0 秒 | 1.79 秒、99 コマ、150 ms |
| WebGPURenderer | 3786 → 27 ms | 1.5 → 4.0 秒 | 3.13 秒、138 コマ、467 ms |

- Mac：`verify-js-webgl2` の 49 ページと `prepare` の 11 件が合格。実際のゲームは未確認。
