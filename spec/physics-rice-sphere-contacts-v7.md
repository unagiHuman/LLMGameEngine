# 米のSphere専用低反復Solver v7

2026-10-11。`RiceGrainWorld` の球形米に、接触反復と接触準備を削減する明示実験modeを追加した。[球形prototype v6](physics-rice-sphere-v6.md)／[持続接触v4](physics-rice-persistent-solver-v4.md)を引き継ぎ、一般Rigid Worldを置き換えない。[v7の結果と測定条件](../plans/physics-rice-sphere-fast-progress.md)へ記録する。64Hzは未達。

## 選択と数値契約

```csharp
var world = new RiceGrainWorld(1000, RiceSolverMode.SphereContacts, RiceCollisionShape.Sphere);
world.Step();
```

`RiceSolverMode.SphereContacts` は末尾値4。`SimulationContract` は `physics-rice-sphere-contacts-q16-v7-experimental`、`CollisionShape` はSphereに限る。Capsuleとの組合せを `RICE_SHAPE_SOLVER` で拒否する。既存Sphere＋Persistent／Localはv6、Capsuleの既存Solverはv2〜v5を保つ。旧constructorの既定Legacy／Capsuleと、Probe／Labの既定 `cached`／`capsule` を変更しない。

内部Q16.16、公開Q32.32、1unit=1cm、Tick=1/64秒、粒数1〜1,000。Sphere半径9707raw（1.4811706543mm）、Half=0、等方慣性575raw、質量と名目摩擦係数μ0.3はv6と同じ。法線の角Jacobianは0だが、摩擦の接触arm、angular momentumとspinを残す。形状Axisを回転積分せず、保存Axisのnorm検査は維持する。

v7は反復順序を変えるため、v6と同じ軌道・保存hashを要求しない。同じv7、完全状態、入力、実行条件の再現とwarm保存再開を対象とする。以下の準備cacheとRoot変更は整数結果を変えない最適化として扱い、低反復modeの数値変更と区別する。

## 一区間の処理

持続接触のWorld区間細分化、warm startとSoft Step（ω1024）を使い、受理できた各区間を次の順で進める。

1. 重力、候補・接触・拘束準備とwarm start。
2. soft法線を1回、接線速度を解くfull摩擦を1回。
3. Impulse適用後の相対移動guardを確認し、姿勢を積分。
4. 現在gap／鍋速度へ拘束を更新し、hard法線を1回。
5. 摩擦はCoulomb円へのclampのみを行い、warmを更新。

旧Persistentのsoft法線2回と積分後full摩擦はそのmodeで保つ。v7の最後のclampは、更新後の法線Impulseに対して接線Impulseを制限する。gapがPositionSlopを超えれば接線Impulseを0へ戻し、変更差分をBodyの速度とmomentumへ適用する。保存だけをclampして実際のBody応答を残す処理にはしない。離床後の法線低下と、再接触時の正の支持Impulseは別の期待として検査する。

v7は `StepPersistent` 経路であり、Localの局所group／Jobs経路へは入らない。Probe／Labのworkersは1に限る。反復を減らしても終端COM repairを廃止せず、最大32passとfresh residual検査を保つ。

## 品質と拒否

公開侵入上限0.25mm、既存 `MaximumDepth=CapsuleRadius/4=1638raw`、内部受理境界 `InternalDepth=1630raw` を変更しない。Sphere半径から侵入上限を拡張しない。位置64cm、各線速度成分400cm/s、角速度512rad/s、候補65,536pair、持続32,768contact、保存6MiBの上限も維持する。

区間幅の選択、鍋との相対運動、Impulse適用後の移動再検査、最小幅での拒否、候補coverage、終端fresh侵入とBody境界検査を引き継ぐ。速さのために上限や位置誤差を緩めない。全warm候補の検査を終えてからBody／warm／Tickを公開し、拒否ではSave、clock、warm、公開stats／timingsを保持する。再試行時に残るscratchは受理状態の一部ではない。

鍋の開口／rim近傍の既存admissionは維持する。厚いrim／外壁の一般CCD、連続時間の全点で侵入0.25mm以内、全入力の受理や長時間安定性の認証へ広げない。

## 接触準備の再利用

Sphereでは同じ接触法線とpair／wall種別が完全一致したとき、arm、法線effective mass、摩擦basis／角Jacobian／慣性response／分母を再利用する。半径、質量と等方慣性が固定なので、COM位置やAxisに依存しない係数に限る。gap、鍋の接触点速度、dtに依存するtargetとwarm倍率は更新し、法線や種別が変われば係数と摩擦準備を作り直す。このexact係数再利用は旧Sphere v6経路にも適用する。

v7はpair候補のindexから持続contact slotへの対応をTick内で保持する。未知slotだけkey検索し、新しいcontactのslotを記録する。Tick開始とpair revision変更で対応を無効化するため、候補indexを別のpairへ使い回さない。warm key検査そのものは残す。

接触順序はBody A／B／Featureのcanonical順。既存の整列済みslot列へ新規slotだけをsortしてmergeし、その順でactive接触を抽出する。hash順やscratch寿命をSolver順序へ持ち込まない。これらのslot列、係数、空間索引と分離証明は派生scratchで、W07には保存しない。

