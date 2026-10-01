# W2 数値契約の試作

更新日: 2026-10-01。ユーザー指示によりWindowsを先行し、実機詳細の棚卸しとARM64実行は後回しとする。長期計画§8・§9、週次計画W2に対応する。以下は試験前に置く候補の契約・基準であり、W4の採用判断やW29の製品実装を完了したものではない。

## 候補

- ID: `fix64-q32.32-rne-checked-v1-prototype`。signed 64bit raw、値は`raw / 4294967296`。整数部を符号付き32bit、小数部を32bitとする。
- 範囲: `-2147483648`〜`2147483647.99999999976716935634613037109375`。1 LSBは`0.00000000023283064365386962890625`。
- 加減算・符号反転・整数変換はchecked。乗除算はC# `Int128`の中間値からround-to-nearest、ties-to-evenで量子化する。範囲外は`OverflowException`、ゼロ除算は`DivideByZeroException`。saturation/wrapは使わない。
- 十進入力はASCII `[-]digits[.digits]`のみ、合計128桁まで。空白・`+`・指数・locale記号は拒否。`BigInteger`で厳密な有理数へ変換し、同じ丸めを行ってから範囲を判定する。float/doubleを経由しない。
- `ToString()`は厳密値の有限十進展開から余分な末尾ゼロを除く。全raw値を完全往復できる。rawのJSON表現は文字列。
- 負のゼロは0へ正規化。小さい値を0へ量子化することは許す。`GetHashCode()`をState fingerprintに使わない。

## 試験と試験前の基準

- [golden fixture](../tests/numerics/vectors-q32.32-v1.json)の期待raw・例外・表示値を実装結果から自動更新しない。丸めの正負tie、最大/最小値、overflow、ゼロ除算、入力文法、十進完全往復を含める。
- 32bit xorshift固定seed `0x9e3779b9`から512組のsigned 64bit rawを作り、加減・乗除・符号反転を独立した`BigInteger`有理数referenceと照合する。256 rawの表示は厳密有理数として検査してからParse往復を検査する。256十進入力の量子化誤差は1/2 LSB以下。
- 1軸の球State（位置・速度・半径）を`x'=x+v*dt+(a*dt*dt)/2`、`v'=v+a*dt`の固定順で更新する。dtと半径は正。接触・反発・回転・Vector/Sqrt/正規化は今回の範囲外。
- fixture内の二進数で厳密な定速/等加速度Scenarioは、全Tickで解析値とraw一致（誤差0）を要求する。
- 60 Hz候補・600 Tickの等加速度Scenarioは、表現済み初期値・a・dtの厳密な解析解を最後に一度RNEでrawへ量子化して比較する。全Tickで位置差は42950 raw以下（約10 µm）、速度差は4295 raw以下（約1 µm/s）。未量子化の解析値との差には最大1/2 LSBが加わる。この試作の短いScenarioの基準であり、製品Solverの誤差予算ではない。実行後に基準を緩めない。
- CoreCLRとNativeAOTは同じfixtureを実行し、順序付き観測と全Tickのraw payloadおよびSHA256が一致することを要求する。時刻・Runtime metadata・性能観測は比較payloadから除外する。
- 比較器の負の対照も保存する。payloadだけを改変した不正fingerprintと、fingerprintを再計算した異なるpayloadをいずれも拒否する。合成データは`negative-controls/`へ明示して保存する。
- 性能はwarmup後100000回の固定 arithmetic/motion workload、elapsed time・allocation・checksumを観測する。採否の参考値で、性能合格閾値はまだ設定しない。十進Parse/ToStringの性能をこのloopの数字で代表しない。

## Targetと採否

Windows x64 CoreCLR/NativeAOTから検証する。ARM64・macOS・Linux・Android・Quest・iOSは未検証のまま。通常のinteger演算とexplicit丸めは他CPUを意識した設計だが、クロスCPU raw一致の証拠ではない。
Windowsで成立すれば候補を継続評価する。範囲・精度・性能の記録と他CPU試験を踏まえ、数値形式の正式採否はW4で判断する。
