# 球形米の予測共有と整数AABB SIMD

2026-10-11。[候補証明・摩擦走査](physics-rice-adaptive-frontier-v1.md)に続く工程。基準は凍結 `23dbc2b`。SphereAdaptive／Sphere／W09の同じ入力・時計・warmを使い、全Save byteと29整数統計を維持する。Q16 checked Int64／nearest-even、候補65,536／接触32,768、侵入0.25mm／repair32、Gauss-Seidel行順を変更しない。

## 予測の有効範囲

Coverageの平均速度と残差移動量 `(velocity - common) * dt` は、直後Futureのpendingに使う値と同じ。共通速度のBody加算順・Count除算・各成分のnearest-evenを維持し、成功したpost-Impulse Coverageから直後Futureへ呼出側のlocal flagで渡す。局所Impulse後はCoverageを再実行し、その新しいflagを使う。初回sweep構築・被覆拒否・幅変更・他の呼出しでは従来のpending計算へ戻る。

ペア相対sweepを、個別に丸めた残差移動量の差へ置換しない。共通平均が変わるので全Bodyの期限gateも維持する。scratchとworkはSaveのauthorityにしない。Future集合の失効・新行0件から直後guardへの再利用条件は前工程と同じ。

checked Int64積をQ16で丸めた各成分は `[-2^47, 2^47]` に収まり、Manhattanの3成分合計+8はInt64を超えない。従ってCoverageの既存ループでpendingへ直接格納でき、新しい移動量配列やFutureの追加全Bodyループは不要。元の差・積・q／AABBのchecked順を保つ。被覆失敗時の部分pendingは読まれず、次の判定では全件再計算する。

## 整列境界と整数比較

明示SphereAdaptiveの初回sweepのminX／Body IDによるsortを維持する。整列した候補のminX／minY／maxY／minZ／maxZを連続したInt64配列へ置き、AVX2対応CPUでは4候補のY／Z境界を符号付き64bit比較する。境界の等号をoverlapとして扱い、hitを低laneから旧membership／capacity／append処理へ渡す。X途中終了・端数はscalarで扱い、非対応CPU・Count<5・旧SphereCcdは元のscalar走査を維持する。浮動小数、FMA、整数乗算・除算の近似は使わない。列はAdaptive構築時に確保し、1,000粒で40KB、Tick内配列増大はない。

Tick中のSoAコピー・走査等の管理費用を全体Stepに含め、構築時の固定scratch40KBは別記する。比較件数の減少だけで高速化とは判定しない。容量拒否位置、途中の候補列・membership、added／needsReplay、checked例外の前後状態も旧scalar oracleと照合する。

## 比較

SDK10.0.401／CoreCLR10.0.12／Release／Linux x64／worker1／profile trueを固定する。tiering／PGO／affinity／GCは変更しない。予測共有だけの凍結stageとSIMDを加えたstageを別に保持する。同じW09 Tick128／256から各warm32＋測定32を交互に実行し、全Save／29統計・raw double全pair／鍋／床oracle、各自Replay32／途中Load16suffixと派生workを検査する。共通CCD経路は旧CCDのexact窓でも検証する。

平均・中央値・p95・最大・15.625ms超過、thread CPU、phaseと新しい管理費用を報告する。小窓の改善を長期64Hz合格へ拡張しない。実測と採否は[進捗](../plans/physics-rice-simd-progress.md)へ記録する。
