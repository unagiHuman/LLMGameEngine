# 摩擦・warm start・Joint・限定CCDの事前契約

2026-10-03、ユーザー依頼「摩擦・warm start・Joint・CCDをよろしく」。原P4 W36〜41/W43の限定実装。旧[接触v0](physics-contacts-v0.md)のコード/Saveを保持し、新`RigidDynamicsWorld`に追加する。正式G5/全形状CCDではない。

## 数値・順序・範囲

Managed C#、既存Q32.32/checked/RNE、world角momentum所有、local→world quaternion、固定1/64秒Tick。4substep各1/256秒、12velocity/16position反復。1substepはforce/torque kick→contact/joint warm→contact・Joint velocity→pose drift/CCD→position補正。symplectic kick後の速度をlinear driftに用い、姿勢はnormalized Euler。旧free/contact積分器を変更しない。Body/Plane/Joint/inputをID順に整列、接触はA/B/feature、JointはID順。contact→jointの順を各velocity/position反復で固定する。接続Jointのbody pair同士は衝突を無効にする。

最大64body、16plane、64joint。bodyのmass/寸法/位置/速度/L/omegaとforce/torque/impulseは旧回転範囲を維持。gravity成分±16、restitution[0,1]、共有摩擦係数mu[0,2]。staticはinverse mass/inertia0でv/L0。Body/Plane共有ID、Joint独立非zeroID。接触depth最大1/2m、slop1/4096m、残差1/2048m。Joint最終anchor/axis残差各1/1024（m/軸の距離）を超えたTickは拒否。最大各constraint accumulator成分/normal512Ns、warm contact最大8192点。極端な組み合わせ全域の安定性を保証せず、決まったbounds/residual拒否を返す。

2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。

## 摩擦と永続接触

normal方向A→B、共有world接触点。相対速度にomega cross rを含める。normal lambda>=0。接線basisはnormalの絶対成分が最小のX/Y/Z（同値はこの順）からcrossをmax成分rescaleしてunitにし、第2軸n cross t1。2×2接線有効質量を解き、**蓄積**world接線Impulseを長さmu*normal lambdaの円へ射影する（丸め余裕64raw）。反対向きJとr cross Jを両bodyへ適用。static/kineticの係数は共有1値で、rolling/torsional摩擦は未対応。

永続cacheはA/B/feature、両local anchor、unit normal、normal lambda、world tangent impulse。最新幾何のpair/featureに対しlocal anchor距離各1/32m以下、normal dot>=0.99だけ再利用し、接線を現normalへ射影して円へ再clamp。離れた接触は削除。position補正後の最新幾何にanchorを再結合し、順序を正規化する。warm無効ではcache/Joint accumulatorを開始時zeroにする。常にcurrent geometryから拘束を構築し、保存cacheだけで幽霊接触を生成しない。

## Joint

Ball Socketは両local anchorの一致3軸。Hingeはanchor一致＋local unit axis一致2軸、軸へ垂直なunit referenceからsigned angle[-pi,pi]を整数CORDIC atan2で求める。ゼロ/非unit/非垂直axis/reference、未知body、same body、static-static、重複IDを拒否。anchor成分±16m。角度limit[-pi,pi]でlower<=upper、motor speed±8rad/s、最大motor torque[0,128]Nm、1substep蓄積motor impulseをtorque*hへclampする。lower/upper限界で外向きmotorを抑え、unilateral limitと両立させる。Ball Socketへhinge機能を付けた定義は拒否。

JointStateはlinear/world alignment impulse、signed limit impulse、motor impulseを保存。position correctionはCOM/姿勢を有効質量に応じて修正し速度を直接加算しない。Joint診断はanchor/axis誤差・angleとmotor impulseを取得可能。破断/姿勢motor/全ragdoll/sleepは後続。

