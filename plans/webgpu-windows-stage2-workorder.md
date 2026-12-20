# 作業指示書：WebGPU 段階 2　計算と描画を 1 つのブラウザ build にする

2026-12-20。実装は GPT-6.3 Astra（Codex）、用意とブラウザでの確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのは**段階 2 だけ**。終えたら報告を書いて止まる。

## 背景（段階 1 で分かったこと）

段階 1 の報告は `artifacts/webgpu-win/stage1/report.md`。

- `eng/publish-webgpu.ps1` で GravityGate の browser build が通った（53〜62 秒、site 3.55 MB、gzip 1.11 MB）。
  - Claude が Chromium で開き、描画と操作、`?verify` を確認した。
  - 配信の漏れ 2 件は直して `engine` に統合済み（`fa64eca6`）。
- 計算 probe（`artifacts/webgpu-win/stage1/calc-probe/`）は、NativeAOT-LLVM の browser-wasm で compile と実行が通った。
  - 蜂 1 万匹と SoftStep の箱で、win-x64 と全刻みの SHA-256 が一致した。
  - 1 thread で `FastJobs` が動き、`AggressiveOptimization` の method も compile できた。
  - wasm では `Vector128.IsHardwareAccelerated` が false だった。
- 今のブラウザの描画経路は GravityGate 専用で、小さい。
  - `BrowserGame.MaximumInstances` は 32。
  - `webgpu-renderer.mjs` は 1 体ごとに `drawIndexed` を 1 回呼び、32 体を超えると止まる。
  - 数千体を描くには、instance をまとめて描く経路が要る。

## 目的

`Samples.FastBoids` の群れを 1 つのブラウザ build で動かし、次の 3 つに数字で答える。

- `Engine.Simulation.Fast` の `Flock` を、NativeAOT-LLVM の wasm で 64 Hz の固定刻みで動かす。
- その位置と向きを、`FastRenderBridge` と同じ考え方（前の刻みと今の刻みを alpha で補間）で WebGPU に渡し、instance をまとめて描く。

答える 3 つ：

1. ブラウザ（wasm、1 thread）で、64 Hz（1 刻み 15.6 ms）に何匹まで間に合うか。
2. 計算結果が win-x64 と 1 bit も違わないか。
3. 描画を足した 1 frame の費用（wasm の計算、補間と書き出し、GPU）の内訳。

