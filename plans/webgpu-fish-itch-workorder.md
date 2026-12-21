# 作業指示書：WebGPU 魚群 itch.io 版　静的なフォルダに書き出し、特別な header なしで動かす

2026-12-21。実装は GPT-6.3 Astra（Codex）、用意と確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのはこの指示書の範囲だけ。終えたら報告を書いて止まる。

## 背景と決まったこと

- 前回（`artifacts/webgpu-win/fish-compute/report.md`）、ReefSchool の 3 method をブラウザの WebGPU compute で動かした。
  - 1 万匹で frame の処理は約 5.9 → 0.6 ms。絵の違いは見られなかった。
- ただし配信は `fish-compute/serve.mjs`（と `fish/serve.mjs`）が、配る時にゲームの file を書き換えている。
  - `index.html` に import map と起動 script を差し込む。
  - `school.js`・`world.js` の末尾に export を足す。
  - `index.js` の `simulate` を async にする、など。
  - そのため、file を置くだけの場所（itch.io など）には載せられない。
- 利用者の決定（2026-12-21）：**ブラウザ版は itch.io に載せられる仕様にする。**
  - 1 つのフォルダを zip にし、`index.html` を一番上に置く。パスはすべて相対にする。配る時の書き換えはしない。CDN にも頼らず、three.js も同梱する。
  - 特別な header（COOP／COEP）が無くても動く。
  - 計算は、WebGPU があれば compute、無ければ JS。wasm の thread は使える時だけの上乗せ（今回は扱わない）。

## 目的

ReefSchool の itch.io 版を、静的なフォルダ（と zip）として書き出す。普通の静的 server と itch.io と同じ header の両方で動くことを、自動で確かめる。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win` だけ。
  - branch は Claude が用意する `codex/webgpu-fish-itch`。基点は前回の結果を含む `origin/engine`。
- 新しい物はすべて `artifacts/webgpu-win/fish-itch/` の下に置く。
  - `fish/`・`fish-compute/` の file は読み込むか写して使い、変えない。
  - ゲームの写し `fish/game/` と three.js の写し `fish/three/` は読むだけ。
  - `src/`、`eng/`、`tools/`、`stage1〜3/` は変えない。
- network と download は使わない。
- GPU とブラウザは、前回と同じ条件で使ってよい。
  - Chrome と puppeteer-core は読むだけ。profile は worktree の中に置く。
  - 使う間は共有の GPU lock を必ず取る。
  - まず headless で試す。自分が起動した process だけを止める。
- 検査の条件を、通すために緩めない。失敗した回も残す。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。
  - git は権限を上げて `git -c safe.directory=* ...` で実行する。`artifacts/` は gitignore されているので `git add -f` で足す。
  - commit に入れない物：書き出したフォルダと zip（約 30 MB）、写し、Chrome の profile、cache。書き出しは script で作り直せるようにする。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 作る物

### 1. 書き出しの script（`fish-itch/export.mjs`）

- `fish/game/src`、`fish/three/r174`、前回の WGSL と page の script から、`fish-itch/out/ReefSchool/` に静的なフォルダを作る。
  - `serve.mjs` が配る時に行っていた書き換えは、すべて書き出しの時に済ませて file に書く。
  - 書き換えの一覧（file、場所、理由）を報告に載せる。
  - 写しの元（`fish/game/`）は変えない。
- 必要な file だけを入れる。使わない three.js の examples などは入れない。
- three.js の LICENSE と、ゲームの LICENSE（MIT）を同梱する。
- 計算方式の選び方：
  - URL に何も無い時は自動。WebGPU の adapter と device が取れれば GPU（1 tick 遅れ）、取れなければ JS。
  - `?offload=js|gpu` で選べる。前回の `wasm`・`verify` はこの版には入れない。理由は、1 thread の wasm は JS と同じ速さで、files と大きさが増えるだけだから。
  - 選んだ方式と、JS にした理由を、画面の隅に小さく出す（`?ui=0` で消せる）。console と `window.reefSchool` にも出す。黙って切り替えない。
- `out/ReefSchool.zip` も作る。`index.html` が zip の一番上に来るようにする。
- 次を記録する：file の数、全体と最大 file の大きさ（そのままと gzip）。itch.io の HTML5 の上限は報告に書き、上限の出典が手元に無ければ「未確認」と書く。

### 2. 確かめる script（`fish-itch/check.mjs`）

書き出したフォルダだけを使う。`serve.mjs` は使わない。

- 配り方を 3 通り用意する。
  - `plain`：素の静的 server。header は `Content-Type` だけ。
  - `itch-sab`：itch.io の「SharedArrayBuffer support」を入れた時と同じ形。外側の page に COOP same-origin と COEP credentialless を付け、ゲームを iframe に入れ、iframe の中身に COEP require-corp を付ける。
  - `itch-plain`：itch.io の初期設定と同じ形。外側の page の iframe に入れ、header は無し。
- それぞれで、次の 3 つを確かめる。
  - 自動で GPU が選ばれる。
  - `?offload=js` で JS になる。
  - `navigator.gpu` を消した時（前回の模擬と同じ）に、自動で JS になり、理由が出る。
- 成功の条件は 3 つとも同じ。
  - 600 tick 以上進む。
  - 例外と console の error が 0（警告は残してよい）。
  - 404 が 0。
  - canvas が真っ黒・真っ白でない（画素の平均と分散で判定し、値を残す）。
- 各回の screenshot を 1 枚ずつ残す。iframe の大きさは 1280×720 とする。
- frame の処理時間と間隔の中央値・p95 も残す（参考値）。

## 返す物

1. `fish-itch/`（`export.mjs`、`check.mjs`、`README.md`）
   - `README.md` には、作り直し方、手元で開く方法、itch.io への upload の手順（利用者が行う）を書く。手順は、zip を upload する、「This file will be played in the browser」を選ぶ、大きさの設定、SharedArrayBuffer の checkbox は不要、の順。
2. `fish-itch/check-NN/`：各回の JSON、log、screenshot。失敗した回も残す
3. `fish-itch/report.md`：書き換えの一覧、大きさ、3 通り × 3 条件の結果表、未確認のこと
4. 最後の返事は 10 行以内

途中で行き詰まったら、そこまでの結果で報告してよい。原因が分からないまま回避策を重ねない。

## 着手前に Claude（Windows）が行うこと

この節は Claude 用。Astra は行わない。

1. `origin/engine` から `codex/webgpu-fish-itch` を作り、この指示書を commit する。
2. 終わったら、書き出したフォルダを素の静的 server で開き、絵を見る。itch.io への upload は利用者が行う。

## 対象外

- itch.io への upload（利用者のアカウントで行う）
- wasm の thread
- guinea-herd のページ（まだ描画が無い）
- エンジンの SDK に「itch.io 向けの書き出し」を入れること（この結果を見て、別の指示書にする）
