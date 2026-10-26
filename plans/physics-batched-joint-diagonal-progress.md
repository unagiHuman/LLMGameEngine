# Batched Joint対角値共有の試行

2026-10-15。[契約](../spec/physics-batched-joint-diagonal-v1.md)／[再現・patch・集計](../prototypes/physics-batched-joint-diagonal/README.md)。親`2aff1d3`。**通常採用を見送り、Engine.Physicsの2fileは親と同一へ戻した。** 球形米用Worldも変更していない。

## 試作した再利用

Ball／HingeのMakeRowが既に求めたsoftness前の対角値を、block準備のself metricへ共有した。旧9項中3項／25項中5項の明示的なmetric再計算を除き、相互項は両方向とも従来のrow-major順で計算する。

MakeRowのkとBlockMetric(row,row)は、線形A＋線形B＋角A＋角Bを同じFix64の丸め・左結合で求める。MakeRowのk>0検査／softness加算／逆数が成功してからout値を書き、後段のsoftness整合検査→checked加算→SymmetricAverageは元の位置を保つ。Hingeのlimit行は変更しない。

追加配列や全接触行のpayloadを増やさず、既存JointBlock.Inverse先頭3／5laneを一時領域にした。scratch書込前にPrepared=falseにし、毎Prepareで全基底laneを上書きする。全metricを別stackへ完成させた後、TryInvertがInverseをclearして反転結果を書き直す。block全体のdefault初期化は必要fieldの設定へ置き換える。Scalarはinverseを使わない。

既存block配列は最初のPrepareからconstructorへ確保時点を移し、0件は既存空配列を維持した。追加field／配列／ScalarRowサイズ増加は0だが、coldの構築費が消えたとは扱わない。PrepareJointBlocksは全Joint行準備直後に一度だけ呼ぶ内部経路という寿命条件を明記した。

## 検証

225入力の凍結sourceはPhysics2fileだけが異なる。Linux x64 CoreCLR Release、SDK10.0.401／.NET10.0.12、4CPU quota、既定JIT／GC／affinity。共通compiled BatchedProbe／Coreをpinし、実行製品の差はPhysics DLL／PDBだけ。既存64Hz／4substep／8velocity反復と全品質上限を維持した。

旧・新とも10条件152Tickを受理し、検証report全JSONが一致した。混在ragdoll1／4と43Ball chainを各32Tick、static Ball／limited Hinge／softness0／Scalar／Surface／Jointなし対照／回転・異質量・混在limitを各8Tick。最後の混在はHinge5行→Ball3行→Hinge6行→Hinge7行を作り、block ordinalとrow cursorのずれを確認する。

各Tickの完全Save SHA256／24項目すべてのLastStatistics／独立最終pose品質が一致。Load／Fork計208Stepで元traceとのSave全bytesと再開owner間の全統計を一致確認した。warmな元traceとの統計では再構築されるScheduleReusedだけを除外し、生値は記録した。既存Joint chainのlate bounds拒否でSave／統計保持、scheduler drain、修復入力でのSave全bytes一致も合格。2球の有界recovery拒否保持を対照として残した。

4cost reportの全384Tickは別untimed Replayのhash／24統計／品質を検証traceと照合した。実計時の統計とReplayが一致し、計時最終Saveは同版Replayと全bytes一致。旧新各Tickの直接比較はhashである。今回の全検証traceでblock fallbackは0で、実singular fallbackの到達検証とはしない。

## 一度の独立process ABBA

旧→新→新→旧、各条件warm16＋measure16、版ごと32標本。Jobs4のStep準備を含めて計時し、Body getter／Save／oracle／JSONを挟まない。LastStatistics structと割当／GCは時計外に取得する。constructorのcold確保は計時外であり、全構築費込みの比較ではない。

| 条件 | mean ms 旧→新 | 変化 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 |
| --- | ---: | ---: | ---: | ---: | ---: |
| ragdoll1 | 15.333→15.509 | +1.15% | 17.115→17.864 | 19.390→19.292 | 22.463→19.607 |
| ragdoll4 | 12.463→13.710 | +10.01% | 12.393→14.000 | 13.771→16.511 | 19.580→21.256 |
| chain43 | 4.467→4.364 | −2.29% | 4.492→4.418 | 4.994→4.949 | 5.523→5.170 |

全3条件で最初の新processは最初の旧processより遅く、二番目の新processは二番目の旧processより速かった。特にragdoll4はA1=11.988／B1=14.646／B2=12.774／A2=12.937msで、平均とp95／最大も悪化した。metric仕事の削減から速度利益を推定せず、全体の安定改善を確認できなかったため見送った。scratchやJITへ遅化の原因を断定せず、好結果まで再測定していない。

実計時192標本のGCは全世代0、最終6reportのcgroup throttle増分0。全thread割当合計はragdoll1=2,384,992→2,393,216bytes、ragdoll4=9,146,960→9,146,984bytes、chain43=4,197,712→4,205,904bytes。小差から割当削減を主張しない。各条件の絶対時間を以前の別cohortや米用Worldと比較しない。

## 検証器の修正と再現

共通化レビューで旧Octagonの接触必須条件を維持し、Joint側だけ関節のみのfixtureを許可する引数を追加した。計測前にProbeを再buildし、Physics DLL不変を確認した。

最初のbaseline検証はScalar対照の8Tickを受理した後、検証器がLocalBlockCount>0を要求して失敗した。Scalarで0は正規なので、Jointあり・実制約数・実準備行数で確認する条件へ直した。接触・品質・数値上限は緩めていない。原本は`base-verify-fixture-v1-failure/`、変更前のProbe source／manifest、各refresh command／logを保持し、最終両版の全10条件を再確認した。数値sourceは変更していない。2full＋4incremental Probe Buildは全て警告0／error0、PhysicsのAOT解析は有効。

原本は`artifacts/physics-batched-joint-diagonal-cloud-20261015/`、私有source／製品は`/workspace/.cache/llmge-batched-joint-diagonal-20261015/`。通常Physicsを親へ戻した後も、[試作patch](../prototypes/physics-batched-joint-diagonal/reuse.patch)からbase／reuse全225入力を実測sourceとbyte同一に再構成できた。`verify.py audit`は最終6reportの全比較・集計・製品固定と、現通常sourceがbaseであることを確認する。

Windows／GPU／NativeAOT／SDK配布／他CPU・ISA／全旧suite／長期性能は対象外。SDK／cache／DLL／原本はpushしない。次の一般側候補は旧RigidContactWorldの法線有効質量の反復間共有で、未検証。
