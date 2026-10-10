# 米をSphereへ変える比較の進捗

2026-10-10。ユーザーの「米を球形の当たり判定にすると計算量が減るか試す」に対応し、米prototypeへ明示Sphere形状を追加した。[v6契約](../spec/physics-rice-sphere-v6.md)／[旧持続接触v4](physics-rice-persistent-progress.md)／[旧局所区間v5](physics-rice-local-progress.md)。同条件の1,000粒・初回あおり32Tickでは、Persistentの平均StepがCapsule165.123msからSphere44.436msへ約73.09%減、約3.72倍となった。全32Tickが15.625msを超え、64Hzは未達。Lab／Probeの既定 `cached`／`capsule` を維持する。

## 今回の実装

| 対象 | 実装範囲 |
| --- | --- |
| 形状・寸法 | 明示 `RiceCollisionShape.Sphere`、半径9707Q16raw＝1.4811706543mm、Half0 |
| 比較する体積 | 量子化Capsuleの体積へ最も近い整数半径。体積差約+0.00827359% |
| 接触準備 | COM距離による一点接触。米間Feature0、鍋Feature0、床Feature2、全parameter0 |
| Solver計算 | Sphere法線の角Jacobian0、等方慣性575raw。摩擦arm・spin・warm startは保持 |
| 安全境界 | 質量・重力・摩擦・侵入上限0.25mm、既存Body／候補／保存上限を維持 |
| 保存 | SphereだけW06。Solver／shape変更時はwarmを破棄し、元shapeのwarm／Bodyも検査 |
| 入口 | Probe／Lab／wrapperのshape指定、実行shapeの報告、LoadとResetのshape保持 |

Sphereは長軸端点のclosestと二点block、形状の回転予測を省ける。半径は旧Capsuleの1mmへ縮めず、ほぼ同体積の約1.481mmへ変える。積み方、contact数、候補範囲、区間幅も変わるため、演算だけが同じ軌道上で減る実験ではない。米の長細い接触を表す形状としての差は残す。

Persistentは既存v4の全体細分化・ω1024・終端COM repairを使う。Localは既存v5の局所group・ω2048・非競合Jobs・局所NGS・終端COM repair0を使う。Sphereにした結果として各guardが受理する範囲は測定し、v5の密集group費用が球形化だけでなくなるとは扱わない。

## 比較する限定条件

主比較は同Source製品の限定Windows x64 CoreCLR／Release、1,000粒、Persistent、worker1。両形状の `--packing matched` はcold COM列、Axis、初期速度／momentum、粒数を揃える。X／Y0.31cm・Z0.55cm、水平半径3cm以内の共通配置を使用し、両形状が初期から重なる問題を避ける。

同じ128Tick warmup後、Tick128で初回あおりを入力した32Tick（Tick128→160）を比べ、profileとidentityを同じ条件で記録した。warmupは測定窓に含めず、timed Stepの外でSave、replay、Load suffixと独立oracleを実行した。CapsuleとSphereは別々にwarmupして実際のwarm状態を作った。旧Capsule保存を形状変換した入力は、共通fresh配置からの比較と分ける。

Sphere Localの短い確認は、Sphere W06のTick128保存をshapeを保ったままSolver変換し、空warmから実行する。worker4の実行とserial再実行／warm Load suffixを比較する。Persistent SphereとLocal SphereのSolver差も残るため、形状差だけの主比較へ混ぜない。

## 確認・測定台帳

| 確認 | 予定条件 | 現在の状態 |
| --- | --- | --- |
| focused Build | 私有CoreCLR Probe／必要なLab | 両Build警告0／error0、190入力・最終32製品のhash記録あり |
| Sphere fixture | pair／内部球面鍋／床、各最大4Tick | [Persistent v2](../artifacts/physics-rice-sphere/fixtures-persistent-v2/sphere-fixtures.json)・[Local v2](../artifacts/physics-rice-sphere/fixtures-local-v2/sphere-fixtures.json)の全case受理・Passed=true |
| W06・変換 | 元shape検証、warm維持／破棄、malformed拒否 | 両fixtureのFormatAndConversionChecks=true。主比較のnegative／copyもtrue |
| Capsule v4互換 | 既存32Tick golden Save | [互換run](../artifacts/physics-rice-sphere/capsule-v4-compat-32/report.json)の最終Saveが旧goldenと一致 |
| 1,000粒Sphere／Capsule | matched、Persistent、warmup128＋32Tick toss | 両run受理、serial16Tick・Load32Tick一致、侵入上限維持 |
| Sphere Local | 保存Tick128から8Tick、worker4／serial／Load | 8Tick受理、serial8／Load8一致。最大2,448実Jobs batch/Tick |
| Lab CLI | Sphereのshape指定・保存Load smoke | Sphere保存Tick160→164を受理、shape省略Load保持。既定Capsule／cached cold4Tickも受理 |
| 製品・整理 | focused hash／原本／必要な保存、私有cache回収 | 検証Core／PhysicsをLabへbyte一致で再利用。107file・18,973,655bytes回収 |

