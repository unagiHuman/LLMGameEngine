# three.js（TSL）で書き、重い計算だけ compute へ変換する：進捗

branch `codex/js-tsl-compute`（`b1054c76` から）。未commit・未統合・SDK未公開。

## 狙い（2026-12-22 ユーザー方針）

three.js で書き、計算の重い所だけ C# と compute が裏で動く。ビルド時に変換する。途中の確認は Windows、最終は WebGPU ビルド。エンジンに `navigator.gpu` は作らない（12-21 の決定のまま）。

## 段階1：描画（確認済み）

`three/webgpu` + `three/tsl`（r174、無改造）の場面を、エンジンでは `forceWebGL` で動かす。1280x720 の1場面で Chrome の WebGL2 と平均差 0.000、>8 が 5 画素、>32 が 2 画素。Chrome の WebGPU と WebGL2 の差も同程度。

追加した WebGL2 の範囲：
- uniform buffer（std140、接続点 24、1ブロック 64 KB まで）。uniform にだけ使う小さい buffer は CPU 側に持ち、draw 時に frame の uniform 領域へ写す。
- `clearBufferfv/iv/uiv/fi`、`copyBufferSubData`、`getBufferSubData`、`fenceSync/clientWaitSync/deleteSync`（3 frame 後に完了）。
- `OffscreenCanvas` は名前だけ（作ると名指しで止まる）。
- 接続の無い、または小さすぎるブロックは `WEBGL2_BLOCK_WITHOUT_BUFFER` を出してその draw を飛ばす。

直した既存の不具合：`getContext` の前に canvas の大きさを決めたページは、エンジン側の canvas が 300x150 のままで GPU device を失った（`ErrorDeviceLost`、nvlddmkm 153）。`page-entry.js` と `game.js` で、作成時に大きさを送る。

## 段階2：計算（確認済み）

`gl.getExtension('ENGINE_compute')`：GLSL ES 3.10 の compute、storage buffer（接続点 16）、`dispatchCompute`。

TypeScript の関数1つを GLSL と WGSL へ変換する試作（`games/tsl-probe/compute/ts2compute.mjs`、git 外）。ミミズ1匹 = 8 節（目標へ引く力、うねり、長さの拘束 4 回、地面、整数 hash）。

- 1万匹、1 回後と 60 回後：エンジンと Chrome WebGPU の位置 32 万値が全て同一。JS との差は最大 0.10 mm（10万匹で最大 0.60 mm）。
- 速さ（60 回と読み戻し 1 回の合計を 1 回あたりに割った壁時計。GPU 単体の時間ではない）：10万匹で JS 73 ms、エンジン 3.7 ms、Chrome 3.3 ms。1万匹で JS 7.5、エンジン 0.24、Chrome 0.22 ms。
- JS 版の小数定数を単精度にそろえないと、比較の結果が GPU と変わる（地面に触れた回数 238,109 対 155,493）。変換器がそろえるようにし、155,494 になった。
- 対象外の書き方（例 `Math.random`）は、ファイルと行を示して止まる。

## 段階3：計算と描画の結合（確認済み）

`games/tsl-probe/worms/`（git 外）。compute が書く buffer を three.js に「作成済みの属性 buffer」として渡し（WebGPU は `backend.get(ib).buffer`、WebGL2 は `bufferGPU`。r174 の内部の名前なので、three.js の更新時は要確認）、CPU に戻さず instance 属性（vec4 x 8 節）として TSL の頂点で曲げる。影あり、1280x720。

- 120 回後の全節の位置：エンジンと Chrome WebGPU で hash が同一（1万匹、10万匹とも）。
- 絵の差：1万匹 >8 が 16 画素、10万匹 >8 が 19 画素（平均 0.000／0.001）。
- 1 frame の時間（30〜60 frame を連続で流し、最後に GPU を待った壁時計 / frame 数。3 回の中央値。画面表示・垂直同期は含まない）：

| | エンジン | Chrome WebGPU | エンジンで計算だけ JS |
|---|---|---|---|
| 1万匹（140 万三角形）計算＋描画 | 0.91 ms | 0.99 ms | 8.6 ms |
| 10万匹（800 万三角形）計算＋描画 | 5.2 ms | 4.4 ms | 未計測 |

三角形数は1回描く分で、影の描画で約2倍になる。

