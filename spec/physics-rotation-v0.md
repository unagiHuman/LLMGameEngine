# 回転剛体 v0：試験前契約

2026-10-03、ユーザーの「次よろしく」によりA1/W29b・W30の自由剛体を実装する。旧[数値v0](physics-numerics-v0.md)、translation-only Sphere契約と原goldenは変更しない。独立C#、固定入力、CPUのみ。接触・Joint・CCD・ECS接続・描画は後続。

## 数値と座標

- Scalarは既存Q32.32 RNE checked。QuaternionはXYZW、右手系の能動回転、localからworld、column vector。Hamilton `left * right`はrightを先に作用する。各成分は式の項順にchecked Int128で4項を累積し、最後に1回RNE。積は自動正規化しない。
- Quaternion math ID: `physics-q32.32-rotation-rne-checked-v0`。Conjugateはchecked。CanonicalizeはW→X→Y→Zの最初の非zeroを正にする。符号反転のlong.MinValueはoverflow。
- TryNormalizeはzeroだけfalse。long.MinValue成分は明示overflow。maxAbsで各成分をrescaleしてから未丸め4平方のnearest integer sqrtで割る。符号は保持し、Canonicalizeは別操作。微小(1,1,1,1)rawも(.5,.5,.5,.5)になる。
- ToMatrix3/Rotateはone-round squared normと1の差がinclusive 64raw以下の入力だけ受理。Matrixはrow-major、M11..M33。各回転行列の完全多項式を1回RNE。Transform/行列積もrow/columnの3積和を1回RNE。Identity/Transpose/Diagonalを提供。

## 自由剛体

World ID: `physics-free-rigid-q32.32-sub4-momentum-v0`。最大64body、nonzero uint BodyIdを昇順固定、生成削除なし。呼び出し元がsingle-threadでStep/Save/Restoreを直列化する。Tickはnonnegative Int64。Bodyは位置[m]、速度[m/s]、unit canonical orientation、**world angular momentum** L[kg m²/s]を所有する。omega[rad/s]は姿勢とbody inverse inertiaから導出し、重複保存しない。

Sphereはradius、Boxはhalf extentsを使う。mass 1..16kg、radius/half extents 1/8..8m。Sphere慣性は各軸 `m * (r*r) * (2/5)`、Boxは `m * (hj*hj + hk*hk) / 3`。括弧と左からの順序を固定し、各scalar演算RNE。inverseは `1 / I`。近似2/5もQ32.32 RNE。有理数の独立oracleでこの丸め順を検査する。

入力はTickごとにBodyWrench(force, world torque)とBodyImpulse(world impulse, center-of-massからのworld offset)。カテゴリごとBodyIdをsortし、重複/未知ID拒否。ImpulseはTick開始に1回、`v += J/m`、`L += offset cross J`。Force/torqueは4substepに一定で適用。入力・候補Stateの全検証が済んでからTickとbody配列をatomic commitする。

Tick=1/64s、固定4substep、h=1/256s。各bodyの更新順:

1. `a=force/m; p += v*h + a*(h*h/2); v += a*h`。
2. `L += torque*h`。
3. Sphereは `omega=L*Iinv`。Boxは `omega=R * (IbodyInv * (R^T * L))`（括弧順固定、Diagonal Transform）。
4. `q = Canonicalize(Normalize(q + ([omega,0]*q)*(h/2)))`。毎substep正規化。
5. 範囲とunit/canonicalを検証。速度component±32、位置component±1024、L component±4096、nearest raw omega length≤16。入力force/torque各component±128、impulse各component±32、world offset各component±16。以下の J11b で規定する内部の角速度を除き、超過は旧State保持で拒否。全範囲で長期安定性や物理精度を保証したとは扱わない。

## J11b

2026-12-18 ユーザー決定。FreeRigidBodyWorld、RigidContactWorld、RigidDynamicsWorld とその形状経路に適用する。BatchedRigidWorld は従来の再試行・拒否を維持する。

- 作者の状態設置・定義変更・外部 Impulse は入口で検査する。トルクも外部 Impulse 適用後の状態から接触や Joint を含めず同じ 4 substep で検査する。入力だけで角速度 16 rad/s を超えれば `RIGID_ANGULAR_SPEED` で拒否する。
- 接触・摩擦・Joint は未公開の速度反復を終えてから、積分はトルク適用後と姿勢更新後に、上限を超えた角速度だけを切り詰める。姿勢補正で逆慣性が変わる場合も検査する。形状付き world では上限違反を生む warm の行を従来どおり破棄し、両端を元に戻して蓄積ゼロから解く。各演算の overflow、速度・角運動量成分、残差の検査は維持する。
- Q32.32 の上限を M = 16 × 2³²、角速度 raw の二乗和を n とする。既存の最近整数判定 n ≤ M² + M なら変更しない。超過時は L の全成分に共通の比 M / ceil(√n) を掛けてゼロ方向に整数化する。実際の逆慣性で再計算し、丸めで超える場合は元の L に対して分子を 1、2、4、… raw 減らして再検査する。切り詰め時は角運動量・回転エネルギーの保存を保証しない。
- `LastStatistics` は直近の成功 tick のみ。AngularClampedBodyCount は異なる BodyId 数、AngularClampCount は延べ回数、MaximumPreClampAngularSpeedRaw は切り詰め前の最大 raw（未発生は 0）。拒否時は旧値保持。Save に含めず、Load・Restore 成功直後はゼロ。保存形式・版・契約 ID は維持する。

