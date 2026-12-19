# J20：engine の V8 と Chrome の JS の速さを比べる道具

- `bench.cjs`：three.js も WebGL も使わない小さな JS の bench（property の読み書き、16 個の数の行列の掛け算、三角関数、多態の呼び出し、closure、短命の object、比較関数の並べ替え、typed array への書き込み）。同じ file を engine の V8・node.exe・Chrome で動かす。
  - engine：`Samples.ThreeJs js-bench <out.json> [--v8 "<flags>"] [--affinity <hex>] [--script <file>]`。V8 の版・build の設定・heap も書く。`--script` で別の bench（`module.exports` か ESM の `default` が `(opts) => {cases, sum}` の物）を動かせる。
  - node.exe・Chrome の側の script と結果は `artifacts/js-v8-speed/`（commit していない）。
- `page-stats` に足した物：
  - `jsThreadCpus`：JS の thread が各 frame の初めと終わりにいた論理 CPU と、その効率の級（hybrid の CPU では低い級が E-core）。
  - `--js-profile <file.cpuprofile>`：page の thread の中で `node:inspector` の V8 CPU profiler を使い、page の準備ができてから終わりまでを記録する。sampling の間隔は 100 µs を頼んでも約 0.8 ms になる。関数ごとの絶対の時間は page の計測より大きく出る（割合として読む）。
  - `--node-args "<flags>"`：`JsWebGl2Host.NodeArgs`（libnode の platform の引数、例：`--trace-opt --trace-deopt`）。`--cpu-prof` は embedding の runtime では file を書かなかった。