> **訂正（2026-12-22）**：この「計算＋描画」の時間は、影が最初の1回しか描かれていない条件の値だった（r174 は画面の更新番号ごとに1度しか影を描き直さず、計測の連続描画では番号が進まない）。影をほぼ含まない。毎回影を描く値は末尾の「遊べる版」を参照。計算だけの時間には影響しない。

## 未確認・次

- 匹同士の近傍探索（複数の kernel、atomic、並べ替え）、1 frame ごとの CPU 読み戻し、実際の画面表示での frame 間隔。
- 他の GPU、Mac、NativeAOT、製品ビルド、`engine` への統合と SDK。
- エンジンと Chrome の一致は同じ NVIDIA GPU 上の結果。別の GPU では sin などで差が出得る。
- 計算の変換を build に組み込み、ゲームからは関数を呼ぶだけにする入口。
- 変換器は試作。配列は `Float32Array`／`Int32Array` のみ、書き込みの重なりは検査しない。

## 回帰

`envlight-check` 5 件、`j9b-check`、mrt ページ（`chrome.txt` と全 22 行同一）が合格。mrt ページは `window.ready` を立てないので `page` では終了コード 1 になる（行の出力は完了している）。

## 今のゲーム（worm-weave）の計算を書き直す試行（2026-12-22）

置き場所は git 外の `games/tsl-probe/swarm/`。worm-weave 本体とエンジンのコードはこの試行では変更していない。

- 変換器 `ts2compute.mjs` に vec2／vec3／vec4、配列を読む補助関数、整数の atomic 加算、バッファ組の切替（交互の読み書き）、定数表、関数内の小さな配列を追加した。変換できない書き方は「file:行」で止まる。
- `src/swarm.ts` の6 kernel（焼き込み2、1歩、山への足し込み、山のぼかし、消去）で、元の GLSL の状態・節・山・濡れ・焼き込みを置き換えた。1 kernel の配列は最大8本。
- 元の GLSL（Chrome WebGL2）と、同じ入力・固定 dt で 990 frame 比較：10万匹で、形になった数・登り中・散った数の差は最大でも 93 匹、frame 719 以降は同数。1歩の位置差は中央値 約 0.02 mm 以下（最大 0.022 mm）。
- 束を張る場面だけ、10万匹中 510／655 匹が1歩で 5 cm 以上離れた。427／652 匹は、乱数の積の最後の1桁を動かすと束の付き場所の選択が変わる虫（全体では 11.6%）。式の違いではなく丸めの差と見る。
- 山の高さは元と違う（frame 240 の合計：元 240.7、新 321.2）。元の山だけ 32bit にすると 326.7 で揃う。元は 16bit float の加算で小さい量が落ちていた。新しい方は体積どおりなので、集まる途中の山が今のゲームより高い。
- エンジンと Chrome WebGPU：bit 一致ではない（焼き込みで最大 1.4 µm）。2万匹・12.6 秒後の各状態の匹数は同じ、位置差は p99 16 mm。絵の差 >8 は 1.0%（2万匹・立ち姿）、1.1%（10万匹・束）、4.3%（10万匹・山）。違いは主に地面の虫。エンジンは2回の実行で同じ hash。
- 速さ（10万匹・960万三角形・1280×720・立ち姿、60 frame×3 を2回、壁時計の中央値）：計算 エンジン 0.66–0.67／Chrome 0.51–0.52 ms、計算＋描画 2.72–2.92／2.51–2.53 ms。Chrome での元の GLSL の計算は 0.78 ms、同じ条件の新しい計算は 0.53 ms。
  - 上の「計算＋描画」は影がほぼ入っていない値（段階3の訂正と同じ理由）。
- 未確認：入力操作（自動の台本だけ）、引き寄せ（uPullT）と着地で崩れる場面の1歩比較、実表示、NativeAOT・製品ビルド、別 GPU。見た目は仮で、元の質感・後処理は TSL へ移していない。

## 遊べる版への移し替え（2026-12-22）

置き場所は git 外の `games/worm-weave-tsl/`（入口と確認方法は同所の README）。今のゲーム `games/worm-weave/` は変更していない。質感・画面効果・右クリックの操作を TSL／WebGPURenderer へ移した。

