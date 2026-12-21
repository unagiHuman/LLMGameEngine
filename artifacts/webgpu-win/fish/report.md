# ReefSchool の3メソッドを NativeAOT-LLVM で実行した結果

2026-12-21、Windows、codex/webgpu-fish。**Node の同一状態比較は5,064回中、不一致0件。1スレッドの3メソッド合計は JS 4.84880 ms、wasm 5.06585 ms で、転送込みの wasm は中央値で約4.5%長かった。** 複数スレッド版はリンクで停止。ブラウザの動作、絵、実フレーム速度は未確認。

## 計測条件と結果

Core i7-13620H、Node v24.13.1。既定視点、大1,600匹＋小8,400匹。初期状態から180回（1/30秒）、固定1/60秒で64回の準備後、600 tick を採用。毎回新しい Node プロセスで JS → wasm を3組実行。verify は別プロセス。描画、LOD、粒子は読まず、カメラ・反発体・ShadeGrid.clear はメソッド計測外。カメラは各 tick の更新前の重心で決める。速度測定では各方式が自分の結果で進む。

[集計](measure-02/summary.json)の単位は ms/tick。各 tick の同じメソッドの2呼び出しを足し、各方式1,800点をまとめた。中央値は中央2点の平均、p95 は小さい順の ⌈0.95n⌉ 番目。倍率は JS 中央値 ÷ wasm 中央値で、1未満なら wasm が遅い。合計は同じ tick の6呼び出しを足してから集計した。

|メソッド|JS 中央値|p95|最大|wasm 中央値|p95|最大|倍率|
|---|---:|---:|---:|---:|---:|---:|---:|
|deposit|0.06155|0.07160|0.51470|0.09630|0.12980|0.82580|0.639|
|step|4.39520|4.94690|6.74820|4.41865|5.01770|6.35850|0.995|
|write|0.37595|0.45050|0.92880|0.53350|0.66630|2.98650|0.705|
|合計|4.84880|5.43410|7.20700|5.06585|5.73510|7.80610|0.957|

wasm の内訳。各欄は中央値 / p95 / 最大。JS は写し・書き戻しとも0で、計算時間は上表の JS と同じ。

|メソッド|計算と呼び出し|JS → wasm|wasm → JS|
|---|---:|---:|---:|
|deposit|0.07605 / 0.10170 / 0.80730|0.01550 / 0.02410 / 0.47380|0.00410 / 0.00610 / 0.09670|
|step|4.14160 / 4.72100 / 6.07230|0.08480 / 0.11270 / 0.63760|0.18530 / 0.23450 / 0.93160|
|write|0.46660 / 0.57800 / 2.91380|0.05110 / 0.07760 / 0.34340|0.01350 / 0.02000 / 0.33290|

計算欄は合計から typed array の両方向のコピー区間を引いた値。ハンドル操作、JS コールバック、普通の配列の列への変換などを含む。各分位は独立に計算した。step は転送を引くと JS より短く、転送を含めると僅かに長い。write は計算欄だけでも JS より長い。

### 各回の記録

各欄は中央値 / p95 / 最大。各行の JSON に各メソッド1,200件の生値、1呼び出し単位と tick 単位の統計、内訳を保存した。

|回|deposit|step|write|合計|
|---|---:|---:|---:|---:|
|[JS 1](measure-02/js-1.json)|0.06000 / 0.06660 / 0.20500|4.37340 / 4.97830 / 6.26870|0.37480 / 0.46180 / 0.92880|4.82005 / 5.44170 / 6.71090|
|[wasm 1](measure-02/wasm-1.json)|0.09700 / 0.12550 / 0.51300|4.40895 / 4.93120 / 6.19450|0.53620 / 0.62940 / 2.78430|5.05355 / 5.66220 / 7.25830|
|[JS 2](measure-02/js-2.json)|0.06520 / 0.07730 / 0.51470|4.39635 / 5.00210 / 6.09530|0.37490 / 0.46850 / 0.88060|4.85455 / 5.46700 / 6.81320|
|[wasm 2](measure-02/wasm-2.json)|0.09680 / 0.13100 / 0.26150|4.41210 / 5.06190 / 6.35850|0.53600 / 0.68190 / 2.96260|5.05835 / 5.78490 / 7.80610|
|[JS 3](measure-02/js-3.json)|0.06040 / 0.07110 / 0.21930|4.41670 / 4.83950 / 6.74820|0.37885 / 0.43780 / 0.90510|4.87365 / 5.29580 / 7.20700|
|[wasm 3](measure-02/wasm-3.json)|0.09545 / 0.13150 / 0.82580|4.45080 / 5.00020 / 6.13710|0.52850 / 0.68630 / 2.98650|5.10075 / 5.70730 / 7.60430|

Node プロセス起点から最初の step 入口まで（performance.now、ms）は JS 61.9543 / 61.6376 / 60.5492、wasm 88.6993 / 85.7900 / 86.0787。初回完了までの値も firstDoneMs に保存。実行終了時に取得したピーク常駐メモリ（maxRSS × 1024、byte）は JS 60,571,648 / 60,465,152 / 60,682,240、wasm 122,826,752 / 122,642,432 / 122,810,368。verify は132,014,080。縮まない wasm 線形メモリは各回62,259,200 byte。