Jointの3×3有効質量はchecked Fix64 Gaussian elimination、最大絶対pivot・同値は先のrowで固定する。接線2×2はchecked Int128 determinant/rational RNE。CCD quadratic discriminant/rootはbounded BigInteger整数平方根/有理数を用いる。floatに置換しない。割り当てを含むためzero allocationの達成とは扱わない。

## CCD

明示指定したdynamic Sphereだけをcontinuousにする。linear Sphere→Plane、Sphere→並進Sphere、Sphere→static OBBを支持する。拡大OBBの角を真のSphere接触と扱わず、rounded-box距離を使う。fractionはQ32.32[0,1]、normalはmoving Sphere→target。start overlapはfraction0。正確な接線を含め、指定接触帯4096raw内をhitとする。Sphereの回転は幾何へ影響しない。

全bodyを最小TOIまで同時driftし、衝突Impulseを適用して残時間を再sweep。同fractionはmoving BodyId/TargetId順。最大8impact/substep、closing判定はvn<-1/65536m/s。上限/未解決zero進行は全Tick拒否。Sphere対象Joint、Scene内dynamic Boxを含むCCD、Capsule/Box/Meshのcontinuous authoringは明示拒否。discrete Box接触は継続して使える。CCDを無効にしているbodyの高速通過抑制は保証しない。

## 完全保存と失敗

新magic/version/全contract fingerprint/SHA256、Tick/settings、全bodyとstatic flags/pose、plane、Joint定義/state、CCD ID、cacheをcanonical binaryで保存。永続allocator/pending/RNG/sleepはこのWorldにない。cache順序/ID/normal/円/anchorとcurrent geometry、joint stateの範囲/active limitとmotor上限を再hashされた破損でも検証する。Loadは別World生成、Restoreはsettings/static topology/Joint/CCD同一性を要求。全input/候補body/cache/Joint state/戻りeventを準備した後だけcommitし、拒否では全Save bytesを保持する。公開配列を変更してもWorldを変更できない。

## 試験前の主要受入

- 解析single-contact摩擦とJoint有効質量/Impulseは独立有理数oracleで1024raw以内、momentum 1e-6kg m/s、angular momentum 1e-5kg m2/s、elastic/inelastic energyは旧予算を維持。摩擦でkinetic energy増加<=1e-5J。Coulomb円・motor上限は64raw余裕。
- gravity-8/mu0.5のcube床上静止/滑り512Tick、静止残差depth1/2048m、velocity/omega各1/1000、滑りは減速・静止し、無摩擦との独立対照を記録。斜面でmuを超える勾配は滑り、下回る勾配は指定256Tick位置drift<=1/64m。2段cube stack256Tickはdepth1/2048mと有限boundsを確認。
- Ball Socket振り子/Hinge扉256Tick、anchor/axis各1/1024、limit overshoot<=1/512rad、motor上限。limit+motor競合/方向逆転/authoring順/退化を確認。
- Sphere sweepの独立face/edge/corner/相対球/Plane解析fraction差<=4096raw、contact距離<=4096raw、明確なmissのfalse hitなし。CCD Worldの反発/残時間、複数TOI/tie/unsupported/impact上限拒否を確認。
- warm cacheとJoint stateが非zeroの途中checkpointから128Tick suffixの全Save・event・finalを同process/別PID、Windows CoreCLR/NativeAOT/repeatでbyte一致。cache削除、再hash破損、late failure、public copy隔離、旧v0 payload維持。
- 変更を含む新runにSource/Build/PID/生payload/原失敗を保持。通常確認は`eng/verify-physics.ps1`、GPU/他OS/ARM64/fresh clone/CI/全旧回帰/G5/性能予算は今回認証しない。

原理の一次資料: [CattoのSequential Impulses](https://box2d.org/files/ErinCatto_SequentialImpulses_GDC2006.pdf)、[Baraffの剛体衝突](https://www.cs.cmu.edu/~baraff/sigcourse/notesd2.pdf)。固定小数点・順序・保存・対応範囲の選択は本契約である。