- 見た目（10万匹、1280×720、エンジンの新版と Chrome の今のゲーム）：立ち姿の平均色 93.2/75.9/63.8 対 93.3/76.0/63.8。束・引き寄せ後は >8 が 9.6〜12.3%（細い虫の位置の差が主）。山と這う場面は、山が体積どおり高い分だけ形が違う（承認済みの方針）。
- 濡れ：元は 16bit の丸めで早く乾いていた。32bit で同じ見た目になるよう、乾く速さを 0.035 → 0.057 にした。
- 操作：Windows の実行ファイルで記録した入力（束を張ってぶつける／這う／飛びつく）を新旧に再生し、同じ時刻に同じ動きが起きた。ぶつける・飛びつくの絵の差は >8 が 2.9〜3.5%。Chrome は実際のマウスとキーで、引き寄せる→ぶつける→崩れて這う→編み上がるまで確認。
- 影を毎回描いた時間（60 frame×3 の中央値、1280×720、壁時計、表示と垂直同期を含まない）：

| | エンジン（CoreCLR） | Chrome WebGPU |
|---|---|---|
| 立ち姿 全体 | 8.70 ms | 7.38 ms |
| うち計算 | 0.68 ms | 0.55 ms |
| うち描画（影を除いた描画） | 7.93（5.02） ms | 7.00（4.59） ms |
| 山 全体 | 8.83 ms | 7.31 ms |

- 実際のウィンドウ（1600×900、60Hz、25 秒）：間隔の中央値 16.7 ms、p99 18.3 ms、最大 42.5 ms（起動直後）。
- three.js r174 の WebGL2 backend は、MSAA の描画先の色だけを解決し奥行きを写さない（three.js 側の欠け。WebGPU は標本を直接読む）。そのため光の筋が明るくなり過ぎた。ゲーム側の `runtime.js` の `resolveDepth` で写す。
- Windows の実行ファイルは、統合後の公開 SDK で作り直した（下の節）。
- NativeAOT の実行ファイル：記録した入力の再生と、ウィンドウ表示の結果は `games/worm-weave-tsl/out/stats-aot.json`、絵は `out/aot-pair.png`。

## engine への統合と SDK の公開（2026-12-22）

- `engine` の `c3d9d1a8` に統合・push、SDK `20261222-115811-c3d9d1a`（ブラウザの部品つき、直前の公開版と同じ構成）を公開。
- 統合前の見直しで直した不具合：64 KiB 以下の uniform 専用 buffer を 64 KiB 超へ作り直すと、古い中身が使われ続けた。照合ページに `grown past 64 KiB` の行がある。
- 直前の公開 SDK と比べて中身が変わった DLL は `Engine.Js` と `Engine.Rendering.WebGL2` だけ（version の文字列を除く）。このため Engine.Three の回帰は再実行していない。
- 回帰：`envlight-check`・`j9b-check` 合格、mrt 22 行一致、compute のページ 8 行が Chrome と一致・5 行 ok。
- 新旧 SDK の絵：template、worm-weave、aose-stream、j22-pages、公式例の water・shadowmap・unreal_bloom・physical_transmission が全画素同じ（動く公式例は時計と乱数を固定）。公式例の animation_keyframes は、モデルの読み込みが終わる frame で絵が変わる（旧 SDK だけでも2通り）。4 回ずつで同じ絵が両方に出た。
- 描画の記録と提出の CPU 時間（毎 frame 4,000 個の mesh、3 回）：旧 9.58／9.45／8.79 ms、新 9.23／9.49／8.08 ms。
- 未確認：NVIDIA 以外の GPU、macOS、Vulkan の検証層。TypeScript を compute へ変換する道具は試作で、SDK に入れていない。

## 変換の道具を SDK へ（2026-12-22、branch `codex/js-compute-build`）

仕様は [js-compute-build-v1.md](../spec/js-compute-build-v1.md)、使い方は [tools/compute/README.md](../tools/compute/README.md)、最小例は `eng/binary-sdk/examples/js-compute/`（10万の火の粉）。

- 作者は `src/<name>.compute.ts` に関数を書き、ページで `engine/compute` の `computeOf` から使う。buffer は引数の名前で渡す。build と開発 session が自動で変換する。
- ブラウザ用は `publish-js-web.ps1`（導入版では `engine web <folder>`）。製品から、相対 path だけの静的なフォルダーを作る。

