# 新形状CCD・Sleep/Island・可視Labの限定契約

2026-10-04、ユーザー「新形状のCCD、Sleep／Island、可視Lab」による追加。試験前範囲。
長期計画§9、W29〜48、および描画設計のSimulation→RenderWorld境界に従う。

## CCD

旧SphereCCD v1は維持し、Geometryを持つSceneへ opt-in の `ContinuousBodies` を追加する。
Sphere/Box/Capsule/最大8子Compoundの全primitive pair、Plane、両側移動、回転を扱う。
Poseは既存Substep driftと同じ固定ωの正規化Euler。速度32m/s、ω16rad/s、座標1024m、1/256秒まで。2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。
GJKのexact BigInteger Voronoiと整数の距離区間、運動の上界からconservative advancementする。
最大64 GJK/64 advancement、丸め済みoverlap predicateを検出した場合は最大32 bisection、数値predicateのFraction bracket幅4096raw。
量子化guard1024raw、距離区間幅3072raw、近接帯4096raw。曲面supportの丸めで実形状firsttouchとは区別が必要なため、全hitを
`ProximityBand=true` としてeventに残す。距離帯の保証と数値predicateのbracketを記録し、厳密な物理TOI精度保証とはしない。
全leaf候補にclosing判定を行い、同時hitはFraction→BodyA/B→ChildA/B→FeatureId順。World最大8impact/Substep。
新Sweepのdynamic Quaternion norm²誤差は8raw以下（staticおよび旧剛体の許容64rawは維持）。初期および残時間中の非closingで回転のある近接pair、
Jointを含む新CCD Scene、反復上限・数値境界の超過は明示拒否、Tickと全Stateを保持する。
初期浅い近接で、固定法線に沿うCOM離脱速度が全角運動＋量子化の上界を超える場合だけ、残時間の離脱を認定してそのleafを除外する。
near帯の早期Impulseは最大4096rawの距離内だけ許可。任意凸/凹Mesh/JointCCDの完成ではない。

## IslandとSleep

`SleepSettings` を渡したWorldで島/Sleepを有効にする。新保存profileはSleep有効、またはGeometryあり＋CCD指定で使用する。dynamic bodyの接触またはJointで連結し、
static body/Planeを介して別のdynamicを連結しない。島IDは最小BodyID、島/Constraint/メンバー順を固定する。
島単位に位置Joint blockを解き、独立島間で投影上限・共通scaleを共有しない。single-threadのみ。
既定は線速度/角速度とも1/128以下が64 Tick連続。閾値0..1/16、QuietTicks1..4096。
島全体がquietなら同じcounterを加算し、Sleep時にv/Lを0、接触/Joint蓄積を0にする。
重力、積分、速度/位置Constraintをsleep群では省略する。非zero入力、awakeとの接触、active Motor、
島構成変更で島全体を起こす。CCD targetはImpulse適用前にwakeする。外部入力/失敗は候補Stateで処理してatomic commit。
位置投影で予測limitから離れた場合、既にv/Lへ適用したImpulseを維持し、次のwarm startに不適合なlimit蓄積だけを捨てる。

新 `PHYACT03` outer envelopeは旧v1/v2全Snapshot、CCD IDs、Sleep設定、BodyID/IslandID/counter/flagを保存する。
最大旧ShapeSnapshot+2048bytes。magic/version/fingerprint/hash/長さ/order/boolean/島再構築/zero v/L/counter/Tick/正規再保存を検証する。
Sleep無効かつ新CCDなしの場合、既存PHYDYN01/PHYSHAP2形式・数値経路を維持する。

## 可視Lab

独立C# Windows Labを使用する。Vulkan Forwardの固定assetを準備し、Color readback→GDIの窓へ表示。
SimulationのQ32.32 Poseからfloatへの片方向変換。描画/GPU/clock値を物理へ戻さない。
固定64Tick入力、Pause/Step/Reset/Scenario/Impulse/Save/Load/Replayを同じSession操作へ接続する。
raw入力テープとpending入力もLab保存へ含め、失敗Loadでは現在のSessionを保持する。
1記録は最大4096Tick（Simulation時間64秒）で、到達時に停止する。Reset/Scenarioは新記録を始める。
Replayは現在Tickまで再計算して完全raw一致を確認し、pending入力を保持してPauseにする。
Capsule/Compound/ragdoll、CCD、sleep島を可視化し、接触法線とJoint、Sleep/島IDを調べられる。
これはreadback可視Lab。既存GPU Game Viewの別process共有Present、一般Editor、60FPS/性能予算の達成と区別する。

## 今回の主要確認

- 解析可能なsweep、primitive組合せ/rotation/Compound tie、miss/帯/拒否/上限とWorld tunneling、Impulse・wake。
- 島のstatic非連結、author順不変、独立島同値、quiet→sleep→入力wake、全State保存/不正load/rollback。
- Windows CoreCLR/NativeAOT全raw payload/event/全Save一致、別PID128Tick再開、旧free/contact/dynamics hash保持。
- Lab Session CPU両Runtime保存/再開/テープ同値、実Vulkan可視操作smoke、Color/窓の証拠と通常closeの資源0。

既存contact残差1/2048、Joint anchor/axis1/1024、limit1/512を緩めない。
全旧エンジン回帰/fresh clone/CI/長期負荷/ARM64/並列worker/G5/正式保存点は今回の成功とは分ける。