## Snapshot

独立binary format: 8byte magic、uint version、32byte contract fingerprint、Int64 Tick、uint count、BodyId昇順の全definition/state、末尾SHA256。すべてlittle endian、余剰byteなし、最大64body。Definition(shape/mass/dimensions)、position/velocity、q、Lを保存する。外部配列/byte領域は独立所有。Loadは版/hash/contract/順序/shape/範囲/unit/canonicalを厳格に検査。Restoreはさらにbody definition集合の一致を検査し、拒否時は全旧bytes保持。Loadは別Worldを生成できる。Pending input/cache/allocator/RNGはこのWorldには存在しない。別engine Worldや旧Sphere Saveへ暗黙migrationしない。

## 事前fixtureと予算

決定性と物理妥当性を別判定する。製品コードにfloat/trigは使わない。test oracleはBigInteger rational、Newton sqrt、独立Q128 trig/正規化を用いる。

|Fixture|予算|
|---|---|
|Hamilton/Matrix/inertia・境界/tie/固定seed|独立丸めoracleとraw完全一致、指定中間overflowも一致|
|Quaternion normalization|zero/min拒否、tiny、q/-q、axis/composition、norm squared error≤8raw（fixture入力）|
|Sphere m5 r1, L=(0,0,4), omega=(0,0,2), 256Tick=4s|独立高精度normalized Eulerと各component差≤8192raw、各Tick norm²差≤8raw、energy相対drift≤1e-6。m5 r1のscalar RNE慣性は2kg m²に1raw程度の量子化差を持ちうるのでoracleは実rawからomegaを独立算出|
|上記Sphereの連続解析解|normalized Euler phase lag上界 `T*abs(omega)^3*h^2/12` にquantization余裕8e-6radを加える（omega約2で4sは約4.869e-5rad）。q/-q同値の距離で判定|
|トルクSphere m5 r1, torqueZ=1, 64Tick|Lz=1 bit一致、omega独立慣性oracle一致。semiimplicit回転の連続解component誤差≤0.001（h量子化・方法誤差含む）|
|Box m3, half=(1,2,3), L=(13/4,5,15/4), torque0, 64Tick|world L raw完全保存、omegaが変化、energy相対drift≤2%（このfixtureだけ。一般上限ではない）|
|重心外Impulse/force|独立r cross J、J/m、constant acceleration解析と所定raw予算32以下|
|異なる軸の初期姿勢とworld角速度|初期qはX軸90度、world LはZ軸。独立raw recurrenceと32Tick一致し、積の左右と初期q/-qのcanonical bytes一致を検査。既存予算は維持|
|完全Snapshot|全Tick full bytesをCoreCLR/AOT/repeat別PIDで一致。回転中checkpoint後128Tick suffixとfinal binaryを別PIDで一致|
|拒否/所有|遅いbodyでの範囲失敗、入力重複/未知ID、破損/版/unit/canonical/別topologyを拒否、旧全bytes保持・公開copy隔離|

Normalized Eulerの定速角増分は `2 atan(abs(omega)*h/2)`。許容誤差はこの積分器の事前境界で、決定性一致を精度の代用にしない。性能はharness観測のみ、G5性能/zero allocationの認証は行わない。

Windows x64 CoreCLR/NativeAOTの日常主要経路を`eng/verify-physics.ps1`で新runへ保存する。ARM64/他OS、全旧回帰、fresh clone、hosted CI、正式保存点、可視Physics Labは今回未検証。原W29の角度関数全体/W30の全world統合とG5完成を宣言しない。

一次資料: [Baraff/SIGGRAPHの剛体ノート](https://www.cs.cmu.edu/~baraff/sigcourse/notesd1.pdf) §2.9/2.10/4のworld momentum・Quaternion・慣性の式を参照。[BEPU AngularIntegrationMode](https://docs.bepuphysics.com/api/BepuPhysics.AngularIntegrationMode.html)もmomentum保存とenergy品質の区別を示す。積分器・量子化の契約とfixture予算は本プロジェクトの独立選択であり、外部エンジンの認証を継承しない。