初回fixtureのpairはTick3／4で鍋へ落下して摩擦接触し、spin0期待を外れた。空中高さ4cmへ配置を修正したv2では、Sphereの法線だけによる一点応答、異なるAxisでも余計な角速度を生じないこと、鍋Feature0／床Feature2、全parameter0、保存再開を確認した。床／鍋fixtureではspin0を合格条件にしない。球の摩擦spinを削除して期待値へ合わせた修正ではない。Localの小fixtureはworker1／4一致だが、Jobs dispatchは0で、後述の1,000粒実行のdispatchと区別する。

| 同条件の32Tick窓 | 平均ms/Tick | p95 ms | 最大ms | 15.625ms超過 | 最大接触／区間 | 侵入最大 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| [Capsule Persistent・matched](../artifacts/physics-rice-sphere/capsule-matched-1000-32/report.json) | 165.123 | 266.161 | 372.283 | 32/32 | 7,634／18 | 米間0.247345mm・鍋／床0.199280mm |
| [Sphere Persistent・matched](../artifacts/physics-rice-sphere/sphere-matched-1000-32/report.json) | 44.436 | 61.131 | 101.912 | 32/32 | 5,277／16 | 米間0.246582mm・鍋／床0.165253mm |

両runはFailure=null、再実行16Tick・warm Load suffix32Tick・negative／copy確認が全てtrue、Escaped最大0。標本oracleの米間最大はCapsule0.234675mm、Sphere0.161031mm、鍋／床はCapsule0.0000381mm、Sphere0mm。標本値を全Tick最大へ読み替えず、表の内部fresh統計と分ける。最終SaveはCapsule1,373,832bytes／Sphere997,672bytesで、異なる形状のためSHA一致を要求しない。

| profile phase平均ms/Tick | Capsule | Sphere | 削減率 |
| --- | ---: | ---: | ---: |
| Integration | 2.492 | 0.358 | 85.64% |
| Preparation | 61.770 | 19.889 | 67.80% |
| Velocity | 75.550 | 19.459 | 74.24% |
| Position | 15.243 | 1.080 | 92.92% |
| Geometry | 4.515 | 1.361 | 69.85% |

profileの各phaseは実装の計測範囲を示し、未分類の制御・保存状態管理を含むTotalと各phaseの合計は同じではない。主比較は外側のStopwatchによるStep時間を使う。SphereのPreparationとVelocityは合計約39.35ms/Tickで、球形化後の主な費用として残る。

| Tickあたり平均work | Capsule | Sphere | 削減率 |
| --- | ---: | ---: | ---: |
| CandidatePairs | 15,349.531 | 14,936.375 | 2.69% |
| Contacts／PersistentContacts | 7,420.469 | 5,183.688 | 30.14% |
| Substeps | 10.094 | 6.344 | 37.15% |
| PairTests | 105,973.781 | 11,389.531 | 89.25% |
| VelocitySolves | 222,946.688 | 100,991.438 | 54.70% |
| ManifoldRefreshes | 22,125.875 | 7,395.531 | 66.58% |
| 終端PositionIterations | 17.375 | 2.469 | 85.79% |
| GeometryChecks | 5.281 | 2.500 | 52.66% |

同じcold中心列でも、128Tickの落下後の積み方・接触topologyは形状ごとに変わる。球の一点化と法線角計算の省略に加え、接触数、manifold更新、区間数、終端repairが減る効果を含む。約3.72倍を同一topology上の純kernel倍率や別Sceneの普遍的な倍率として扱わない。品質上限と決定性を保った限定比較では有効だが、Sphereでも全32Tickが64Hz予算を超えた。

## Localと旧Capsuleの補助確認

[Sphere Local 8Tick](../artifacts/physics-rice-sphere/sphere-local-1000-8/report.json)は、Persistent Sphereの受理済みW06 Tick128を、shapeを保ってLocalへ変換しwarmを破棄した入力を使う。warmup0、worker4、Tick128→136、あおり一回、profile有効。平均85.902ms、p95 72.835ms、最大291.729ms、全8Tickが15.625msを超えた。少数Tickと初回の大きい費用により平均はp95を上回り、この窓を長期性能へ拡張しない。

