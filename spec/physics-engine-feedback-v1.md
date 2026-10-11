# 米の検討から共通物理へ反映する厳密再利用

2026-10-11。[米の前工程](physics-rice-roster-v1.md)。数値結果・例外・保存・候補順・反復予算を保ち、汎用エンジンにも成立する二点へ限定する。米の0.25mm品質や候補の寿命を一般Worldの契約へ流用しない。

## 共通UInt64平方根

米のGrainVector.Rootで使う、floating sqrtを探索hintだけにし隣接整数平方でexact floorを確定する処理を、PhysicsMathのinternal SqrtNearestUInt64へ移す。米は同helperを直接呼び、一般Q32.32のSqrtNearestはhigh64=0の場合だけ使う。公開API・ContractId・丸め・Int64overflowは変えない。high64!=0のUInt128 Newton、unit値の厳密gate、legacy restoring選択は維持する。

0は0を返す。hintはUInt32.MaxValueへclampしてから平方し、root²>nなら下げ、root<UInt32.MaxValueかつ(root+1)²<=nなら上げる。これでunsigned平方・加算は範囲内、floorは厳密に確定する。整数入力は(root+1/2)²の小数.25に一致できないため、n-root²>rootだけでnearestが決まる。丸め後の最大2^32はlongに収まる。浮動小数点の結果をSimulationの権威へ直接渡さず、整数確認後の結果だけを使う。

## 摩擦対角の外積

RigidFrictionSolver.PrepareMetricのKxx／Kyyだけをprivate MetricDiagonalへ移す。元のMetric(d,d)が同じ接触腕と方向で二度計算するCrossを、一度成功した値へ共有する。初回準備一接触あたりCrossを4回減らす。Metric(x,y)・PreparedMetricの寿命とlayout・cache・公開API・snapshotを変更しない。

腕A→腕Bのchecked減算／Crossを先に行い、その後のInverseMass A+B→Dot(d,d)→A inverse inertia／Dot→B inverse inertia／Dot、左結合のFix64加算と各丸めを維持する。省略対象は同じ入力で既に成功した純粋処理なので、後続の最初の例外を変えない。準備される行を削らず、radius0等から既存checked残差計算を省かない。

## 通常検証

凍結0cd92cf製品と同sourceのfocused Probeを使う。平方根は独立BigInteger oracleで小整数・隣接平方とround境界・UInt64最大・UInt128／Int64拒否境界を検査する。摩擦対角は従来Metric(d,d)と成功raw／最初の例外を比較する。代表的な一般Worldの全Save・イベント等の権威結果とLoad／Fork suffix、変更に関係する拒否保持を照合する。米の共通helper接続も同W09の完全比較で確認する。

性能はSDK10.0.401／CoreCLR／Release Linux x64の有界kernelと代表Worldだけを測り、全World高速化や描画／Native／SDK／他CPU・worker・長期64Hzへ拡張しない。PGO・GC・affinityを変更せず、失敗／悪化原本を保持する。

追加の摩擦計測は、同一candidate assemblyの未変更Metric(d,d)と新MetricDiagonalの交互優先32pairへ限る。別process測定の悪化を保持し、数値・checksumを時計外で一致確認する。一般／米の既測定製品を新診断Buildで上書きしない。
