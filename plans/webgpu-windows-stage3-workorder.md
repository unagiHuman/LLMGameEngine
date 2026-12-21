# 作業指示書：WebGPU 段階 3　guinea-herd の計算を wasm で測る

2026-12-21。実装は GPT-6.3 Astra（Codex）、用意とブラウザでの確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのは**段階 3 だけ**。終えたら報告を書いて止まる。描画はしない。

## 背景（段階 1・2 で分かったこと）

- 段階 1（`artifacts/webgpu-win/stage1/report.md`）
  - NativeAOT-LLVM の browser-wasm で、`Engine.Numerics.Deterministic`、`Engine.Physics.SoftStep`、`Engine.Simulation.Fast` が compile できた。
  - 蜂 1 万匹と SoftStep の箱で、win-x64 と全刻みの SHA-256 が一致した。
  - 1 thread の `FastJobs`、`AutoResetEvent`、`AggressiveOptimization` の method は動いた。
  - wasm では `Vector128.IsHardwareAccelerated` が false。
- 段階 2（`artifacts/webgpu-win/stage2/report.md`）
  - `Samples.FastBoids` と `FastRenderBridge.cs`（`Compile Include` の link）を 1 つの browser build にした。
  - Node の wasm は win-x64 とほぼ同じ速さだった。16,384 匹の計算の中央値は、wasm 9.1〜9.6 ms、win-x64 8.7〜9.0 ms。
  - 4 つの匹数すべてで hash が一致した。
  - 前面のブラウザでも Node と同程度。窓が後ろに回ると、省電力で約 3 倍遅くなる。

まだ分かっていないのは、実際のゲーム（guinea-herd）の計算が wasm でどうなるか。群れ・草・石・水の流れ・SoftStep の石垣が入り、匹数も 3 万〜10 万匹になる。

## 目的

guinea-herd の計算を、段階 2 と同じ作りで win-x64 と wasm の両方で動かし、次の 3 つに数字で答える。

1. wasm（1 thread）で、64 Hz（1 刻み 15.6 ms）に何匹まで間に合うか。
2. 計算結果が win-x64 と 1 bit も違わないか。保存した状態を、もう一方で読んで続けられるか。
3. `FastRenderBridge` の補間と書き出しに、どれだけ掛かるか。

計算を速くするための書き直しはしない。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win` だけ。
  - branch は Claude が用意する `codex/webgpu-windows-stage3`。基点は、この指示書を含む `origin/engine`。
- 新しい物はすべて `artifacts/webgpu-win/stage3/` の下に置く（project、script、計測、報告）。
  - `src/`、`eng/`、`artifacts/webgpu-win/stage1/`・`stage2/` は変えない。段階 2 の file は写して使う。
  - engine の source が要る時は、`Compile Include` の link か ProjectReference で使う。
  - engine を変えないと進めない時は、その理由と、必要になる変更の場所を報告して止まる。
- ゲームの source は、Claude が `stage3/game/` に写した物を使う。元は branch `game/guinea-herd` の `9c4ba46c`（`games/guinea-herd/`）。`stage3/game/SOURCE.txt` に commit と全 file の SHA-256 がある。
- network は使えない。package は段階 1・2 で restore した物が `.cache\nuget\packages\` と `C:\Users\tiger\.nuget\packages\` にある。足りない物は、名前と、必要になった command の出力を報告して止まる。
- worktree の外に書かない。共有の道具（`C:\Users\tiger\UnityProj\LLMGameEngine\.tools\`）は読むだけ。
- 環境変数と lock の方式は段階 2 と同じ（`stage2/environment.ps1`、`stage2/boids/Browser.targets` の参照先ごとの専用 lock、`--locked-mode`）。既存の lock、`eng/webgpu-toolchain.json`、`global.json` は変えない。
- 計算の式、順序、chunk の大きさ、数値、`SoftNumericRules` を変えない。速さや一致のために必要に見えても、変えずに報告する。
- 検査の条件を、通すために緩めない。失敗した回も残す。
- GPU を使う処理や、ブラウザの起動はしない（Claude が外で行う）。Node で動かす wasm の計測はしてよい。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。
  - git は sandbox から `.git` が読めないため、権限を上げて `git -c safe.directory=* ...` で実行する。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 段階 3 で作る物

### 1. project

`stage3/herd/` に、段階 2 の `boids/` と同じ形の project を作る。win-x64 は Exe、browser-wasm は NativeAOT-LLVM（段階 2 と同じ版と LinkerArg。`EXPORT_NAME` は別の名前にする）。

- 参照：`Engine.Numerics.Deterministic`、`Engine.Physics.SoftStep`、`Engine.Physics.SoftStep.Fast`、`Engine.Simulation.Fast`、`Engine.Core`。`FastRenderBridge.cs` は link。
- `Engine.Js.*`、Node、窓、Vulkan は参照しない。
- ゲームの source は、`stage3/game/` の `*.cs` を `Compile Include` で取り込む。
  - JS に依存するのは `Pasture.cs`・`Valley.cs`・`Program.cs` の窓を開く入口（`JsGame.Run`、`ctx.`）。`Program.cs` は取り込まない。ほかの 2 つは、写しの中で `#if !HERD_WASM` で入口だけを外す。
  - ほかの file も、compile が通らない所だけを同じ方法で外す。計算の部分は外さない。
  - 変えた行は、すべて報告に載せる。
