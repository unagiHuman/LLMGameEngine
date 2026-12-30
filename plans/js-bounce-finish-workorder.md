# 照り返しの光の仕上げ（Astra への作業指示）

2026-12-30。作業場所は worktree `engine-e8`、枝 `codex/js-bounce-finish`（最新の `engine` から）。

## 目指すもの
`engine/bounce` の `Bounce` は公開済み。赤い壁が床を赤くする、という働きは正しいが、間接光だけの所を見ると作り物と分かる。作者が `new Bounce(renderer, scene)` と `bounce.update(camera)` だけを書き、設定を触らない既定のままで、部屋の壁・床・天井の光が、写真や、時間をかけて計算した絵のように滑らかで、物の際は自然に暗いこと。カメラ・物・灯りが動いている間も。

## 直したい見え方（目立つ順）
絵は `artifacts/js-glow/out/`（1280 × 720、exe、今の `engine`）。`sheet.png` にまとめてある。

1. **壁と床のまだらと格子の模様**。`?view=lamp&at=900`（`exe-lamp.png`）。光る板だけで照らした部屋で、白い壁・床・天井に、丸い染みと四角い升目が見える。計算が終わった後（`busy false`）でも残る。点の間隔を .25 m にしても（`exe-lampkeep.png`。このコマではまだ計算中）、模様が細かくなるだけで消えない。
2. **境目が段になる所**。`?view=kinds&at=900`（`exe-kinds.png`）の奥の壁と柱に、横にまっすぐな明暗の段が 2 本出る。床の青と黄の境に、薄桃色の四角いにじみが出る。直接光の影の分と、照り返しの分を、分けて確かめる。
3. **物の際の暗さ**。`lamp` の手前の箱は、床に着いている所に暗さがほとんど無く、離れた所に丸い染みがあって浮いて見える。`room` の右の緑の壁には、箱の影がぎざぎざの染みになって出る。点の間隔より細かい陰は、今の方式では出ない。
4. **室内の暗さ**。`?view=in&at=900`（`exe-in.png`）。庭の家の中で、窓と戸口から日と空の光が入るのに、壁と天井がほぼ黒い。点を .5 m 間隔に増やしても同じ（`exe-infine.png`）。これが光の量として正しいのか、計算で失っているのかは確かめていない。**見た目で明るく足さず、別に計算した正しい値と比べて決める**。正しいなら、そう報告すればよい。
5. 家の中の、壁と天井の境の細い明るい線。照り返し無し（`exe-inoff.png`）でも出るので、見本の影の設定か物の隙間の可能性がある。`Bounce` のせいでなければ見本を直してよい。

まず原因を確かめてから直す。手段は任せる。点の持ち方・光線・補間・描画側の足し方のどこを直しても、作り直してもよい。正しい絵の代わりに、同じ場面を大量の光線で解いた参照（道具として `artifacts/js-glow` に作る。公開はしない）と並べることを勧める。ぼかして模様を隠すだけの直し方は、3 を悪くする。

## 事実
- 方式と制限は `spec/js-bounce-v1.md`。実装は `src/Engine.Js.Game/js/bounce.js`・`bounce-solve.js`・`bounce-worker.js`。`JsBounceSolve.cs` は `node eng/make-bounce-cs.mjs` が `bounce-solve.js` から作る。手で直さない。直したら DLL のビルドが要る。
- 同じ計算が、exe（C#、描画の裏の複数スレッド）、ブラウザー（Worker 最大 6 つ、作れない時はページ側）、iPhone の Web 版で動く。同じ手順なら、どれも同じ数値になる約束は保つ。
- 見本は `src/Samples.ThreeJs/js/pages/bounce/src/index.js`（`?view=room|lamp|kinds|house|in|garden`、`at`・`off`・`spacing`・`points`・`budget`・`live`）。
- 撮影は `artifacts/js-glow/run.sh "名前=?view=..."`（`EXE=1` は exe だけ、`WEB=1` は Chrome だけ、`FRAMES`・`FROM`・`SIZE`・`STATS`）。`runner` は製品の写しで、JS は毎回 worktree から写る。DLL は自分で作って載せる。前回のビルドの仕方は `artifacts/js-lens/report.md`。`artifacts/js-bounce` の `webcheck.cjs`・`cand.sh` は公開前の確認に使うもので、写して使ってよい。元のファイルは書き換えない。
- 材質は `ShaderChunk` に足した所で照り返しを受ける。材質 1 つにつきテクスチャの口は 1 つしか使っていない。iPhone の口の数（16）を考える。
- `new Bounce` を作らないページは、絵も速さも今とまったく同じ。`Lens`・`VolumetricLight`・`EffectComposer`・灯りの束ね（`lamps.js`）と一緒に使える。
- three.js のファイル、公開した書き方（名前・既定値・エラーコード）、検査の許容値は変えない。

## 目安（RTX 4070 Laptop、1920 × 1080）
- 直す前と同じ条件で測って並べる。描画の GPU の増加は、直す前から +0.5 ms 以内。
- `update()` の最長は、描きながら待つ時（`live=1`）に今の 14 ms から大きく増やさない。落ち着いた後はほぼ 0 のまま。
- 最初の光が揃うまでの時間（exe 約 0.8 秒、Chrome 1.0〜1.5 秒）と、灯りが変わってから届くまでの時間（exe 約 1.3 秒）を、目立って遅くしない。メモリの増加も書く。

## 確認
- 上の 1〜5 を、直す前と後（あれば参照も）で、同じ場所の等倍の切り出しで並べる。近くと遠くの両方。
- 動いている間：カメラの移動、`lamp`・`room` の動く球、灯りが変わった後、戸が動いた後（`door=30`）を連続したコマで見る。光が波打つ、跳ねる、壁を抜けて漏れることが無いか。
- 広い場面（`garden` と、点がカメラに付いて動く場合）で、点が動いた時の継ぎ目。
- exe とブラウザーの両方。`node eng/verify-js-bounce.mjs`・`verify-js-lens.mjs`・`verify-js-volumetric.mjs`・`verify-js-errors.mjs`・`node eng/modules/check.cjs`。独立なので並べてよい。新しい JS のファイルを足す時は、`eng/modules/js.json`・`eng/binary-sdk/publish-js-web.ps1`・`eng/verify-js-web.mjs` の一覧にも足す。
- GPU を使う前に札を取る（`GPU_OWNER=js-glow; . artifacts/gpu-lock/gpu-lock.sh`。読み込むと変数 `K` が上書きされる）。
- 良く見えない所は、正直に「未受理」と書く。数字が良いことを、絵が良いことの代わりにしない。

## 残すもの
- 変更した source と生成した C#、`spec/js-bounce-v1.md` の更新（方式・測った値・できない事）、要る時だけ説明書。コミットは依頼側がする。
- `artifacts/js-glow/report.md`：原因、前後の絵の場所、時間とメモリ、確かめた事と確かめていない事、未受理の所。
