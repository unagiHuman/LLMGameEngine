# Capsule controller v9

2026-10-04「次よろしく」。W43 controller / W44完全Snapshot / W47 Labの限定実装契約。両Runtimeの一致と幾何学的な受入条件を別々に確認する。旧World/Query契約・保存bytes・数値予算を変更しない。

## 所有と範囲

`CapsuleControllerWorld`は完全な`RigidDynamicsWorld`を所有cloneし、外部へ返すWorldもcloneする。対象BodyIdはidentity姿勢のkinematic Capsule、その他bodyはstatic/kinematicのみ、Jointとdynamic bodyは拒否する。primitive/flat Compound、Plane半空間、有限Mesh、Layer/Mask/disabled pairを使い、Triggerは阻止しない。初期solid overlap/touchにMTDを推定せず拒否する。動的押し返し、回転platform、一般ECS/SDK/Consoleは後続。

入力は1Tickの水平Translation（X/Z各±1/32m、Y=0）とJump。pending入力・platform target batch・接地ID/normal・垂直速度・step/carry/displacement・進行中の段差経路を完全保存する。64Hz、整数Q32.32、固定順、最大4slide反復。skin既定1/4096mは4096raw近接帯より大きく取る。重力既定−8m/s²、落下速度上限4m/s、Jump2m/s、接地normal Y≥3/4。段差上限1/16m、接地snap既定1/64m、目標各成分±1/8m/Tickのv8制限を保持する。

設定はGravity[−32,0]m/s²、skin[1/4096,1/1024]m、step[0,1/16]m、snap[0,1/64]m、minimumNormalY[1/2,1]、fall(0,4]m/s、jump[0,2]m/sの範囲で検査する。controller自身がTriggerの構成は拒否する。

## Tickの経路

controllerの移動は明示した連続幾何経路の直列phaseで扱う。まずplatformを予定並進させ、接地platformのdeltaをcontrollerへcarryする。このphaseは他の動く地形を含む全経路の安全証明を要求し、証明不能な近接/挟み込みは全状態保持で拒否する。次に地形をTick終端poseで固定し、controllerを水平slide、必要時up→horizontal→downのstep、重力/接地snapの順に動かす。

nested Worldのcontroller targetは終端poseの保存・終端Trigger観測に使う。v8の直線driftをstepのpolyline安全証明と称さない。dynamic/Jointがない限定profileなので、この経路から剛体への中間Impulseは発生しない。移動地形と歩行の同時連続運動一般は本profileの範囲外。

Castは初期overlapを拒否し、非initial4096raw近接候補からskinを残す位置まで進む。法線へ入る残量を固定順に除去する。固定姿勢の支持平面から全並進経路の正の隙間を証明したcontroller専用Castは平行移動をskipできる。公開v7 Castは維持する。stepは頭上clearance・前進・walkable着地点をすべて確認してから選び、通常slideより前進しない候補を採用しない。

遅い入力で1Tick中に着地点へ届かない場合は、最大1/8mの前方Castで有限の着地点までの経路を先に証明し、実入力分だけ高い位置で前進する。`State.StepProgress`へ開始位置・着地点・support ID・開始Tick・入力方向を保存する。継続中はair、Stepped=true、垂直速度0、開始位置Y+StepHeightを維持し、各Tickの実経路を再Castしてwalkableな足場へ届けば下ろす。無入力・逆方向・横方向・阻止・Jump・64Tick上限では段差経路を解除して重力へ戻す。1回の段差経路で追加の持ち上げをしない。保存済みの経路をmoving terrain等で再証明できない場合は明示拒否し、pendingを含め全状態を保持する。

固定姿勢Castは、各現在法線のsupport下限に対し射影closing rateをceilし、全残時間の位置丸めを8rawで包む。旧64反復/1024raw距離guard/4096raw帯は維持する。slide候補の丸め残差はdot≥−4rawを許容し、次segmentを必ず再Castする。skin retreatには64rawの追加guardを置き、最後にexact overlapを拒否する。未使用のwishは4反復で停止した場合に捨て、未検証の残量を進めない。

support以外のmoving terrainは固定姿勢のendpoint AABB unionとの交差で保守拒否する。false rejectionはあり得る。carry支持rootは同一deltaで相対位置が変わらないphaseだけ除外し、歩行phaseでは全child/triangleを再検査する。初期・終端clearanceとfull carry Castを別々に検査する。全phaseのskin距離保証や一般同時移動の滑らかな押し合いは約束しない。

## 保存と失敗

`PHYCTL09` envelope / version9 / 契約fingerprint / 設定 / controller state / nullable pending入力 / nullable段差経路 / 完全nested World / SHA256。最小671bytes、段差経路はflag+84bytes。長さ・flag・ID・順序・値域・参照・姿勢・形状・接地整合性とcanonical再保存を検査し、Restoreは同一topology/設定のみ。Step/SetInput/SetKinematicTargets/Restoreは候補を検査して最後に交換する。cast proof・world Step・終端overlap・保存検証の失敗でもpendingと全状態を保持する。

Tick0は形状から導いた初期接地との一致を必須とする。Groundedなら有限support probeのID/normalと一致し垂直速度0。airならground ID/normalは0、進行中の段差経路がない場合はStepped=false。段差経路はTick0禁止、開始Tick・残存期間・方向・高さ・範囲を検査し、開始足場、持ち上げ、前進、有限walkable着地点の全経路を再証明する。body速度は保存されたdisplacement×64と一致する。結果hit配列もcommit前に確保する。Snapshotは履歴全部の証明ではなく、許容Stateと完全入力/Worldの所有保存である。

## 事前受入

- 平床の256Tick歩行は位置・接地・skinと旧v8 payload SHAを維持。壁/角は貫通せず接線方向へ前進。
- 1/16m以内の段差を越え、上限超の段差と低い天井は越えない。1/64m・1/256mの遅い入力、途中保存、無入力/方向変更/期限での解除を確認する。walkable/steep slopeを分類し、有限Meshの面と隙間を区別する。
- 水平/昇降/停止/反転platformに追従。天井crush、他moving terrainの未証明近接は名前付き拒否し全状態保持。
- Jump/落下/再接地、Trigger/filter、入力/World所有コピー、遅い失敗、再hash破損を検査。
- 非zero接地・入力・platform pending、および段差経路途中から別PID128Tickの全Save/event/final bytes、CoreCLR/NativeAOT/repeatを照合。
- 可視Labでcontroller/段差/移動床/接地を表示し、実操作・Save/Load/Replayと正常GPU回収を確認。

検証の成功は限定Windows x64主要経路であり、全W43/大規模/長期性能/ARM64/G5/全旧回帰/Clone/CI/正式保存点の認証ではない。
