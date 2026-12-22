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