## Sphereの分離下界

球同士のwitnessはCOM差 `d`。`reach=2*Radius+S/10` とし、分離時に次の整数marginを保存する。

```text
margin = floor(sqrt(dotRaw(d, d))) - reach - 64raw
drift  = L1(currentRelativeCOM - savedRelativeCOM)
有効条件: 同じpair revision、margin > 0、drift < margin
```

Rootはnearest整数だが、二乗が元の平方和を超える場合に1を引き、ここでは厳密floorを使う。L1はL2以上なので、現在距離は保存距離からdriftを引いた下界を持つ。共通並進は相対COM差で相殺し、球はHalf0のためAxis移動を加えない。64rawは丸めに対する既存の余裕であり、侵入許容を加える値ではない。条件が失効すれば通常の接触更新を行い、終端fresh品質検査をこの証明で省かない。

## Rootの整数結果

`GrainVector.Root(ulong)` は `Math.Sqrt(double)` を初期探索値だけに使う。seedをuint最大値へclampし、`seed² > value` の間は減らし、次の整数の二乗がvalue以下なら増やして厳密floorを確定する。二乗はこの範囲でUInt64へ収まり、hintが2³²へ丸まる最大値近傍もclamp後に検査する。

floorをqとして `value-q² > q` の場合だけq+1へ丸める。半整数の二乗は末尾.25なので、整数入力に同距離tieはない。最終結果は旧整数Newtonのnearest Rootと同じで、浮動hintを位置・速度などのauthorityへ採用しない。独立fixtureはUInt128の半整数境界で結果を検査し、旧Rootとの一致、全小入力、二の冪と平方／丸め境界、UInt64最大値近傍、固定乱数列を対象にする。他CPUの実行済み認証とは区別する。

## W07と変換

SphereContactsだけを `RICEW07` に保存する。header48bytes、Body96bytes、warm contact172bytes。LocalのPreviousStepは持たない。W06は旧Sphere Persistent／Local専用、CapsuleのW02〜W05は旧識別とbyte配置を維持する。

| W07 offset | 内容 | bytes |
| --- | --- | ---: |
| 0 | 長さprefix付き `RICEW07` | 8 |
| 8 | Count | 4 |
| 12 | Tick／tossStart | 16 |
| 28 | SolverMode（SphereContacts=4） | 4 |
| 32 | CollisionShape（Sphere） | 4 |
| 36 | contactCount | 4 |
| 40 | 前回区間dt raw | 8 |
| 48 | Position／Axis／Velocity／world angular momentum | 96/粒 |
| 粒の後 | canonical順のwarm contact | 172/contact |

`Load(bytes)` は保存mode／shape／warmを復元する。二引数Loadは元shapeを保つため、Capsule保存をSphereContactsへ変更すると拒否する。三引数 `Load(bytes, SphereContacts, Sphere)` では明示shape変換を許可する。modeまたはshapeを変えればBodyとclockを保ってwarm／dtを破棄する。v6からv7への変更もcold warm変換で、同v7保存の再開とは異なる。

破棄する場合も元形式のwarm全体を検査する。key順序と重複、Sphereのpair Feature0／鍋0／床2、parameter0、法線／Axis、Impulse、摩擦円、dt、長さと容量を確認する。元形状と変換先の角速度境界も確認する。W06へmode4、W07へ旧modeやCapsuleを埋めた保存は拒否する。Loadは全pairの位置repairを行わず、変換後の品質は次のStepで通常guardへ渡す。

## 入口と限定検証

Probe／Labは `--solver sphere --shape sphere`、wrapperは `-Solver sphere -Shape sphere` を明示する。shape省略ではこのmodeを選べず、Loadでも同じ条件を適用する。LabのResetは選んだmode／shapeを保つ。GPU shaderやSDKへ新Solverを追加する経路ではない。

Probeの `--sphere-fixtures` はCOM一点接触、鍋／床feature、摩擦spin、warmのCoulomb円、離床と再接触、保存再開、変換と不正形式、早期／終端拒否の原子性と同じWorldの再試行を短いTick列で検査する。Root境界fixtureもこの入口へ含める。`--identity` は同modeのserial再実行とwarm Load suffixをStep測定の外で照合する。

性能比較は同一SourceのCoreCLR／Release、1,000粒、`--packing matched` の共通cold中心配置、128Tick warmup後の初回あおり32Tickを基本条件とする。形状、warm変換、開始Tick、profile有無は原本へ残す。準備cacheの比較には同じSphere状態、形状比較には同じ中心配置を使う。粒形や落ち着いた接触topologyも仕事量を変えるので、純粋なkernel倍率として扱わない。

既存の[Sphere baseline原本](../artifacts/physics-rice-sphere-fast/baseline-sphere-32/report.json)と[exact係数再利用の原本](../artifacts/physics-rice-sphere-fast/exact-cache-sphere-32/report.json)は途中比較であり、v7最終測定や実時間64Hzの受理値へ読み替えない。今回の対象は限定CPU経路。GPU込みLab／host、一般ECS、SDK、NativeAOT、他CPU／Target、全root Build、長時間と正式出荷は未認証。
