# ts2cs の拡張と Engine.Three の API 追加（2026-12-22）

目的：JIT の無い環境（iOS など）へ TS のゲームを機械的に C# へ変換するための、変換できる書き方と受け側の API を広げる。

## 結果

| 確認 | 結果 |
| --- | --- |
| 変換が止まる数 | ts-fish-1 58→5、ts-fish-2 70→5、j22-fish 92→27、fish-school-simulator 513→189、fish-school-win 474→158 |
| 残る停止 | 音声、HTML/DOM の UI、`any`、generator など。ts-fish-1/2 は HTML のヘルプだけ |
| 計算（node + three.js r174 と C#） | 書き方の例 9 行、数学 API 90 行が一致 |
| 絵（同じ TS を js-three と変換後の C# で、t = 1 秒、1280×720） | 加算合成の面を除き最大差 3 段、2 段を超える画素 2。加算合成の面は線形 HDR の合成のため平均 19.7 段の差（既知） |
| 鹿（ts2cs-deer） | runtime の file 以外は前と同一の出力 |
| 回帰 | 保存 IR 280、replay 114、終了値 35 が一致。既定画像 6 枚は公開中の SDK と同一。割り当ての検査に合格 |
| 速さ | 4 本×2 view×2 回で差は計測の揺れの範囲 |

## 描画して見つけて直したもの

`./assets/` のパス、`List`・`double[]`・`Color[]` の配列 uniform、near が負の `OrthographicCamera`、`transparent` なしの合成、
標準材質の加算・乗算・custom 合成（名前が 64 文字を超えて Cook できなかった）、instance 属性と `receiveShadow = false` の組み合わせ、
`InstancedInterleavedBuffer.setUsage` の型、ひな形の class 名との衝突。

## 残り

- 変換した魚群と JS 版の差は、魚の輪郭の位置のわずかなずれが中心（下の節）。長い時間の動きのずれは未確認。
- WebGPU では varying が 9 個を超える材質（魚群に 1 つある）は確かめていない。
- 音声、DOM の UI と入力の置き換え、iOS の描画の土台は未着手。
- ts2cs の SDK への同梱は未決定。

## 直交カメラと全画面パス（同日の続き）

変換した魚群ゲーム（ts-fish-2）が描けるようになった。同じ TS の JS 版と、t = 1 秒、1280×720 で比べた。

| 視点 | 平均差（段） | 16 段を超える画素 | 画面の平均色の差 |
| --- | --- | --- | --- |
| 既定 | 1.60 | 1.7% | 0.1 段以内 |
| 主役の魚 | 1.54 | 2.5% | 0.1 段以内 |
| 群れ | 2.15 | 2.7% | 0.1 段以内 |
| 直交カメラだけの小さなシーン | 0.09 | 0（最大 5 段） | 0.1 段以内 |

エンジンで直したもの：

- `OrthographicCamera` のシーンを、`DepthTexture` の無い描画先と画面へ描ける。`depthBuffer: false` の描画先は `depthTest: false` の材質だけなら描ける（違えば `THREE_TARGET_DEPTHLESS`）。
- 三角形 1 枚の全画面パスと、`position.xy * 0.5 + 0.5` の uv。
- varying の数の上限を device の値に合わせた（以前は 9 個で固定）。
- `side` と `transparent` を `Create()` の終わりまで変えられる。
- main が MSAA のとき、offscreen の描画で半透明を拒否していた。
- `clear()` を呼ぶフレームで、同じ材質の全画面パスがすべて最後の uniform の値で描かれていた（ぼかしが縦だけになり、bloom が全体を明るくした）。確認項目 `three-per-call-values-after-clear` を追加。

ts2cs で直したもの：`1 / renderTarget.width` が C# の整数の割り算で 0 になっていた。Engine.Three の int のメンバーを `engine-api.json` の `intMembers` に載せ、小数で割る。

## 2026-12-22：mac-port の変更との統合

iOS 対応（`mac-port`）で直した数の計算と、この文書の広げた範囲を、両方残して 1 つにした。

- 型付き配列と整数の計算は、倍精度で計算して最後に 1 回だけ変換する。`Engine.Three` の整数の値（`renderTarget.width` など）にも同じ規則を使う。
- `a[i++] += x` のように添字が何かを変える書き方は、止めずに、添字を 1 回だけ計算する C# を出す（`Js.once`）。
- 配列・文字列・`Map`・`Math` の method は、ランタイムにある物だけを通す。以前は変換を通って C# のビルドで落ちていた `copyWithin`、初期値の無い `reduce` などを、変換の時点で止める。
- 確認：`tests/run.mjs` はすべて成功、`tests/behaviour.mjs` は JavaScript と C# の出力 114 行が一致。魚群ゲームの 3 つの画面と直交カメラの例は停止 0。

Mac と iPhone での作り直しは、この統合の後には未確認。

## 2026-12-23：軽い入力と標準機能、GTAO・SSR・TAA・CSM

