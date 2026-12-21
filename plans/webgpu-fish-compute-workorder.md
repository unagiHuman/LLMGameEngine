# 作業指示書：WebGPU 魚群 compute　ReefSchool の並列部分をブラウザの WebGPU compute で動かす

2026-12-21。実装は GPT-6.3 Astra（Codex）、用意と確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのはこの指示書の範囲だけ。終えたら報告を書いて止まる。

## 背景と決まったこと

- 前回（`artifacts/webgpu-win/fish/report.md`）、ReefSchool の 3 method（`School.deposit`、`step`、`write`）を wasm の C# にしてブラウザで差し替えた。
  - 一致は 5,064 回で不一致 0。ただし 1 thread では JS と同じ速さ（step 約 4.8 ms／tick、1 万匹）。
  - NativeAOT-LLVM の runtime が共有 memory に対応せず、wasm の thread は使えない。
- 利用者の決定（2026-12-21）：
  - **ブラウザでは、並列の部分を WebGPU の compute で動かす。**
  - **エンジンの上では、今の C# の並列（offload、Fast ECS の worker）を使い続ける。** エンジンに `navigator.gpu` は作らない。
  - ページは「WebGPU があれば compute、エンジンなら C#、どちらも無ければ JS」で選ぶ。描画は今の three.js（WebGL2）のまま。
- GPU の計算は JS と bit 単位では合わない（`sin`・`exp` の精度、足す順序）。魚の見た目のための計算なので、ずれの大きさを測り、許す幅は数字を見て Claude と利用者が決める。

## 目的

1. 3 method と同じ計算を WGSL の compute で書き、ブラウザ版 ReefSchool で差し替えて動かす。
2. 同じ状態から 1 回流した時の JS とのずれ、600 tick 続けた時のずれを数字で出す。
3. 1 万匹（ページの既定）と、それより多い匹数で、JS・wasm（前回の物）・GPU の時間を比べる。

