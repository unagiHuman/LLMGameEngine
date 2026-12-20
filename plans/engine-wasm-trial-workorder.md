# 作業指示書：C# の計算を WebAssembly で動かす試作

2026-12-20。実装は GPT-6.3 Astra（Codex）、用意・ブラウザでの確認・判断の材料作りは Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのは**段階 1 だけ**。終えたら報告を書いて止まる。段階 2 は、利用者の許可が出てから別に頼む。

## 目的

guinea-herd の計算（群れ、草、家畜、石）を、ブラウザと同じ WebAssembly で動かし、次の 2 つに数字で答える。

1. 64 Hz（1 刻み 15.6 ms）に、何匹まで間に合うか。
2. 計算結果が、Mac で直接動かした時と 1 bit も違わないか。

絵は出さない。速くするための書き直しもしない。「今のコードをそのまま移すとどうなるか」を知るための試作。

## 場所と守ること

- 作業場所は `/Users/isaoohta/LLMGameEngine/artifacts/mac/wasm-trial/`（以下、試作フォルダー）だけ。外のファイルは読めるが、書き換えない。
- 開発中のゲーム `artifacts/mac/games/` の下には一切書かない。使うのは、試作フォルダーに写した `game/` だけ。
- network は使えない。package や道具を足さない。足りない物があれば、名前と、必要になった command の出力を報告して止まる。
- git の操作はしない。
- engine の source（`/Users/isaoohta/LLMGameEngine/artifacts/worktrees/sdk-main/src`）は読んでよい。変えない。
- 計算の式、順序、chunk の大きさ、数値を変えない。速さや一致のために必要に見えても、変えずに報告する。
- 検査の条件を、通すために緩めない。失敗した記録も残す。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 用意されている物（Claude が着手前に置く）

| 物 | 内容 |
| --- | --- |
| `dotnet/` | .NET SDK 10.0.403 の写しに、workload `wasm-tools` を入れた物 |
| `env.sh` | `DOTNET_ROOT`、`PATH`、`NUGET_PACKAGES` などを試作フォルダーの中に向ける |
| `hello/` | 外で AOT publish と実行が通った、最小の browser-wasm project。設定の見本 |
| `game/` | 開発中の `artifacts/mac/games/guinea-herd/` の、区切りのよい版の写し（`guinea-herd-play*` は控えで、`stride` の台本がない物がある）。`SNAPSHOT.txt` に元の場所、日時、全 file の SHA-256 |
| `sdk/` | `artifacts/mac/engine-sdk/20261220-3cff244-osx-arm64/` の写し |
| `bridge/FastRenderBridge.cs` | engine の `src/Engine.Js.Ecs.Fast/` からの写し |

最初に `source env.sh`、`dotnet --version`、`hello` の publish と実行を確かめる。通らなければ、直そうとせず出力を付けて報告する。

## 分かっていること（コードで確認済み）

- `Engine.Simulation.Fast`、`Engine.Physics.SoftStep`、`Engine.Numerics.Deterministic` に、OS の機能の直接呼び出しはない。SIMD は `Vector128` だけ。
- `FastJobs` は thread 数 1 で worker を作らず、呼んだ thread で順に動く。ただし `AutoResetEvent` は 1 つ作る。
- `SoftWorld` は `Scheduler` が null なら呼んだ thread だけで動く。
- `FastRenderBridge.cs` が使う engine の型は `Engine.Simulation.Fast` だけ。同じ DLL の `FastJsGame.cs` は Node と窓に依存する。
- `Pasture.cs`、`Valley.cs`、`Program.cs` は、窓を開く入口で `JsGame` を使う。計算の部分は使わない。
- `RunAudit.cs` の `--herd-test` は、窓なしで計算を流し、256 刻みごとに `Save()` の SHA-256 を取る。比較の手本になる。

## 分かっていないこと（試して報告する）

- 1 thread の browser-wasm で、`AutoResetEvent` を作れるか。`Interlocked`・`Volatile` が期待どおりか。
- `AggressiveOptimization` の付いた method が、AOT で compile されるか。interpreter に落ちると大きく遅くなる。
- `sdk/lib` の DLL を browser-wasm の project からそのまま参照できるか。
- float32 の結果が arm64 と同じになるか。特に NaN の符号と payload、`Sqrt`、`float` から `int` への変換。

## 段階 1 で作る物

### 1. 共通の計測コード

`trial/` に project を 2 つ作る。`trial/native`（osx-arm64）と `trial/wasm`（browser-wasm）。**計算、入力、計測の source は同じ file を両方で compile する。** 違ってよいのは、起動と結果の受け渡しだけ。

- 参照する engine の DLL は、計算に要る物だけ：`Engine.Simulation.Fast`、`Engine.Numerics.Deterministic`、`Engine.Physics.SoftStep`、`Engine.Core`。`FastRenderBridge.cs` は source で入れる。Node、窓、Vulkan の DLL は入れない。
- `game/` の窓の入口は、写しの中で `#if` で外す。変えた行は全て報告に載せる。
- `EngineNumericRules` は有効のまま。warning 0。
- wasm は Release、`RunAOTCompilation=true`、SIMD 有効、1 thread。trimming で `System.Text.Json` の匿名型が壊れるなら、結果は文字列を組み立てて返す。
- 起動時に、`Vector128.IsHardwareAccelerated`、thread 数、runtime の版を出力する。

### 2. 流す内容

入力は `Tape` の自動の台本を使い、時計や乱数に頼らない。すべて thread 数 1。