Failure=null、serial8／Load8／negative・copyはtrue。侵入最大は米間0.202026mm、鍋／床0.204163mm、標本oracleは米間0.189308mm、鍋／床0.113411mm。実Jobs batchは最大2,448/Tick、phase最大16、group最大1、Body積分最大6,000、区間最大6、局所PositionRepairs最大2。終端COM repairは0。保存変換・空warm・Solver・worker・窓長が主比較と異なるため、PersistentのSphere44.436msと並べて形状だけの改善率を作らない。既存Localの一つの密集groupを反復する費用は残る。

[Capsule v4互換32Tick](../artifacts/physics-rice-sphere/capsule-v4-compat-32/report.json)は従来の旧保存Tick128からTick160までを受理し、Save SHA256 `7b666e7dbbfcb165dc75a351d8d835953a2b3dbf6fcae38bd028ba1217979c85` が変更前goldenと一致した。これは旧Capsule数値経路の互換確認で、matched配置の性能対照やSphereの軌道一致ではない。主比較のSHAはCapsule `5b3b0a24538a08d8eeca47dba8588111915a8b2ef1751b1929f971d66d72fab2`、Sphere `c83a9326a3b49d20e7de57b2548f18a131c5fa1dbe3ae3fecbca166ed30385db`。

## Lab・記録・整理

最新の実行製品は `artifacts/physics-rice-lab/product-20261010-234211-96a626`。今回のProbeで検証したCore／Physics DLL・PDBをそのまま再利用し、Probeも同じ製品へまとめた。[製品manifest](../artifacts/physics-rice-sphere/product.json)にはCore／Physics・Rice入口とBuild設定の190入力、最新製品32file、既存Renderingの再利用範囲を記録する。全engine受入とは区別する。

[Sphere保存再開smoke](../artifacts/physics-rice-sphere/lab-sphere-load-smoke/summary.json)はshapeを省略したLoadでもSphereを維持し、1,000粒をTick160→164へ進めた。[既定smoke](../artifacts/physics-rice-sphere/lab-default-capsule-smoke/summary.json)は256粒Capsule／cachedをcold4Tick受理。いずれもCPU CLI・RenderedFrames0で、今回は新しいGPU描画や録画を行っていない。

球を可視Labから使う入口は次の明示指定。描画側は受理済みRendering／shaderを再利用する。今回の確認範囲はCPU入口までで、以下の起動例自体を実GPU確認済みとは扱わない。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver persistent -Shape sphere `
  -Product artifacts/physics-rice-lab/product-20261010-234211-96a626 `
  -Snapshot artifacts/physics-rice-sphere/sphere-matched-1000-32/final.rice.bin
```

[completion](../artifacts/physics-rice-sphere/completion.json)／[整理記録](../artifacts/physics-rice-sphere/cleanup.json)に比較結果・保持原本・削除を記録した。私有Build／Probe製品、更新前Lab、重複final保存、Console進捗全文を107file・18,973,655bytes回収し、Lab wrapperの私有中間生成物も自動回収した。Capsule／Sphereのmatched Tick128保存、Sphere Tick160保存、小JSON原本と最新Lab／Probeは残した。共有tools／packages／凍結Renderingと過去の数値証拠は保持する。

## 保持する境界と残務

W06のheaderは48bytes、粒96bytes、Persistent contact172bytes／Local180bytes。CapsuleのW02〜W05はbyte配置を維持する。`Load(bytes, solver)` は保存shapeを保ち、三引数Loadだけがshapeを明示変換する。変換時も元接触の不正parameter／feature／Impulse等を検査し、元形状と変換先の角速度境界を双方検査する。Body／clockは保つが、shape変更後の侵入や次Tick受理は保証しない。

公開侵入上限をSphere半径に比例して増やさない。既存のv4／v5 motion guard、atomic拒否と候補上限を保持する。Sphereの形状に基づく移動上界はRadius/2約0.7406mmとなるが、これは旧Capsuleの端点移動を含む約0.5mmの上界とは幾何が異なる。品質上限を緩めて性能を達成した結果として扱わない。

厚い鍋rim／外壁、開口付近の一般CCD、連続時間の全点の侵入上限は今回も未認証。一般Rigid World／ECS／SDK、NativeAOT、全root Build、GPU描画・録画、GPU込みhost64Hz、他CPU／Target、長時間と正式出荷受入は今回の確認へ含めない。旧箱／ラグドールやv4／v5の受理済み証拠をSphereの認証へ読み替えない。