guinea-herd は Mac にしかないので、今回は `Samples.FastBoids` を使う。計算を速くするための書き直しはしない。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win` だけ。
  - branch は `codex/webgpu-windows`。基点は `origin/engine` の `fa64eca6` で、段階 1 を含む。
- 新しい物はすべて `artifacts/webgpu-win/stage2/` の下に置く（project、page、script、計測、報告）。
  - `src/` と `eng/` は変えない。
  - GravityGate の経路（`Engine.Gameplay.Browser`、`webgpu-renderer.mjs`、`publish-webgpu.ps1`）も変えない。
  - engine の source が要る時は、`Compile Include` の link か ProjectReference で使う。
  - engine を変えないと進めない時は、その理由と、必要になる変更の場所を報告して止まる。
- network は使えない。必要な package は、段階 1 で restore した物が `.cache\nuget\packages\` と `C:\Users\tiger\.nuget\packages\` にある。足りない物は、名前と、必要になった command の出力を報告して止まる。
- worktree の外に書かない。共有の道具（`C:\Users\tiger\UnityProj\LLMGameEngine\.tools\`）は読むだけ。
  - 共有の `.tools\slang-2026.19` は空なので、Slang が要る時は段階 1 と同じく `..\engine-integration\.tools\slang-2026.19\bin\slangc.exe` を読むだけで使う。
- 環境変数は段階 1 と同じ（`DOTNET_CLI_HOME`、`NUGET_PACKAGES`、`EM_CACHE` は worktree の `.cache` の下、`DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`）。
  - 段階 1 の報告の「復元と再現条件」と `calc-probe/Browser.targets` の方式（参照先ごとの専用 lock）を手本にする。
  - 既存の lock、toolchain の固定版（`eng/webgpu-toolchain.json`、`global.json`）は変えない。`--locked-mode` のまま。
- 計算の式、順序、chunk の大きさ、数値、`SoftNumericRules` を変えない。速さや一致のために必要に見えても、変えずに報告する。
- 検査の条件を、通すために緩めない。失敗した回も残す。
- GPU を使う処理や、ブラウザの起動はしない（Claude が外で行う）。Node で動かす wasm の計測はしてよい。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。
  - git は sandbox から `.git` が読めないため、権限を上げて `git -c safe.directory=* ...` で実行する。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 段階 2 で作る物

### 1. 計算の部分（C#、browser-wasm と win-x64 の共通 source）

`artifacts/webgpu-win/stage2/boids/` に project を作る。

- 参照は `Samples.FastBoids`（`Engine.Simulation.Fast` 経由）だけにする。
  - `FastRenderBridge.cs` を使う時は、`src/Engine.Js.Ecs.Fast/FastRenderBridge.cs` を `Compile Include` の link で入れる。
  - `Engine.Js.Ecs.Fast` の project そのもの（Node と窓に依存する `FastJsGame.cs`）は参照しない。
- `FastRenderBridge` がそのまま使えない場合は、同じ規則（位置は線形、向きは四元数の補間、刻みの前後を alpha で補間）の小さな書き出しを `stage2/` に書く。
  - 使えなかった理由を報告に書く。
- 刻みは 1/64 秒の固定刻み、thread 数 1。
  - ページの `requestAnimationFrame` の時刻から、1 frame に進める刻みの数を決める。
  - 遅れた時は、1 frame あたりの刻み数に上限を置き、捨てた時間を数える。
- C ABI は `Engine.Gameplay.Browser/BrowserExports.cs` を手本にする。
  - 例：`boids_init(count)`、`boids_update(timestamp)`、`boids_frame()`、`boids_hash()`、`boids_dispose()`。
  - 境界の検査（null、数の上限、失敗時に前の状態を残す）を入れる。
  - instance の書き出し先は、wasm の memory 上の 1 つの連続した float の領域にする。page はそこを `HEAPF32` から読んで、そのまま GPU の buffer へ書く。毎 frame の C# 側の確保は 0 にする。
- 同じ source を win-x64（CoreCLR で可）でも動かし、決めた刻み数のあと `Save()`（または全列の bytes）の SHA-256 を出す。

### 2. 描画の部分（page、WebGPU）

`artifacts/webgpu-win/stage2/site/` に page を作る。

- 1 つの mesh（小さな円錐か矢印）を、全 boid に対して 1 回の `drawIndexed(indexCount, instanceCount)` でまとめて描く。
- 位置と向きは instance の vertex buffer（または storage buffer）から読む。
- 照明は、平行光 1 つと環境光で足りる。影、後処理、TAA は付けない。
- camera は群れの立方体（`Flock.Side`）全体が入る位置に固定する。
- WGSL は page の中に直接書いてよい。Slang の Cook は使わなくてよい。
  - 使った方式と、engine の `webgpu-renderer.mjs` の作りとどこが違うかを報告に書く。
- 匹数は URL で選べるようにする：`?count=1024`、`4096`、`16384`、`32768`。
- 画面に出す物：匹数、Tick、1 frame の刻み数、捨てた時間、wasm の 1 刻みの時間（直近 64 刻みの中央値）。
- `?verify` を付けると、次を行って `console.log('BOIDS_WEBGPU_VERIFY', JSON)` で結果を出す。
  - 決めた刻み数を進め、hash を win-x64 の値と比べる。
  - 60 frame の GPU 時間を `timestamp-query` で取る（使えなければ null と理由）。
  - WebGPU の validation error の有無を調べる。
- 配信は、既存の `eng/webgpu-preview.cjs`（WASM と mjs の MIME を設定する）で `stage2/site` を配れるか確かめる。
  - 使えなければ、`stage2/` に小さな静的 server を置く。

### 3. Node での計測（GPU なし）

- wasm の build を Node 24 で動かし、匹数 1024、4096、16384、32768 で計測する。
  - 測る物は、1 刻みの時間（中央値、p95、最大）と、補間・書き出し 1 回の時間。
  - 準備 64 刻みの後、計測 384 刻み。
- win-x64 も同じ匹数と刻み数で測る。
  - native と wasm を交互に 3 回ずつ。
  - 前後に重い process（`dotnet`、`codex`、`node`）の有無を記録する。ほかの process は止めない。
- hash は、各匹数で 448 刻み後の値を win-x64 と wasm で比べる。
  - 違えば、最初に違う刻みと列と値を 16 進で出す。**計算は直さない。**
- 64 Hz に間に合う最大の匹数を、wasm の 1 刻みの中央値と p95 の両方で答える。
  - 間に合う、とは 1 刻みが 15.6 ms 以下のこと。
  - 補間と書き出しの時間は別に書き、合計でも判定する。

### 4. Claude がブラウザで確かめるための手順

- 配る command と URL を書く（例：`node eng/webgpu-preview.cjs artifacts/webgpu-win/stage2/site`、`http://127.0.0.1:8095/?count=4096`）。
- 開いた時に何が見えれば成功かを書く（群れが立方体の中で動く、Tick が進む、刻み数と時間が出る）。
- console に何が出れば失敗かも書く。
- `?verify` の成功時と失敗時に出る値を書く。

## 返す物

1. `artifacts/webgpu-win/stage2/` の下に置く物：project、site、計測の JSON、build と実行の log、`report.md`。失敗した回も残す。
2. `report.md` に書くこと：
   - 作った物の構成。engine のどの file を link や参照で使ったか。
   - `FastRenderBridge` を使えたか。使えなかった時の理由と代わりの書き出し。
   - 描画方式と、engine の `webgpu-renderer.mjs` との違い。
   - 3 つの答え：
     - 64 Hz に間に合う匹数
     - hash の一致
     - 1 frame の内訳（GPU は Claude の確認待ちと書く）
   - 時間の表（匹数×環境×回）。
   - site の大きさ（`.wasm` と全体。そのままと gzip）、build の時間。
   - Claude がブラウザで確かめる手順。
   - 未確認のこと。engine に入れるなら変える必要がある場所（例：`BrowserGame.MaximumInstances`、renderer の instance 描画）の候補。候補を挙げるだけで、変えない。
3. この branch への commit。
   - 含める物：`stage2/` の source、report、JSON、小さな log。
   - 含めない物：build 出力、cache、`.wasm`。
   - `artifacts/` は gitignore されているので、`git add -f` で個別に足す。
   - commit の最後の行は `Co-Authored-By: Codex (gpt-6.3-astra) <noreply@openai.com>`。
4. 最後の返事は 10 行以内。`-o` の file には最後に 1 度だけ書く。

途中で行き詰まったら、そこまでの結果で報告してよい。