- 足した書き方：型を宣言した `JSON.parse`、`a.f.bind(a)`、`Pick<PointerEvent, …>` と `pointerId`、window の pointer・click・wheel、`WeakMap`、`copyWithin`、`Number.isInteger`、`String.fromCharCode`、`/re/i.test`、初期値の無い `reduce`、`Object.assign` の文、`.ts` の import、`export { … }`、`TextMetrics`。写し方は `tools/ts2cs/README.md`。
- `JSON.parse` は型の違う値で例外を投げる（JS はそのまま進む）。
- 対応表に `GTAOPass`、`SSRPass`、`SSAARenderPass`、`TAARenderPass`、`CSM`。

停止の数（同じ入力、前 → 後）：

| ゲーム | 前 | 後 | 残りの主な理由 |
| --- | --- | --- | --- |
| fish-school-simulator | 202 | 120 | 音声、HTML の画面、generator、型の無い JSON |
| fish-school-win | 170 | 111 | 同じ |
| j22-fish | 27 | 27 | 音声、HTML の画面だけ |
| ts-fish-2 | 5 | 5 | HTML の画面だけ |

確認：`tests/run.mjs` はすべて成功。`tests/behaviour.mjs` は JavaScript と C# の出力 188 行が一致（前は 114 行）。前から変換できた 5 つの入力は停止 0。

GTAO・SSR・TAA の小さなシーン（どれも CSM の影つき、1280×720）を、公開 SDK `20261222-145617-9e46443` の NativeAOT の製品で描き、同じ TS の JS 版（同じ SDK の V8）と比べた。

| シーン | 平均差（段） | 最大差 | 見たこと |
| --- | --- | --- | --- |
| GTAO | 7.2 | 12 | 接地の陰りは同じ。差は背景の既定の色と、面の明るさ |
| TAA | 3.2 | 9 | 差は面の明るさ |
| SSR | 比べられない | — | C# は箱と床の映り込みが出る。JS 版は全体にノイズが出る（下） |
| 後処理なし（`RenderPass` だけ） | 43.7 | 180 | 下の色変換の違い |

変換でなくエンジンの側に見つかった、未対応の点：

- `EffectComposer` が `RenderPass` だけの時、three.js は画面へ直接描くので sRGB に変換するが、`Engine.Three` は変換せず暗い。`threejs-differences.md` に載っていない。
- `scene.background` も clear color も無い時の背景が、`Engine.Three` では黒でなく (5, 6, 10)。同じく載っていない。
- CSM の光を受ける `MeshStandardMaterial` の面が、JS 版より約 5〜8% 暗い。原因は調べていない。
- js-three の SSR がノイズになる。`SSRShader` は `gl_FragColor` を書かずに `return` する経路を持ち、出力が 0 で始まらないと値が決まらない。これが原因と考えるが、修正して確かめてはいない。
- js-three の SDK の three には `postprocessing`・`csm` などの addon が入っていない（比較では r174 の物を置いた）。

Mac と iPhone では未確認。

## HTML の画面（2026-12-23）

`index.html` の文字・ボタン・箱と、スクリプトが作る要素を、変換した C# のゲームでも描く。`Engine.Three` に `THREE.document.page` を足し、CSS の配置は js-three の `ui.js` と同じ規則を C# で持つ（`ThreeHtmlLayout.cs`）。絵は両方とも `HtmlUiPainter` で描く。

- 確認：
  - `tools/ts2cs/tests/html.mjs`：11 ページの描く物の一覧が `ui.js` と C# で一致。変換したゲームのボタン・窓・canvas へのクリックの行き先も一致。
  - 同じゲームの C# 版と JS 版（1280×720、NativeAOT の製品）：HTML の部分は全画素が同じ。差は時刻で回る箱の輪郭だけ。
  - `ts-fish-2` は `"html": "omit"` なしで停止 0。前は落としていた操作説明が出る。
  - HTML の無い `game-three` の絵は、前の SDK と全画素が同じ。
- 停止の数（前 → 後）：fish-school-simulator 120 → 90、fish-school-win 111 → 96、j22-fish 27 → 22、ts-fish-2 5 → 0。残りの主な理由は音声。
- 一緒に直した `ui.js` の誤り：相対配置の箱の中の文字が動かない、`<body>` と位置を指定しない箱の `overflow: hidden` が絶対配置の子を切る。
- `const canvas = renderer.domElement` と、それを受ける関数・class が C# の型の誤りになっていた。`THREE.DomElement` として写す。
- 残り：
  - 入力欄・選択・画像・表は描かない（変換で止まる）。文字は 1 種類の font。
  - グラデーションの背景は角丸の外側まで四角く塗られる（js-three も同じ。前からの制限）。
  - iPhone のタッチでボタンが押せるかは未確認。今の host は mouse の pointer だけを渡すので、押せない見込み。

## 音（2026-12-23）

