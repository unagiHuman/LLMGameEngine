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

- 変換した魚群ゲーム（ts-fish-2）はまだ描けない。`OrthographicCamera` のシーンを、`DepthTexture` の無い描画先・`depthBuffer: false` の描画先・画面へ描く形
  （コースティクス、自作の影、`PlaneGeometry` 以外の全画面三角形）を Engine.Three が受けないため。その先は未確認。
- 音声、DOM の UI と入力の置き換え、iOS の描画の土台は未着手。
- ts2cs の SDK への同梱は未決定。