- `SoftNumericRules` の検査を有効のまま通す。warning 0。

### 2. 流す内容

入力は `RunInput` の自動の台本を使い、時計や乱数に頼らない。すべて thread 数 1。

| 名前 | 条件 | 長さ |
| --- | --- | --- |
| `stride-30k` | `--scene run --auto stride --start 30000` | 準備 64 刻み＋計測 384 刻み |
| `stride-70k` | 同じく 70000 | 同じ |
| `stride-100k` | 同じく 100000 | 同じ |
| `tour` | `--scene run --auto --start 30000` | 終わりまで。橋、球、石垣を通る |

`RunAudit.cs` の `--herd-test` を手本にし、共通 source から呼ぶ。1 刻みごとに、次を分けて測る。

- `step`：計算の 1 刻み（`--herd-test` が測る範囲と同じ）
- `bridge`：`Snapshot`＋`Sync`＋`Write(0.5)`。`WriteThreads` は 1

### 3. 結果の一致

- 64 刻みごとと最後に `Save()` の SHA-256 を取り、win-x64 と wasm で比べる。hash の計算は時間に含めない。
- `tour` は途中で `Save` → 新しい世界に `Load` → 続行し、最後の hash が一致するかも見る。win-x64 で保存した物を wasm で読み、続けた結果も比べる。
- 違った時は、最初に違う刻み、列の名前、行、両方の bit を 16 進で出す。原因を 1 つの演算まで絞れたら、最小の再現を `stage3/repro/` に置く。**計算は直さない。**

### 4. 時間の測り方

- 各条件を、win-x64 と wasm（Node）で交互に 3 回ずつ、新しい process で流す。中央値、p95、最大と、3 回それぞれの値を残す。
- 測る前後に、段階 2 と同じく process の一覧を記録する。ほかの process は止めない。
- `.wasm` と site 全体の大きさ（そのままと gzip）、起動から最初の刻みまでの時間、memory の最大も記録する。
- ブラウザ用に `stage3/site/` を用意する。開くと 4 条件を順に流し、結果を JSON で画面と console に出す。`document.visibilityState`、`document.hasFocus()` も結果に入れる。描画はしない。

## 判断の線

Claude と利用者が使う。あなたは数値をそのまま報告し、合わせようとしない。

| 結果 | 次 |
| --- | --- |
| hash がすべて一致し、前面のブラウザで `stride-30k` の `step`＋`bridge` の p95 が 10 ms 以下 | ゲームのページ（three.js）につなぐ段階を勧める |
| hash は一致し、10 ms を超え 15.6 ms 以下 | 匹数を減らすか、重い所を見て相談する |
| hash が違う | 原因と、ゲームとして許せる差かを先に相談する |
| 15.6 ms を超える | いったん止める。複数 thread の見積もりを別に出す |

Node の値で線に届いても、Claude がブラウザで測るまでは決めない。

## 返す物

1. `stage3/`（project、写したゲームの変更、`build.ps1`、`measure.ps1`、`site/`）
2. `stage3/measure-NN/`：各回の JSON と log。失敗した回も残す
3. `stage3/report.md`：
   - 結果の表（条件 × win-x64／wasm × `step`／`bridge` の中央値・p95・最大と、wasm が何倍か）
   - hash の一致、保存と再開の結果
   - `game/` で変えた行の一覧と理由
   - 未確認のこと、Claude に確かめてほしいこと（ブラウザでの開き方と、成功の見分け方）
4. 最後の返事は 10 行以内

途中で行き詰まったら、そこまでの結果で報告してよい。原因が分からないまま回避策を重ねない。

## 着手前に Claude（Windows）が行うこと

この節は Claude 用。Astra は行わない。

1. worktree `webgpu-win` に未 commit の変更がないことを確かめ、`origin/engine` から `codex/webgpu-windows-stage3` を作る。
2. `git show 9c4ba46c:games/guinea-herd/<file>` で、`*.cs` を `artifacts/webgpu-win/stage3/game/` に写し、`SOURCE.txt` を書く。
3. 段階 2 の build が今の worktree で通ることを確かめる（足りない package があれば、利用者に download の許可をもらう）。
4. Astra を、この worktree だけに書ける設定で起動する。
5. 終わったら、hash と時間を自分で 1 回流し直し、前面の Chrome で `stage3/site/` を測る。報告だけを根拠に合格としない。
6. build した site は OS に依存しない。Mac の Claude に site を渡せば、Mac の Chrome と Safari でも同じページを測れる。

## 対象外

- 描画、ゲームのページへの接続、入力（次の段階）
- 複数 thread（`WasmEnableThreads` を含む）
- Mac での build（NativeAOT-LLVM に osx-arm64 の compiler がない）。Mac は、できた site をブラウザで測るだけにする。