Web Audio と three.js の音を C# のゲームでも鳴らす。`Engine.Three` に `THREE.WebAudio.*`（ブラウザの class）と `THREE.AudioListener`・`Audio`・`PositionalAudio`・`AudioAnalyser`・`AudioLoader` を足し、変換器はそのまま写す。鳴らす計算は js-three と同じコードで、`Engine.Rendering/AudioGraph`（計算）と `Engine.Assets/WebAudio`（再生装置・ファイルの復号）へ移して共有した。

- 時刻：窓では再生装置の速さで進む。撮影と入力の再生では音を出さず、ゲームの時刻で進める（毎回同じ音になる）。`ENGINE_THREE_AUDIO_PCM=<file.wav>` で鳴らした内容を書き出す。
- 公開：engine `5d28dd27`、SDK `20261222-222429-5d28dd2`。
- 確認（CoreCLR の製品、Windows、1/60 秒刻みで 2 秒）：
  - `j22-fish` の環境音：C# 版と JS 版の差は最大 0.0002、平均 0.000009。
  - 試験用ゲーム（全種類の音源、ファイル、停止と再開、終了の event）：最大 0.062、平均 0.0003。JS 版を 2 回動かした差（最大 0.061、平均 0.0003。three.js が実時計を使うため）と同じ大きさ。C# 版は 2 回とも完全に同じ。
  - NativeAOT の製品の音は CoreCLR の製品と完全に同じ。
  - どちらも再生装置で 2 秒鳴らして終了 0。開発中の保存 2 回で場面が差し替わり、古い場面の音は止まる。
  - 前の SDK と比べて、JS のゲームの音の差は最大 0.000009、音の無い `game-three` の絵は全画素が同じ。
- 停止の数（前 → 後）：fish-school-simulator 90 → 75、fish-school-win 96 → 81、j22-fish 22 → 0、ts-fish-2 0 → 0。
- 残り：
  - delay・convolver・compressor などの node は js-three にも無い。変換で止まる。
  - fish-school の 2 つの残りは音ではなく、`Object.values`・`unknown`・generator・`subarray` など書き方の側。
  - Mac と iPhone では未確認（再生のコードは js-three と同じ物）。
  - 1/60 秒の時刻が 128 サンプルの境目にちょうど当たると、丸めで JS 版と 1 単位（2.7 ms）ずれることがある。

## C# 版と JS 版の絵の違い（2026-12-23）

上の「未対応の点」を直した。公開：engine `9ce319ff`、SDK `20261222-234240-9ce319f`。

- `EffectComposer` が `RenderPass` だけの時、`OutputPass` がなくても画面用のトーンマップと sRGB 変換をする。背景色にはトーンマップを掛けない。
- 背景も clear color も無い画面は黒で始める。
- 暗かったのは CSM ではなく `MeshStandardMaterial` の光の式。直接光は拡散光を反射の分だけ減らし、反射に補正を掛け、環境光と半球光も減らしていた。r174 と同じく Lambert ＋ GGX にした。`MeshPhysicalMaterial` は IBL のある場面だけ違っていたので同じ式にした（IBL の場面は比べていない）。
- js-three の SSR のノイズは、フラグメントの出力が 0 で始まらないのが原因だった。ブラウザ（ANGLE）と同じく 0 で始める。
- Web Audio：開始時刻の丸め誤差で、ループしない音が無音で終わるのを直した（Mac の確認で見つかった）。

C# と JS の平均差（段、1280×720）：普通の光 0.21、半球光 0.04、CSM 0.20、`RenderPass` だけ 0.16、ACES と背景色 0.10、GTAO 0.02、SSR 0.03。面の色は 1 段以内、残りは主に輪郭の 1 画素。

残り：`GLTFLoader` の材質は別のシェーダーで、光の当たる面が最大約 8% 暗い。`UnrealBloomPass` が最後の時は下の絵を sRGB に変換しない。どちらも `threejs-differences.md` に載せた。角丸の箱のグラデーションは角の外も塗る。

## タッチ操作（2026-12-23）

公開：engine `30d7d148`、SDK `20261223-040018-30d7d14`。

- C# 版の three.js のゲームに、指が 1 本ごとの pointer event（`pointerType` は `touch`）で届く。押した相手が離すまで受け取る。`setPointerCapture`・`lostpointercapture`、タップの `click`、`OrbitControls` の 1 本指と 2 本指（`touches`）。js-three も同じ規則にし、Windows の js-three では指をマウスと分けた。
- ts2cs：`pointerId`・`pointerType`・`isPrimary`・capture。`controls.addEventListener('start', () => …)` がビルドできない C# になるのも直した。
- 確認：`tools/ts2cs/tests/touch.mjs` で 45 手順・73 event が js-three（本物の three.js）と一致、カメラの差 6e-7 以下。製品どうしの絵は平均 0.24 段で、差は輪郭だけ。
- 残り：実機の指は未確認（記録した入力の再生で確かめた）。`game-three` を iOS のアプリにする入口が無い。前に作った C# のゲームは `ThreeSceneRules.cs` を作り直すまでマウスだけ。HTML の入力欄と画像は未対応。
