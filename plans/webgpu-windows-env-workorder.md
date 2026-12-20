# 作業指示書：Windows で WebGPU（ブラウザ）build の環境を作り直す

2026-12-20。実装は GPT-6.3 Astra（Codex）、用意とブラウザでの確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのは**段階 1 だけ**。終えたら報告を書いて止まる。

## 背景

- Mac では、guinea-herd の計算を Mono の browser-wasm で動かす試作を準備している（`plans/engine-wasm-trial-workorder.md`）。Mac には NativeAOT-LLVM の配布がないため Mono を使う。
- Windows には、engine の製品経路として NativeAOT-LLVM による WebGPU の browser build がある（`eng/bootstrap-webgpu.ps1`、`eng/publish-webgpu.ps1`、`eng/webgpu-toolchain.json`）。ただし、この PC では長く使われておらず、今の `engine` で通るかは分からない。
- 今回は、Windows のこの経路をもう一度使える状態にし、あわせて計算部分（`Engine.Numerics.Deterministic`、`Engine.Physics.SoftStep`、`Engine.Simulation.Fast`）を NativeAOT-LLVM の browser-wasm に載せられるかを確かめる。将来、計算と WebGPU の描画を同じブラウザ build にするための下調べ。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win`（branch `codex/webgpu-windows`、基点は `origin/engine` の `edc2ca04`）だけ。
- 出力は `artifacts/webgpu-win/stage1/` の下に、新しい folder を作って置く。既存の run は書き換えない。
- network は使えない。必要な package は Claude が先に入れてある（下の表）。足りない物があれば、名前と、必要になった command の出力を報告して止まる。
- worktree の外に書かない。共有の道具（`C:\Users\tiger\UnityProj\LLMGameEngine\.tools\`）は読むだけ。Emscripten の cache は `EM_CACHE` を worktree の中（`.cache\emscripten`）に向ける。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。git は sandbox から `.git` が読めないため、権限を上げて `git -c safe.directory=* ...` で実行する。
- 検査、lock、toolchain の固定版（`eng/webgpu-toolchain.json`、`global.json`）を、通すために緩めたり変えたりしない。lock を更新しない（`--locked-mode` のまま）。
- 計算の式・順序・数値を変えない。
- GPU を使う処理や、ブラウザの起動はしない（Claude が外で行う）。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 用意されている物（Claude が着手前に用意済み）

| 物 | 場所 | 状態 |
| --- | --- | --- |
| .NET SDK 10.0.403 | `C:\Users\tiger\UnityProj\LLMGameEngine\.tools\dotnet\` | 既存。`global.json` と一致 |
| Slang 2026.19 | `C:\Users\tiger\UnityProj\LLMGameEngine\.tools\slang-2026.19\` | 既存 |
| Emscripten 3.1.56（emsdk、node 18.20.3、python 3.9.2） | `C:\Users\tiger\UnityProj\LLMGameEngine\.tools\emsdk\` | 別の worktree にあった物を移した。`emcc --version` は 3.1.56。移したため Emscripten の cache は空 |
| NativeAOT-LLVM `10.0.0-rc.1.26357.1` と WebGPU build の依存 | worktree の `.cache\nuget\packages\` | `Engine.Gameplay.Browser`（browser-wasm、`packages.webgpu-nativeaot.lock.json`）と `Engine.WebGpu.Build`（`packages.webgpu-cook.lock.json`）を locked-mode で restore 済み。同じ版は `C:\Users\tiger\.nuget\packages\` にもある |
| Node 24.13.1 | `C:\Program Files\nodejs\node.exe` | 既存 |

`eng/private/webgpu-environment.ps1` は、親 folder をたどって `.tools/dotnet`、`.tools/slang-2026.19`、`.tools/emsdk` を見つける。worktree の中に `.tools` を作らない。

環境変数は次を使う（`Set-WebGpuBuildHostEnvironment` と同じ考え方）。

```powershell
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME="<worktree>\.cache\dotnet-home"
$env:NUGET_PACKAGES="<worktree>\.cache\nuget\packages"
$env:EM_CACHE="<worktree>\.cache\emscripten"
```

## 段階 1 で行うこと

### 1. 道具の確認

`dotnet --version`、`slangc -version`、`emcc --version` と、NativeAOT-LLVM の package が cache にあることを確かめ、版を記録する。`eng/bootstrap-webgpu.ps1` は download を含むので**実行しない**。

### 2. 既存の WebGPU build を通す

```powershell
pwsh -NoProfile -File eng/publish-webgpu.ps1 -Project src/Samples.GravityGate -OutputDirectory artifacts/webgpu-win/stage1/gravitygate
```

- 通れば、出力（`site/` など）の file 一覧、`.wasm` と全体の大きさ（そのままと gzip）、build にかかった時間を記録する。
- 失敗したら、最初の error から原因を絞る。原因が「Windows の環境・道具の見つけ方・path・この PC の状態」なら、engine の build script を最小限直してよい。直した時は、変えた行と理由を報告に書き、この branch に commit する。
- 原因が engine の C# や Shader、仕様の判断に関わるなら、直さずに報告して止まる。回避策を重ねない。
- Emscripten の cache の作り直しで時間がかかるのは想定内。cache の中身を変えない。

### 3. ブラウザで確かめるための手順を用意する

Claude がブラウザ（Chrome）で開いて確かめる。そのために次を用意する。

- 出力を配る command（例：`node` の静的 server、または既存の `eng/` の手段）と URL。COOP／COEP などの header が要るなら、それも満たすこと。
- ページを開いたら何が見えれば成功か、console に何が出れば失敗か。既存の検証（`eng/verify-webgpu-*.mjs`、`browser-game.json` など）で、GPU なしで流せる物があれば流して結果を残す。GPU やブラウザが要る物は流さず、Claude 向けに command を書く。

### 4. 計算部分を NativeAOT-LLVM の browser-wasm に載せる下調べ

`artifacts/webgpu-win/stage1/calc-probe/` に小さな project を作る（`src/` には置かない）。

- `Engine.Numerics.Deterministic`、`Engine.Physics.SoftStep`、`Engine.Simulation.Fast` を ProjectReference で参照し、`Engine.Gameplay.Browser` と同じ NativeAOT-LLVM の設定（`LlvmCompilerVersion`、`NuGet.Config`、browser-wasm）で compile する。新しい package が要って offline で restore できなければ、そこで止めて名前を報告する。
- 同じ source を win-x64 の NativeAOT（または CoreCLR）でも動かす。
- 中身は、既存の `src/Engine.Simulation.Fast.Probe` と `src/Engine.Physics.SoftStep.Probe` の場面から、窓・GPU を使わない物を 1〜2 個選んで固定刻み数だけ流し、状態の SHA-256 を取る。選んだ場面と理由を書く。
- 出力する物：`Vector128.IsHardwareAccelerated`、thread 数、runtime の版、各場面の 1 刻みの時間（中央値・p95・最大）、最後の hash。wasm は Node 24 で動かす。
- 次の 4 点に答える。
  1. 1 thread の browser-wasm で `AutoResetEvent` を作れるか。`FastJobs` を thread 数 1 で動かせるか。
  2. `AggressiveOptimization` の付いた method を含めて compile が通るか（NativeAOT-LLVM には interpreter がないので、compile できない method があれば error か warning を全文残す）。
  3. SIMD（`Vector128`）が wasm で有効か。
  4. win-x64 と wasm で hash が一致するか。違えば、最初に違う刻みと値を 16 進で出す。**計算は直さない。**
- 時間は native と wasm を交互に 3 回ずつ。前後に重い process（`dotnet`、`codex`、`node`）の有無を記録する。ほかの process は止めない。

## 返す物

1. `artifacts/webgpu-win/stage1/` の下：build の log、`report.md`、`calc-probe/`、計測の JSON。失敗した回も残す。
2. `report.md` に書くこと：
   - 道具の版
   - GravityGate の build の成否、時間、大きさ、直した所（あれば差分と理由）
   - Claude がブラウザで確かめる手順（command、URL、成功の見え方）
   - 計算 probe の 4 点の答え、時間の表、hash の一致
   - 未確認のこと、Claude に外で確かめてほしいこと
3. この branch への commit（直した script と、`artifacts/webgpu-win/stage1/` の report・JSON・小さな log。build 出力や cache は commit しない）。commit の最後の行は `Co-Authored-By: Codex (gpt-6.3-astra) <noreply@openai.com>`。
4. 最後の返事は 10 行以内。`-o` の file には最後に 1 度だけ書く。

途中で行き詰まったら、そこまでの結果で報告してよい。

## 段階 2 の予告（今回は作らない）

- 段階 1 で GravityGate が Chrome で動き、計算 probe が wasm で通れば、計算と WebGPU 描画を 1 つのブラウザ build にまとめる道筋（guinea-herd 相当の規模、`FastRenderBridge` のつなぎ方）を相談する。
- Mac の Mono 試作と数値を比べるかは、その時に決める。