[最終配信サイズ](measure-03/sizes.json) は Fish.wasm が1,339,783 byte、gzip が489,017 byte。サイト全31ファイルは29,076,570 byte、gzip が26,670,730 byte。配信する HTML、末尾追加済みモジュール、使用する three.js 本体とライセンス、地面画像7枚等を含む。gzip は各ファイルをレベル9で圧縮した合計。サーバーは非圧縮で配る。

## 一致検査

[初回](measure-01/verify.json)と[本計測](measure-02/verify.json)は各5,064呼び出し成功。初期180、準備64、計測600を全て検査した。各メソッド1,688回で、標本の各フィールドの有限な最大絶対差は0。JS の結果で次に進む検査なので、独立に長時間動かした場合の一致は未確認。

Engine.Js.Offload/js/offload.js と同じく、this と配列以外のオブジェクト引数から typed array、数値、ベクトルを保存する。JS 実行後に開始状態を復元し、wasm 実行後に各要素、ベクトル成分、戻り値を照合して JS の結果へ戻す。等値、双方 NaN、または差が max(1e-6, |JS| × 1e-6) 以下なら一致。初回不一致は tick、匹数、メソッド、名前、添え字、両値、型に応じた16進表現で記録する。初期化は tick −180〜−1、準備は0〜63、計測は64〜663。[負例](measure-02/check.log)で検出と復元を確認した。

### 台本の出典

[台本](node/scenario.mjs)の設定は game/ts/index.ts の24行目から default=14、50〜67行目から次の行をそのまま使用。273〜274行目の既定カメラ、293・298〜303行目の反発体と呼び出し順、308〜312行目の初期化を採用した。既定視点では大群に hero の反発はなく、小群に直前の大群の重心を渡す。ページの356〜364行目の可変時間は Node では初回と同じ1/60秒に固定した。

```ts
const TWO_PI = Math.PI * 2;
const big = new School({
  count: 1600, seed: 11, lenMin: 0.52, lenMax: 0.82,
  cruise: 0.62, minSpeed: 0.3, maxSpeed: 1.6,
  rNear: 1.6, rSep: 0.9, maxNb: 9,
  wSep: 1.6, wAli: 1.1, wCoh: 0.35, wHome: 0.9, wHead: 0.35,
  radii: [8.0, 3.6, 6.0], stride: 0.62, amp: 0.075, camRadius: 2.6,
  path: (t, o) => { const a = TWO_PI * t / 105 + 0.6; o.set(4 + 12.5 * Math.cos(a), -7.0 + 0.9 * Math.sin(2 * a + 1), -4 + 8.5 * Math.sin(a)); },
}, VIEW_T0[view] - 6);
const small = new School({
  count: 8400, seed: 23, lenMin: 0.15, lenMax: 0.22,
  cruise: 0.42, minSpeed: 0.18, maxSpeed: 1.3,
  rNear: 0.5, rSep: 0.24, maxNb: 8,
  wSep: 1.5, wAli: 1.4, wCoh: 0.4, wHome: 1.1, wHead: 0.4,
  radii: [3.5, 2.7, 3.3], stride: 0.55, amp: 0.09, camRadius: 1.0, floorClear: 1.3,
  path: (t, o) => { const a = -TWO_PI * t / 95 + 2.4; o.set(-1.5 + 7.5 * Math.cos(a), -9.8 + 0.7 * Math.sin(1.7 * a), 1.0 + 6.0 * Math.sin(a)); },
}, VIEW_T0[view] - 6);
const shadeGrid = new ShadeGrid();
```

## 実装とビルド