確認（SDK 候補、Windows、GPU 1台）：

- 虫のゲームの写しを新しい入口へ直した。記録した入力の 960 frame 目の絵は、公開中の SDK の製品と全画素同じ（生成物と下回りの計 539 行がゲームから消える）。Chrome WebGPU でも error なしで動いた。
- 最小例：CoreCLR と NativeAOT の絵は全画素同じ。エンジンと Chrome は、左上の文字を除いて差 >32 の画素が 0.0012%。
- 製品に `.compute.ts` と変換器は入らない。変換できない書き方では build が行番号つきで止まり、製品が成立しない（20 件の書き方は変換器だけでも確認）。
- 開発 session：保存から次の frame まで 0.6〜0.9 秒。壊れた kernel では前のページが動き続け、直すと戻る。
- 既存ページ（新旧 SDK）：template、worm-weave、公式例の physical_transmission・shadowmap・water・unreal_bloom が全画素同じ。`envlight-check`・`j9b-check` 合格、compute の照合ページの行は前回と一致。

確認の途中で見つけて直した不具合：

- `engine/compute` が buffer だけを three.js に渡し、数値の型が無いまま描画していた（vec4 の buffer を `attribute()` で読む時）。`engine/compute` が three.js の登録も済ませる。
- 描画の記録が途中で失敗すると、次の frame でプロセスごと落ちた（描画中の印が残り、別の command buffer で終了命令を呼んだ）。
- 失敗した frame の直後に直したページを保存すると、再読み込みせずに開発 session が終わった。

未確認：NVIDIA 以外の GPU、macOS、Chrome 以外のブラウザ、itch.io への実際の掲載（同じ形の下位フォルダーから配って確認）。TypeScript 5.7.3 の file は npm の原本と照合していない。

### 統合と公開

- `engine` の `ff895392` に統合・push、SDK `20261222-145617-9e46443`（ブラウザの部品つき）を公開。統合の直前に入った iOS 対応と描画のまとめ方（WholePasses、Metal だけ）を取り込み、その tree の SDK 候補で上の確認をやり直した（公開版との差は README・スキルの文書だけ）。
- Node.js の起動は `JsPageRuntime.cs` の `NodePageRuntime` へ移ったので、変換の道具（`JsTool`）もそれを使う。iPhone（JavaScriptCore）の上では変換を動かさない。変換済みの製品を iPhone へ載せる経路は未確認。

## 虫のゲームの切り替えとヌメリ（2026-12-23）

`games/worm-weave-tsl/`（git 外）を上の SDK と新しい書き方へ切り替え、粘液を足した。入れる前の写しは同所の `before-slime/`。

- 体：肌の上に clearcoat の膜（粗さ 0.2、水滴状のむら）。肌は暗く赤くした。画面で数 px しかない虫では膜を弱く鈍くし、ちらつきを抑える。
- 床：512×512（約 3 cm）の格子に、虫が触れた所の厚み・湿り・乾いた跡を持つ（kernel `spreadSlime`）。目地とくぼみに先にたまり、約 30 秒で乾き、鈍い跡が約 2 分残る。
- 速さ（10万匹、1280×720、40 frame×3 を交互に2回、CoreCLR）：立ち姿の全体 約 8.7 → 9.8 ms、計算 0.69 → 0.81 ms、描画 7.9 → 8.7 ms。
- 隣り合う frame の差（正面）：40 階調を超える画素 0.96% → 1.06%、80 を超える画素 0.16% → 0.25%。
- 未対応：人形・壁・台の上の濡れ、虫の間で糸を引く粘液。床の格子の外（16 m 四方より外）には跡が残らない。
- 製品（NativeAOT）：記録した入力3本（ぶつける・飛びつく・這う）が error なしで再生。ウィンドウ（1600×900 CSS px、出力 2000×1125、1008 frame）の間隔は中央値 16.7 ms、p99 18.3 ms、最大 242.7 ms（1 回だけの大きい値で、原因は未調査）。
- Chrome WebGPU：実際のマウスとキーで、引き寄せる→ぶつける→崩れて這う→編み上がるまで error なし。
- 見た目：反射が当たる角度では粘液に見えるが、上から見下ろすと茶色い染みに近い。画質は未受理。