| 名前 | 条件 | 長さ |
| --- | --- | --- |
| `stride-30k` | `--auto stride --start 30000` | 準備 64 刻み＋計測 384 刻み |
| `stride-70k` | 同じく 70000 | 同じ |
| `stride-100k` | 同じく 100000 | 同じ |
| `tour` | `--auto --start 30000` | 終わりまで。橋、球、石垣を通る |

`stride` は、匹数を変えずに走り続ける台本。写しで `--auto stride` を受け付けなければ、写す版の誤りなので報告して止まる。

1 刻みごとに、次を分けて測る。

- `step`：`Pasture.Step`
- `bridge`：`Snapshot`＋`Sync`＋`Write(0.5f)`。`WriteThreads` は 1

### 3. 結果の一致

- 64 刻みごとと最後に `Save()` の SHA-256 を取り、native と wasm で比べる。hash の計算は時間に含めない。
- `tour` は橋の途中と球の途中で `Save` → 新しい世界に `Load` → 続行し、最後の hash が一致するかも見る。native の保存を wasm で読み、続けた結果も比べる。
- 違った時は、最初に違う刻み、列の名前、行、両方の bit を 16 進で出す。原因を 1 つの演算まで絞れたら、最小の再現を `trial/repro/` に置く。**計算は直さない。**

### 4. 時間の測り方

- 実行は Node 24（`/usr/local/bin/node`）。ブラウザは sandbox で動かないので、Claude が外で測る。そのための `trial/web/index.html` を用意する。ページを開くと同じ 4 条件を流し、JSON を画面と console に出す形にする。
- 各条件を native と wasm で交互に 3 回ずつ。中央値、p95、最大と、3 回それぞれの値を残す。
- 測る間は、ほかの build や試験を動かさない。`pgrep -f 'GuineaHerd.dll|dotnet|codex'` の結果と `sysctl vm.loadavg` を前後に記録する。自分以外の重い処理があれば、終わるのを待つ。10 分待っても空かなければ、その状態で測り、重なったことを書く。**ほかの process を止めない。**
- 最初の 1 刻み、`.wasm` と全 file の大きさ（そのままと gzip）、起動から最初の刻みまでの時間、memory の最大も記録する。
- AOT が効いているかを確かめる。interpreter だけの build も 1 回作り、`stride-30k` の短い実行で比べる。差がなければ AOT が効いていないと疑う。

## 判断の線

Claude と利用者が使う。あなたは数値をそのまま報告し、合わせようとしない。

| 結果 | 次 |
| --- | --- |
| hash がすべて一致し、`stride-30k` の `step`＋`bridge` の p95 が 10 ms 以下 | 段階 2 を勧める |
| hash は一致し、10 ms を超え 15.6 ms 以下 | 匹数を減らすか、重い所を見て相談する |
| hash が違う | 原因と、ゲームとして許せる差かを先に相談する |
| 15.6 ms を超える | いったん止める。複数 thread の見積もりを別に出す |

Node の値で線に届いても、Chrome と Safari の値が出るまでは決めない。

## 返す物

1. `trial/`（2 つの project、共通 source、`web/`、`build.sh`、`run.sh`）
2. `trial/results/`：各回の JSON と log。失敗した回も残す
3. `report.md`：
   - 結果の表（条件 × native／wasm × `step`／`bridge` の中央値・p95・最大と、wasm が何倍か）
   - hash の一致、保存と再開の結果
   - 「分かっていないこと」4 点への答え
   - `game/` で変えた行の一覧と理由
   - 未確認のこと、Claude に外で確かめてほしいこと
4. 最後の返事は 10 行以内

途中で行き詰まったら、そこまでの結果で報告してよい。原因が分からないまま回避策を重ねない。

## 段階 2 の予告（今回は作らない）

段階 1 の作りを段階 2 で捨てずに済むよう、知っておくだけでよい。

- 同じ計算を three.js のページ（WebGL2）につなぎ、Chrome で 3 万匹を遊べるようにする。
- つなぎは `ecs.js`。今は配列ごとに独立した `ArrayBuffer` を受け取る。WebAssembly では 1 つの memory の中の位置と長さになるので、view を受け取る形に変える。memory が伸びると古い view は使えなくなる。
- ゲームの `.ts` は、Node が型を取り除いて読んでいる。ブラウザには、型を取り除いた `.js` を渡す手順が要る。
- 時計、入力、`ctx.SetGlobal` で渡している初期値を、ページ側で用意する。

## 着手前に Claude が行うこと

この節は Claude 用。Astra は行わない。

1. **利用者に、着手の時期と `wasm-tools` の download の許可をもらう。** 大きさは導入前に確かめて伝える。コンテストの締切（2026-12-22 05:00）までは、ゲームの作業と測定を優先する。
2. `.tools/dotnet` を試作フォルダーに写し、写しの方だけに `wasm-tools` を入れる。ゲームが使う `.tools/dotnet` は変えない。nuget.org に、10.0.14 の Mono の browser-wasm runtime と、osx-arm64 用の AOT compiler・Emscripten 3.1.56 の部品があることは確認済み。導入は未実施。
3. `hello` を、network を切った sandbox と同じ条件で AOT publish できるまで確かめる。
4. ゲーム側のセッションに知らせ、区切りのよい版を `game/` に写す。この指示書も試作フォルダーに写す。
5. Astra を、試作フォルダーだけに書ける設定（`workspace-write`）で起動する。
6. 終わったら、hash と時間を自分で 1 回流し直し、Chrome と Safari で `trial/web/` を測る。報告だけを根拠に合格としない。

既存の browser 用 build（`eng/build-browser-host.ps1`）は NativeAOT-LLVM を使う。その compiler は osx-arm64 用の配布がない（2026-12-20 に配布元の一覧で確認）ため、Mac での試作は Mono の AOT で行う。製品の方式をどちらにするかは、この試作では決めない。