- [Fish.csproj](offload-wasm/Fish.csproj) が game/offload/*.g.cs 全4本を直接取り込む。Engine.Js.Offload の OffloadArrays.cs（F32、F64、I32、JsRead、JsWrite、JsArrayRead、OffloadException）、OffloadNumbers.cs（JsNum、JsMath）、OffloadLoop.cs（IOffloadChunks、OffloadLoop）をリンク。Engine.Simulation.Fast をプロジェクト参照し、FastJobPool(1) と256行のチャンク、合計順、float32 の丸めを維持した。
- [shim](offload-wasm/shim/) で OffloadMethod、OffloadCall、OffloadRuntime、JSValue と型判定用列挙を用意した。生成物の初期化子で登録し、createFish のエクスポートから呼ぶ。imports.js の Emscripten import は JS 側の呼び出しごとの表でプロパティ、添え字、数値、メソッドを扱う。インスタンスの番号は WeakMap で維持する。win-x64 はコンパイル確認のみ。実行には JS ホストが必要。
- [受け渡し](site/bridge.mjs)はこの版の2群、固定の配列と共通 ShadeGrid 専用。メソッドと群ごとに初回確保した領域を再利用し、各呼び出しで対象配列を転送する。出力候補は step の更新配列、deposit の acc、write の inst と shade。updateGuide と centroid.set の直前、および終了時に書き戻す。最初のコールバック前や最後の重複分も計測に含む。これらの JS コールバックは typed array を変更しない。
- [配信](serve.mjs)と[Node ローダー](node/load.mjs)は同じ [末尾追加](bindings.mjs) を使う。読み込んだ文字列の末尾に school.js の ROCK_TOPS、world.js の grid の export だけを足す。ROCKS は既存の export。元のファイルは不変。先に School.prototype を設定してからページの index.js を読む。JS 単独は元のまま、計測時だけ時計を挟む。Node は school、world、util とローカルの three.js だけをゲームに使う。
- 段階3の出力分離と lock を基に、Fish の依存だけに絞った専用 lock と参照先ごとの browser lock を用意。ローカル2箇所だけから --locked-mode で復元。[win-x64](build-01/build-win.log) と [browser-wasm](build-01/publish-browser.log) 成功。出力は out/win-x64/Fish/bin/Release/net10.0/win-x64/Fish.dll、out/browser-wasm/site/Fish.js・Fish.wasm。ビルド出力はコミット対象外。
- [コピー照合](measure-02/check.log)でゲームと three.js の65ファイルが SOURCE.txt と一致。一覧自身の行だけが不一致（記載 e1c3c10c…、実体 7dd3d167…）。用意された一覧は変更していない。

## 複数スレッド

1時間の範囲内で `pwsh -NoProfile -File ./build.ps1 -Run build-02 -Threads` を試した。固定 .NET SDK 10.0.403、Emscripten 3.1.56、Microsoft.DotNet.ILCompiler.LLVM と runtime.win-x64 / runtime.browser-wasm の同パッケージ 10.0.0-rc.1.26357.1。WasmEnableThreads=true により Microsoft.NETCore.Native.targets がコンパイルとリンクに -pthread を付ける。worker 環境と PTHREAD_POOL_SIZE=7 も指定。復元成功後、[publish が64.52秒で失敗](build-02/publish-browser.log)。

```text
wasm-ld : error : --shared-memory is disallowed by allocheap.cpp.o because it was not compiled with 'atomics' or 'bulk-memory' features.
```

[両キャッシュの確認](build-02/runtime.log)で runtime.browser-wasm.Microsoft.DotNet.ILCompiler.LLVM の libPortableRuntime.a は同一 SHA-256 で、どちらにも allocheap.cpp.o がある。共有メモリ対応でコンパイルしたランタイムが必要。手元に対応版はなく、別の配布パッケージ名は確認できない。検査を無効化せず停止したため、2・4・8スレッドの verify と倍率は未測定。

別案の概算は実装と検証で、JS Worker に2群の step を分ける案は数日。共通の陰影グリッドの同期と、8,400匹側に仕事が偏る点が課題。WebGPU compute は格子構築、近傍探索、合計順、描画への接続と数値検証を含め数週間を見込む。どちらも未実装で速度は未測定。

## Claude に依頼する確認

[手順](site/README.md)に従い Node を再実行し、`node serve.mjs 8080` で配信する。Chrome 前面で `http://127.0.0.1:8080/?offload=verify&measure=1` の verify.pass、5,064回、一致失敗0件、各メソッドの計測1,200回、表示とフォーカスの履歴を確認。js と wasm でも同条件で frameMs、intervalMs、メソッド時間と絵を比較する。

コピーされたページには180回の初期化と描画ループがあり、指示書記載の計測処理はなかった。page.mjs から描画コールバックを包み、64フレーム後から600フレームを記録した。[初回の模擬検査](measure-02/page-js.log)では window.result に JSON 化で消える undefined の項目が残った。表示用 JSON を読み戻して統一し、[最終確認](measure-03/)で3モードとも一致した。変更は配信物のうち page.mjs のみ。本計測の Node コード・wasm は同一。模擬検査は Node 内で描画を台本に置き換えており、実際のページ表示、GPU、フォーカス、可変 dt での動作は未確認。

## Claude の確認（2026-12-21）

- Node の再計測（`measure-90`）：verify は 5,064 回で不一致 0。3 method 合計の JS ÷ wasm は 0.96（wasm が約 4% 遅い）。報告と同じ。
- ブラウザ（Claude desktop の browser pane、Chromium 156、表示中、keyboard の focus は無し）：
  - `?offload=verify&measure=1`：`ok`、600 tick、verify pass、5,064 回、`first` null、各 method 1,200 回。
  - 1 tick あたりの中央値（大小 2 群の合計）：JS は deposit 0.04・step 4.87・write 0.41 ms、wasm は deposit 0.11・step 4.67（写し 0.16、書き戻し 0.21 を含む）・write 0.57 ms。frame の処理時間の中央値は JS 5.75 ms、wasm 5.76 ms で同じ。
  - wasm の絵：群れ、海底の光の模様、岩が描かれ、崩れは見られない（既定視点 1 枚だけを確認）。
- 結論：1 thread の wasm は JS と同じ速さで、C# にする利点は出ない。利点は並列にして初めて出るが、今の NativeAOT-LLVM の runtime は共有 memory に対応していない（`allocheap.cpp.o` に atomics が無い）。
- `game/SOURCE.txt` から、自分自身の行（書いている途中の hash）を消した。
