# 米の球形衝突prototype v6

2026-10-10。米の当たり判定をCapsuleからSphereへ変えたときの計算量とStep時間を比較する明示実験契約。[進捗・結果](../plans/physics-rice-sphere-progress.md)／[持続接触v4](physics-rice-persistent-solver-v4.md)／[局所区間v5](physics-rice-local-solver-v5.md)。一般Rigid Worldの形状やSolverを置き換えず、Lab／Probeの既定 `cached`／`capsule` を維持する。

## 選択と寸法

```csharp
var sphere = new RiceGrainWorld(1000, RiceSolverMode.PersistentContacts, RiceCollisionShape.Sphere);
var localSphere = new RiceGrainWorld(1000, RiceSolverMode.LocalContacts, RiceCollisionShape.Sphere);
var capsule = new RiceGrainWorld(1000, RiceSolverMode.PersistentContacts); // 旧署名はCapsule
sphere.Step();
localSphere.StepJobs(scheduler); // caller所有のCore JobScheduler
```

`RiceCollisionShape` は `Capsule`／`Sphere`。Sphereは `PersistentContacts`／`LocalContacts` に限り、Legacy／CachedContactsとの組合せを `RICE_SHAPE_SOLVER` で拒否する。旧constructorの既定Legacyと旧署名を保つ。実行形状は `CollisionShape`、数値契約は `SimulationContract` で確認する。

| 組合せ | 数値契約 |
| --- | --- |
| Sphere＋PersistentContacts | `physics-rice-sphere-persistent-q16-v6-experimental` |
| Sphere＋LocalContacts | `physics-rice-sphere-local-q16-v6-experimental` |
| Capsule＋既存Solver | 既存v2〜v5の契約を維持 |

内部はQ16.16 nearest-even、公開値はQ32.32、1unit=1cm、Tick=1/64秒、粒数1〜1,000。旧Capsuleの半径は6553raw、長軸半長は9830raw。Sphereの長軸半長は0、半径は9707raw、実寸1.4811706543mm、直径約2.9623413086mm。

Sphere半径は量子化済みCapsuleと等体積になる整数値から選ぶ。Capsuleの半径をr、長軸半長をhとすると、体積一致は `2*R^3 = 2*r^3 + 3*r^2*h`。整数半径9707rawの体積差は約+0.00827359%。半径を旧Capsuleの1mmのまま縮めた比較ではない。米粒の長細い接触や積み重なり方は変わるため、同じ軌道のbit一致をCapsuleへ要求しない。

粒の質量、重力、摩擦係数（既存固定値の名目μ0.3）、物理Tickと公開侵入上限0.25mmを保つ。侵入境界はCapsule由来の既存 `MaximumDepth` と `InternalDepth=MaximumDepth-8raw` を使い、Sphere半径の1/4へ拡張しない。位置・線速度・角速度の既存上限、候補65,536pair／持続32,768contact、保存6MiBも維持する。

## 一点接触と回転

米間Sphereのwitnessは両COM。有限segment closest、端点parameter、Capsule二点支持の生成を省き、Body ID `A<B`／Feature0の一点接触を準備する。鍋はB=-1／Feature0、床はB=-1／Feature2を一つずつ持つ。全parameterは0。CapsuleのFeature0/1・壁0〜3と区別し、Sphereの保存に余分な端点featureを許可しない。

球の法線力はCOMを通るため、法線の角Jacobianを明示0とし、法線拘束の慣性responseと二点block計算を省く。慣性は均質球の等方値（内部575raw）を使う。摩擦の接触arm、角速度、world angular momentum、二方向摩擦ImpulseとCoulomb円clampは残す。Sphereへの変更はspinや摩擦を削除する設定ではない。

球の回転は当たり判定を変えないため、衝突形状のAxisを回転積分せず、近傍予測／CCDへ長軸端点の角移動を加えない。保存・公開Axisのnorm検査は残す。描画はHalf=0の既存grain meshから球を表示し、描画floatはauthorityへ戻さない。

## Solverと受理guard

Sphereは既存v4／v5の接触準備と受理構造を使い、形状に依存するwitness・normal response・extentをSphereへ分岐する。Persistentはω1024のSoft Step、World全体の区間細分化と終端COM repairを残す。Localはω2048、局所group、候補包絡の拡張と区間／Tick再実行、非競合phase、局所NGSと終端fresh検査を残し、終端COM repairを追加しない。

移動guardの幾何寸法にはSphereのRadius／Half0を使う。SphereのRadius/2は約0.7406mmで、Capsuleの長軸端点移動を含む約0.5mmとは異なる。これは形状に基づく移動量の上界であり、公開侵入上限を緩める変更ではない。通過防止の相対運動、候補coverage、予測restart上限とatomic拒否の適用範囲は、それぞれv4／v5の契約を引き継ぐ。

