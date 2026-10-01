# ADR 0002: W2でQ32.32を継続評価する

日付: 2026-10-01。状態: Windowsでの試作候補。正式採用はW4で判断、ARM64は未検証。

Physics/Gameplayの正規StateをクロスCPU・Runtimeでbit一致させる要求がある。Windowsを先行し、CPU固有floatへ依存しない候補を試す。

|候補|理論上の値域・刻み|今回の扱い|
|---|---|---|
|signed Q32.32|約±2.147×10^9、刻み2^-32|Windows CoreCLR/AOTで実測|
|signed Q16.48|約±32768、刻み2^-48|範囲が狭くなる比較案。未実装・未実測|
|signed Q40.24|約±5.498×10^11、刻み2^-24|刻みが粗くなる比較案。未実装・未実測|

64bit rawとInt128中間演算を使う。[試作契約](../spec/numeric-prototype.md)と[fixture](../tests/numerics/vectors-q32.32-v1.json)をversion管理する。接触Solverや共有World形式の採用ではない。

Windowsでは各Runtime3155検査に成功し、全観測と全Tick rawが一致した。正負tie、checked overflow、ゼロ除算、十進文法、完全往復、1/2 LSB以下の量子化を確認。定速と厳密二進の等加速度は解析raw差0。60 Hz・600 Tickは位置差789 raw（約0.184 µm）、速度差170 raw（約0.0396 µm/s）。

最初のローカル性能観測はi7-13620H、SDK10.0.401/runtime10.0.12、warmup1024回、計測100000回。

|Workload|CoreCLR ms|NativeAOT ms|loop内allocation|
|---|---:|---:|---:|
|arithmetic|28.0063|4.3286|両方0 bytes|
|1軸球運動|68.9166|8.8909|両方0 bytes|

checksumは一致。この一度の短いsynthetic観測ではJIT/tiering・電源・熱・負荷を統制していない。相対速度・製品性能やParse/ToString性能を保証せず、性能合格閾値は設定しない。

Windowsの試験範囲で候補を継続評価する。正式採用・性能予算・許容座標/質量/速度は未確定。ARM64で同じ入力のraw/性能比較、Vector/Sqrt/正規化・接触試験、他TargetのSDK/Runtime成立が必要。

checked演算は中間でも失敗する。位置max・速度1・加速度-2・dt1では最終解析値がmaxでも`x+v*dt`でoverflowする。wrap/saturationへ変更して試験を通さない。

実行証拠・既知問題は[W2進捗](../plans/w2-progress.md)に記録する。
