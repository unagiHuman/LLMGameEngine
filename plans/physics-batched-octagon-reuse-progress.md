# Batched接触のOctagon境界再利用

2026-10-15。[契約](../spec/physics-batched-octagon-reuse-v1.md)／[再現と集計](../prototypes/physics-batched-octagon-reuse/README.md)。親`94c5ec5`。[共通物理への反映](physics-engine-feedback-progress.md)で残したPointRowsの重複を削除し、通常コードへ採用した。全Worldに対する速度利益は未確定。

## 変更

`BatchedConstraintSolver.SolveContact`では、摩擦impulseをclampする中と、接線impulseを適用した直後に、同じradiusのOctagonBoundsを計算していた。既存の3引数ClampOctagonを残し、privateなout引数付きoverloadからside／diagonalを返す。SolveContactは既に求めた値を使う。呼出ごとの明示的な境界計算を2回から1回へ減らす。

最初の計算は既に成功しており、その後のApplyは速度・角運動量を更新するがradiusを変えない。同じpure演算の二度目を削除しても、checked例外の最初の発生箇所は変わらない。旧clamp順、Apply順、SolveRow順を維持し、radius0でも残差やchecked計算を省略しない。

通常Physicsの変更は1file、6行追加・3行削除。追加field／配列／公開API／snapshot変更はない。SurfaceManifoldsの処理、米用World、dt・反復・品質上限は変更しない。

## 検証

SDK10.0.401／.NET10.0.12、Linux x64 CoreCLR Release、4CPU quota、既定JIT／GC／affinity。224入力の凍結sourceは通常Physicsの1fileだけが異なる。共通compiled BatchedProbe／Coreをpinし、実行製品はPhysics DLL／PDBだけが異なる。対象2Buildは警告0・error0、PhysicsのAOT解析は有効。

このcloudにPowerShellはないため、BatchedProbeをPythonから直接実行した。cached packageだけでprivate Linux restoreを行い、repositoryのWindows lockを変更していない。

- 旧・新ともPointRowsのdense64／ragdoll4／dense64 friction0を各32Tick、移動箱のPointRows／Surface対照を各8Tick、計112Tick受理した。旧新の検証reportは全JSONが一致し、各Tickの完全SaveのSHA256、24項目すべてのLastStatistics、独立最終pose品質が一致した。
- Load／Fork suffixは両版計128Stepで、元traceとのSave全bytesと、再開した両owner間の全統計を一致確認した。既にwarmな元traceとの統計比較では、再構築されるScheduleReusedだけを除外し、生値は記録している。
- 既存のPointRows late bounds拒否でSave／統計保持、scheduler drain、修復入力による再実行のSave全bytes一致を確認した。2球の有界recovery使い切り拒否もSave／統計を保持した。
- 4個のcost reportは全384Tickの別untimed ReplayでSave SHA256／全24統計／品質を検証reportと一致させた。実計時列の全統計とReplayを比較し、最終Saveは全bytes一致した。別binary間の各Tick比較はhashであり、全bytesを直接比較したとの主張ではない。

## 一度のABBA比較

旧→新→新→旧の独立process。各条件warm16＋measure16、版ごと32標本。Jobs4のStepだけを計時し、LastStatistics structと割当／GCは時計外に取得する。Body getter／Save／oracle／JSONを計時列に挟まず、品質は別の完全再現列で確認する。

| 条件 | mean ms 旧→新 | mean変化 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 |
| --- | ---: | ---: | ---: | ---: | ---: |
| PointRows dense64 | 125.231→115.476 | −7.79% | 123.214→110.760 | 137.764→135.393 | 145.462→137.732 |
| PointRows ragdoll4 | 11.602→11.823 | +1.90% | 10.830→11.175 | 18.507→18.247 | 22.135→19.174 |
| PointRows dense64 friction0 | 39.747→36.925 | −7.10% | 38.710→36.882 | 51.786→42.646 | 57.283→45.121 |

dense64のprocess meanはA1=122.379／B1=127.024／B2=103.927／A2=128.083msで、最初の新processは旧より遅い。ragdoll4は近接する両pairで新側が遅く、friction0は両pairで新側が速かった。全体時間の変化すべてを二つの整数乗算の削減へ帰属せず、全Worldに対する安定利益とは扱わない。

実計時192標本のGCは全世代0、6reportのcgroup throttle増分も0。全thread割当の旧／新合計はdense64=62,098,304／62,097,880bytes、ragdoll4=7,921,160／7,919,680bytes、friction0=31,202,688／31,208,088bytes。追加永続配列はないが、この小差から割当削減は主張しない。各条件の絶対時間を米用Worldの時間と比較しない。

## 採用判断と次

同じ入力の成功済み計算を取り除く小変更であり、数値・例外・保存・所有を維持し、追加cacheや永続memoryを持たない。2つの密集箱条件で短縮が観測されたことも踏まえ、重複削除として通常採用する。ragdoll4平均1.90%増とprocess間の変動を残し、一般物理全体の高速化達成は宣言しない。好結果を探す再測定は行っていない。

原本は`artifacts/physics-batched-octagon-cloud-20261015/`、private source／製品は`/workspace/.cache/llmge-batched-octagon-20261015/`。6report、全比較・集計、source／製品の照合を`verify.py audit`で確認した。通常sourceは計測候補と一致する。SDK／cache／DLL／原本はpushしない。

次の一般側候補はBall／Hinge blockの既準備対角値共有、その次は旧RigidContactWorldの法線有効質量の反復間共有。いずれも未検証。Windows／GPU／NativeAOT／SDK配布／他CPU・ISA／長期性能／全旧回帰は今回の対象外。