最終fresh侵入、保存再開、同じ形状・Solver・完全状態・入力での決定性を対象とする。形状変更だけで最小区間guardやresidual拒否がなくなるとは保証しない。開口／rim近傍の既存admission、外側にある粒の扱いは維持し、厚いrim／外壁の一般CCD、連続時間の全点で侵入0.25mm以内という認証へ拡張しない。

## W06と明示変換

Sphereは `RICEW06` に保存する。W06はheader48bytes、粒96bytes、Persistentのcontact172bytes、Localのcontact180bytes。Localの末尾8bytesだけが各contactの `PreviousStep`。旧CapsuleのW02／W03／W04／W05の識別・byte配置は変更しない。

| W06 offset | 内容 | bytes |
| --- | --- | ---: |
| 0 | 長さprefix付き `RICEW06` | 8 |
| 8 | Count | 4 |
| 12 | Tick／tossStart | 16 |
| 28 | SolverMode | 4 |
| 32 | CollisionShape（Sphereのみ） | 4 |
| 36 | contactCount | 4 |
| 40 | 前回区間dt raw | 8 |
| 48 | Position／Axis／Velocity／world angular momentum | 96/粒 |
| 粒の後 | 既存warm contact＋LocalのみPreviousStep | 172または180/contact |

```csharp
var restored = RiceGrainWorld.Load(bytes); // 保存Solver・shape・warmを保持
var solverOnly = RiceGrainWorld.Load(bytes, RiceSolverMode.LocalContacts); // 元shapeを保持
var changed = RiceGrainWorld.Load(bytes, RiceSolverMode.PersistentContacts, RiceCollisionShape.Sphere);
```

Solverまたはshapeが変わればwarm contactとdtを捨て、Bodyとclockを保持する。同じSolver・shapeならwarmを維持する。元のshapeで全contactのkey、feature、parameter、法線、Axis、Impulse、摩擦、順序、dt、長さを検証し、変換で捨てる不正warmを黙って受理しない。形状変換では元形状の慣性による角速度境界と変換先の角速度境界を双方検査する。Sphereだけの保存へCapsule形状値や未対応Solverを書いたW06も拒否する。

同体積の形状変換でも周辺物体との実侵入は変わる。Loadは全pairの品質確認や位置repairを行わず、次のStepで通常の品質・motion guardを適用する。変換後の全入力を受理する保証ではない。Scratch、空間索引、分離証明、Jobs graph、timingsとstatsは保存しない。

## Probe／Labと比較条件

Probeは `--solver persistent --shape sphere`、局所経路は `--solver local --shape sphere --workers 4`。Sphereの短い幾何・保存fixtureは `--sphere-fixtures`。`--identity` は同形状のserial再実行、warm Load suffix、不正入力・copy検査を行う。独立oracleは球間のCOM距離を使い、Half0のsegment除算を使わない。

`--packing matched` はfresh生成だけに適用し、両形状で同じ粒数・COM・Axis・初期速度・momentumを用意する。X／Y間隔は0.31cm、Z間隔は0.55cm、水平COM範囲は半径3cm、初期AxisはUnitZ、速度とmomentumは0。両形状が重ならない共通配置で、元のCapsule配置にSphereを重ねて初期侵入を増やす比較を避ける。半径の量子化を含むCOM列を同じgeneratorから作る。通常のfresh配置はshapeに応じる。

`--load` と `--packing matched` は同時指定しない。Loadで `--shape` を省略すれば保存shapeを維持し、指定すれば三引数Loadによる明示変換になる。Solverの選択は従来のCLI契約を使う。形状変換・cold warm状態を、同shapeのwarm再開と混同しない。

Labは `--shape sphere`、wrapperは `-Shape sphere`（SphereはPersistent／Local専用）。HUD、summaryとResetに実行中のshapeを反映する。既存shader／Rendering製品の再利用と、今回Sphereの新しいGPU実行を区別する。

Step測定には保存、再実行、Load suffixと独立oracleを含めない。同じSolver・粒数・共通初期配置・toss入力・測定Tick範囲・profile設定を揃え、Step時間とwork量を別々に記録する。Sphereはcontact数、candidate範囲、必要な区間幅と積み方も変わるため、速度差を平方根や一点化だけの寄与として断定しない。

性能の受理値は[進捗](../plans/physics-rice-sphere-progress.md)で限定製品と原本へ結び付ける。実時間64Hz、GPU込みhost、一般ECS／SDK、NativeAOT、全root Build、他CPU／Target、長時間・正式出荷の認証は今回に含めない。
