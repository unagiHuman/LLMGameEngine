# 作業指示書：WebGPU 魚群　ReefSchool の並列部分を wasm の C# にしてブラウザで動かす

2026-12-21。実装は GPT-6.3 Astra（Codex）、用意とブラウザでの確認は Claude、進めるかの判断は利用者が行う。

あなた（Astra）が今回行うのはこの指示書の範囲だけ。終えたら報告を書いて止まる。

## 背景

- ReefSchool（`C:\Users\tiger\UnityProj\games\reef-school-public`、commit `00c33cb`）は、TypeScript と three.js r174 で書いた 1 万匹の魚群。
  ブラウザでも engine の上でも同じページが動く。
- engine の上では、重い 3 つの method を `tools/offload` で C# に変換し、Fast ECS の worker で並列に動かしている（J18）。
  - `ts/school.ts:School.deposit`、`School.step`、`School.write`
  - 生成物は `game/offload/*.g.cs`。`Engine.Js.Offload` の `JSValue`（Node-API）、`F32`（typed array の生の pointer）、`OffloadLoop`、`JsRead`、`JsMath` を使う。
- **C# にするのは、並列にしたいこの一部だけ**（利用者の方針）。ページのほかの JS（three.js、描画、視点、粒子）は JS のまま。
- WebGPU 段階 1〜3（`artifacts/webgpu-win/stage1〜3/`）で、NativeAOT-LLVM の browser-wasm の build、Node とブラウザでの計測の作りができている。
  段階 2 の wasm は win-x64 とほぼ同じ速さ（1 thread）。

まだ分かっていないのは、ゲームのページの中で、変換済みの C# を wasm で呼べるか。呼べるならその速さと、JS と結果が合うか。

## 目的

ブラウザ版 ReefSchool で、3 つの method を wasm の C# に差し替えて動かす。次に数字で答える。

1. 3 つの method の結果は JS と合うか。engine の offload と同じ検査（呼び出しごと、同じ状態から、許容は絶対値か相対値で 1e-6 の大きい方）で見る。
2. 1 thread の wasm の C# は、JS より速いか遅いか。method ごとに、typed array の受け渡しにかかる時間も分けて出す。
3. 今の toolchain（offline）で、browser-wasm の C# を複数 thread で動かせるか。動かせるなら何倍になるか。

ゲームの TypeScript と、生成された `*.g.cs` は変えない。計算を速くするための書き直しもしない。

## 場所と守ること

- 作業場所は worktree `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win` だけ。
  - branch は Claude が用意する `codex/webgpu-fish`。基点は段階 3 の結果を含む `codex/webgpu-windows-stage3`。
- 新しい物はすべて `artifacts/webgpu-win/fish/` の下に置く（project、shim、script、site、計測、報告）。
  - `src/`、`eng/`、`tools/`、`artifacts/webgpu-win/stage1〜3/` は変えない。必要な file は写して使う。
  - engine の source が要る時は、`Compile Include` の link か ProjectReference で使う。
  - engine を変えないと進めない時は、その理由と、必要になる変更の場所を報告して止まる。