ゲームの TypeScript と、その写しは変えない。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win` だけ。
  - branch は Claude が用意する `codex/webgpu-fish-compute`。基点は前回の結果を含む `origin/engine`。
- 新しい物はすべて `artifacts/webgpu-win/fish-compute/` の下に置く。
  - 前回の `fish/` の file（`serve.mjs`、`bindings.mjs`、`site/`、`node/`）は、写すか読み込んで使う。`fish/` 自体は変えない。
  - ゲームの写し `fish/game/` と three.js の写し `fish/three/` は worktree にある（git には入っていない）。読むだけにする。
  - `src/`、`eng/`、`tools/`、`artifacts/webgpu-win/stage1〜3/`・`fish/` は変えない。
- network と download は使わない。
- **GPU とブラウザは使ってよい。** 条件は次のとおり。
  - Chrome は `C:/Program Files/Google/Chrome/Application/chrome.exe` を、`C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/threejs-comparison/tools/node_modules/puppeteer-core` から起動する。どちらも読むだけ。
  - profile は worktree の中（`fish-compute/.chrome-profile`）に置く。利用者の profile は使わない。
  - GPU と Chrome を使う間は、共有の GPU lock を必ず取る。lock は `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/breaker-swash-r4/gpu.lock` で、`C:/Users/tiger/UnityProj/games/fish-school-web/gpu-lock.cjs` と同じ作り（CreateNew、終わったら消す）。その file を写して使う。
  - まず headless（`headless: 'new'`、`--enable-unsafe-webgpu` など）で WebGPU の adapter が取れるか試す。取れない時だけ窓を出す。終わったら Chrome を閉じる。自分が起動した process だけを止める。
  - OS・driver・電源の設定は変えない。
- 検査の条件を、通すために緩めない。失敗した回も残す。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。
  - git は権限を上げて `git -c safe.directory=* ...` で実行する。`artifacts/` は gitignore されているので `git add -f` で足す。
  - commit に入れない物：写し、build の出力、Chrome の profile、cache。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 作る物

### 1. WGSL の compute（`fish-compute/gpu/`）

- `fish/game/ts/school.ts` の `deposit`、`step`、`write` と同じ計算を WGSL で書く。式・定数・近傍の数（`maxNb`）・半数ずつの更新（`parity`）は TS に合わせる。
- 近傍探索の hash 格子（`cnt`、`start`、`cur`、`cellOf`、`sid`）は GPU で作る（数え上げ → prefix sum → 振り分け）。
- `deposit` の `acc` への足し込みは、WGSL に float の atomic が無いので、固定小数点の `atomic<i32>` などにする。選んだ方式と、その丸めの大きさを報告する。
- 状態の配列（位置・速度など）は GPU に置いたままにする。CPU に戻すのは、描画と JS が読む物だけ（`inst`、`shade`、`centroid` など）。何を毎 tick 戻すかを一覧にする。
- `updateGuide` など、three.js の object を触る所は JS のままにする。

### 2. ページへの差し替え（`fish-compute/site/`）

- 前回と同じく prototype を差し替える。URL に `?offload=gpu` を足す（`js`、`wasm`、`verify` は前回のまま）。
- WebGPU の読み戻し（`mapAsync`）は非同期で、ページの `step` はその場で結果を返す前提で呼ばれる。そこで：
  - **既定は 1 tick 遅れ**：tick N の呼び出しは、tick N−1 に投げた計算の結果を使い、tick N の計算を投げる。遅れが絵に出るかは Claude が見る。
  - ほかに良い方式（例：投げてから描画までの間に結果が届けば遅れ 0）があれば試し、両方の時間とずれを出す。
- WebGPU が使えない時は `?offload=gpu` でも JS で動かし、画面と結果の JSON に理由を出す。黙って切り替えない。

### 3. ずれの測り方（`fish-compute/check/`）

- **1 回のずれ**：同じ状態から JS と GPU を 1 回ずつ流し（GPU は await して同期で比べる）、配列ごとに最大の絶対差・相対差、ずれた要素の数を出す。600 tick の各回で取る。
- **続けた時のずれ**：同じ初期状態から JS だけ、GPU だけで 600 tick 流し、位置の差（中央値・p95・最大、m 単位）と、群れの重心・広がりの差を、64 tick ごとに出す。
- 許す幅は決めない。数字と、ずれの主な原因（`sin`／`exp`、足す順序、固定小数点、遅れ）の見立てを報告する。

### 4. 時間（`fish-compute/measure/`）

- ゲームのページ（1 万匹）：`?offload=js|wasm|gpu&measure=1` を、新しいページで交互に 3 回ずつ。method ごとの時間、GPU の時間（timestamp query が使えればそれ、無ければ投げてから届くまで）、読み戻しの時間、frame の時間。
- 匹数を増やした bench（`fish-compute/bench/`、描画なし）：`School` を 1 万・5 万・10 万匹で作り、JS と GPU の 1 tick の時間を出す（wasm は 1 万だけでよい）。匹数以外の設定はページの `small` に合わせ、変えた行を報告に書く。
- 測る前後に、段階 2 と同じく process の一覧を記録する。ほかの process は止めない。
- Chrome の版、GPU adapter の情報（`requestAdapterInfo` など）、`visibilityState`、`hasFocus` を結果に入れる。

## 判断の線

Claude と利用者が使う。あなたは数値をそのまま報告し、合わせようとしない。

| 結果 | 次 |
| --- | --- |
| 1 万匹で GPU の 1 tick（読み戻し込み）が JS の半分以下、続けたずれが見た目に分からない程度 | ブラウザ版の既定にするか、エンジンへの取り込み（offload の道具から WGSL を作るか）を相談 |
| 1 万匹では速くならないが、5 万・10 万匹で大きく速い | 匹数を増やす使い方を相談 |
| ずれが大きい、または読み戻しで速さが消える | 原因と方式を相談 |

## 返す物

1. `fish-compute/`（WGSL、page、check、measure、bench、`build`／`measure` の script、`README.md` に開き方）
2. `fish-compute/measure-NN/`：各回の JSON と log。失敗した回も残す
3. `fish-compute/report.md`：
   - 方式（格子、固定小数点、遅れ、戻す配列）
   - ずれの表（1 回・600 tick）
   - 時間の表（1 万匹のページ、bench の 3 匹数）
   - 未確認のこと、Claude に確かめてほしいこと（ブラウザでの開き方、絵で見る所）
4. 最後の返事は 10 行以内

途中で行き詰まったら、そこまでの結果で報告してよい。原因が分からないまま回避策を重ねない。

## 着手前に Claude（Windows）が行うこと

この節は Claude 用。Astra は行わない。

1. `origin/engine` から `codex/webgpu-fish-compute` を作り、この指示書を commit する。
2. 前回の `fish/game/`・`fish/three/` の写しと、wasm の build 出力が worktree にあることを確かめる。
3. 終わったら、前面の browser でページの `?offload=gpu` の絵（近景・遠景・短い移動）と時間を確かめる。報告だけを根拠に合格としない。

## 対象外

- エンジン側の変更（`navigator.gpu`、offload の道具から WGSL を作ること）
- 描画を three.js の WebGPURenderer に変えること
- ゲームの TypeScript の変更
- Mac での確認（site を渡せば後で測れる）