- ゲームの source は、Claude が `fish/game/` に写した物を使う（`game/src`、`game/ts`、`game/offload`）。`fish/game/SOURCE.txt` に commit と全 file の SHA-256 がある。写しも変えない。
- three.js は、公開 SDK の `js/three/r174` を Claude が `fish/three/` に写した物を使う（CDN は使わない）。
- network は使えない。package は段階 1〜3 で restore した物が `.cache\nuget\packages\` と `C:\Users\tiger\.nuget\packages\` にある。足りない物は、名前と、必要になった command の出力を報告して止まる。
- 環境変数と lock の方式は段階 2・3 と同じ（`stage2/environment.ps1`、参照先ごとの専用 lock、`--locked-mode`）。既存の lock、`eng/webgpu-toolchain.json`、`global.json` は変えない。
- 検査の条件を、通すために緩めない。失敗した回も残す。
- GPU を使う処理やブラウザの起動はしない（Claude が外で行う）。Node で動かす wasm の計測はしてよい。
- `engine` への merge、push、SDK の公開はしない。commit はこの branch にだけ行う。
  - git は権限を上げて `git -c safe.directory=* ...` で実行する。`artifacts/` は gitignore されているので `git add -f` で足す。
- commit に入れない物：`fish/game/` と `fish/three/` の写し（約 29 MB。`SOURCE.txt` だけ入れる）、build の出力、cache、`stage3/measure-02-claude` など段階 3 の下にある Claude の確認物。
- 文章と報告は日本語。code のコメントは短い英語でよい。

## 作る物

### 1. wasm の C#（`fish/offload-wasm/`）

- `fish/game/offload/*.g.cs` を `Compile Include` でそのまま取り込み、browser-wasm（NativeAOT-LLVM、段階 2・3 と同じ版。`EXPORT_NAME` は別の名前）と win-x64 の両方で build する。
- 生成された code が使う型（`OffloadMethod`、`OffloadCall`、`OffloadRuntime`、`JSValue` の使う所、`JsRead`、`JsWrite`、`F32`／`I32`、`OffloadLoop`、`IOffloadChunks`、`JsMath`、`JsNum`）は、次のどちらかで用意する。
  - `src/Engine.Js.Offload` の file のうち、Node に依存しない物（数の規則、配列、loop）は link で使う。
  - Node-API に依存する所（`JSValue`、`OffloadCall`、呼び出しの登録）は、`fish/offload-wasm/shim/` にブラウザ用の代わりを書く。名前と使い方は生成された code が compile できる形に合わせる。
- `JSValue` の代わりは、JS 側の object の表（handle）を介して、property の読み書きと method の呼び出しをする。wasm から JS を呼ぶ所は、emscripten の JS library などの import で作る。
- typed array は、JS の配列を wasm の memory に写して pointer を `F32`／`I32` に渡す。
  - C# が書いた配列は、JS を呼ぶ前（`this.updateGuide(t)`、`centroid.set(...)` など）と method の終わりに、JS 側へ書き戻す。
  - 写す時間と書き戻す時間は、計算の時間と分けて測る。
- 数の規則（`JsMath`、`JsNum`、float32 への丸め、chunk の大きさ、合計の順）は engine の物と同じにする。変えない。

### 2. ページへの差し替え（`fish/site/`）

- `fish/game/src` の page をそのまま使う。three.js は `fish/three/` を import map で指す。
- engine の `src/Engine.Js.Offload/js/offload.js` と同じやり方で、3 つの method を、prototype の差し替えで wasm 呼び出しに変える。ゲームの module 自体は変えない。
  - module の bindings（`ROCKS` など）を渡す仕組みが要るなら、ブラウザで同じことができる方法を作り、その方法を報告に書く。
- URL の切り替え：
  - `?offload=js`：差し替えない（元のページ）
  - `?offload=wasm`：3 つを wasm に差し替える
  - `?offload=verify`：毎回 JS と wasm を同じ状態から両方流して比べ、JS の結果で続ける（engine の verify と同じ）
  - `measure=1`：ページの既存の計測（64 tick 温めて 600 tick 以上）に、method ごとの時間（呼び出し回数、計算、写し、書き戻し）を足して `window.result` と画面と console に JSON で出す。`document.visibilityState`、`document.hasFocus()` も入れる。
- 開き方を `fish/site/README.md` に書く（file:// でなく、`fish/serve.mjs` などの小さな Node の HTTP server で配る。COOP／COEP の header を付けられるようにしておく）。

### 3. Node での確認（`fish/node/`）

ブラウザを開かずに、同じ wasm と同じ `school.js` を Node で動かす。描画の部分は読まない。

- `School` を、ページと同じ設定で 2 つ（`index.ts` の `big` と `small`）作り、決めた台本の時刻とカメラで 600 tick 進める。設定は `index.ts` から写し、写した行を報告に載せる。
- verify：毎回 JS と wasm を比べる。不一致の時は、最初の tick、method、配列の名前、添え字、両方の値（16 進の bit も）を出す。
- 時間：`js` と `wasm` を、新しい process で交互に 3 回ずつ流す。method ごとに中央値・p95・最大と、3 回それぞれの値を残す。写しと書き戻しを分ける。
- `.wasm` と site 全体の大きさ（そのままと gzip）、起動から最初の呼び出しまでの時間、memory の最大も記録する。

### 4. 複数 thread の確認（時間を区切る）

- 今の toolchain と package で、NativeAOT-LLVM の browser-wasm に thread を有効にした build ができるかを調べる（設定の名前、必要な package、エラー）。**1 時間で区切る。** 足りない package があれば名前を報告して止める。download はしない。
- できる時だけ、Node（`--experimental-wasm-threads` が要るなら付ける）で 2・4・8 thread の時間と verify を取る。できない時は、何が足りないかと、ほかの道（例：JS の Worker に分ける、WebGPU の compute）の見積もりを短く書く。実装はしない。

## 判断の線

Claude と利用者が使う。あなたは数値をそのまま報告し、合わせようとしない。

| 結果 | 次 |
| --- | --- |
| verify がすべて通り、1 thread の wasm が JS より速い | ブラウザで Claude が測り、ブラウザ版の既定にするか相談 |
| verify は通るが、1 thread の wasm が JS と同程度か遅い | thread の結果で、並列にする道を相談 |
| verify が通らない | 原因（数の規則か、受け渡しか）を先に相談 |

## 返す物

1. `fish/`（project、shim、`build.ps1`、`measure.ps1`、`node/`、`site/`）
2. `fish/measure-NN/`：各回の JSON と log。失敗した回も残す
3. `fish/report.md`：
   - 結果の表（method × js／wasm × 中央値・p95・最大、写しと書き戻し、wasm が何倍か）
   - verify の結果
   - shim の作りと、engine の `Engine.Js.Offload` から link した file／書き直した型の一覧
   - thread の調査の結果
   - 未確認のこと、Claude に確かめてほしいこと（ブラウザでの開き方と、成功の見分け方）
4. 最後の返事は 10 行以内

途中で行き詰まったら、そこまでの結果で報告してよい。原因が分からないまま回避策を重ねない。

## 着手前に Claude（Windows）が行うこと

この節は Claude 用。Astra は行わない。

1. 段階 3 の commit（`d6d59f78`）を確かめ、`codex/webgpu-windows-stage3` から `codex/webgpu-fish` を作る。
2. ReefSchool の `game/src`・`game/ts`・`game/offload` を `fish/game/` に、SDK の `js/three/r174` を `fish/three/` に写し、`SOURCE.txt` を書く。
3. この指示書を `plans/webgpu-fish-workorder.md` に置く。
4. 終わったら、Node の verify と時間を自分で 1 回流し直し、前面の Chrome で `?offload=js|wasm|verify&measure=1` を測り、絵を見る。報告だけを根拠に合格としない。

## 対象外

- ゲームの TypeScript、生成された `*.g.cs`、`tools/offload` の変更
- 描画を WebGPU（three.js の WebGPURenderer）に変えること
- engine への取り込み（結果を見て、別の指示書にする）
- Mac での build
