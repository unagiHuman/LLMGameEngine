# Worldの接触・Joint拘束準備の再利用

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の追加工程12。旧productionはce3f700。工程11のAABB実験の次として、連続配列と成功計算の再利用を実際のWorld Tickへ接続する。結果・採用判断は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 接触のBody位置を一度だけ解決

通常速度Solverの各接触行に、candidate内のBody A／B位置を保持する2つのint配列を設ける。初回は元のA→B `Read`を実行し、成功後だけ位置を記憶する。以後は同じcandidate配列の現在Bodyを読む。速度・角運動量・接触Impulseをコピーして保持しない。

このphaseの速度反復はBodyのID・定義・位置・姿勢・配列配置を変更しない。従来の`Store`はIDから同じ位置へ書き込むため、解決済みの行はA→B順にその位置へ直接格納できる。接触の順、法線／摩擦の計算、Jointの計算順、checked例外、反復数、全Body検証と最後の残差検査を維持する。法線／摩擦metricとBodyMathの既存準備はそのまま使う。

位置はcandidate-localで、World全体の添字をworkerへ持ち込まない。両endpointがRigid Bodyの場合だけ準備し、Plane／Mesh代理endpointを含む行は両端とも従来の`Read`／`Store`へ戻す。Legacy比較経路はこの準備を無効にする。

配列は`StepCandidate`私有の`VelocityPhaseWorkspace`に置き、serialと各islandで別に所有する。同StepのsubstepではJobsを全drainした後だけ容量を再利用し、phase入口で全準備済み印を消す。次Tick、World、Fork、Load、公開配列、保存には引き継がない。失敗候補の準備を成功状態へ公開しない。

## Joint Projectionの回転行列

`RigidShapeJointProjection.TryCreate`のBall／Hingeで、anchorを変換した成功行列を同じJointのaxis／reference変換へ使う。Geometryありは既存の`MatrixForOrientation`、raw Bodyは元と同じ`ToMatrix3`を使用する。元のA anchor→B anchor→error→axis A→axis B→referenceの順を維持し、先に全Jointを計算しない。

行列は完全なraw Quaternionをkeyにした成功計算だけであり、Bodyの検証済み証明ではない。`Validate`、軸の正規化、反対軸のfallback、limit評価、row上限、factor／RHS／残差と候補交換の位置を維持する。Advanced Joint、Coupled contact Jobs、逐次PGS、CCDを変更しない。Legacyは元の`Rotate`を通る。

## 比較の範囲

`eng/verify-physics-world-preparation.ps1`と`Engine.Physics.WorldProbe`で、Engine.Core／Engine.Physicsだけを参照した同じ診断を旧・新のRelease CoreCLR／NativeAOTへ接続する。各productのsource／binary SHAを記録する。通常JIT・自然GCで同じwarm32／測定32Tick、保存とevent hashは窓外、phase timing有効の短窓は別processとする。

dense64とJoint付きの小さいCoupled SceneでTick全体を比較する。必要な意味確認は全保存／event一致、非連続ID・共有Staticのserial／Jobs1/2/4、途中Load、Plane／Mesh fallback、一般3D回転のraw／Geometry Hinge、接触変化、後段失敗時の保存保持とretry。Legacyも独立processで比較する。無関係なGPU／Console／全SDKの成功済みsuiteを繰り返さない。

SIMD演算やネイティブ共有DLLの新しい呼出境界は今回追加しない。毎行の依存したQ32.32演算を並べ替えず、まず不要な辞書／worker二分探索と回転行列生成を減らす。実測は短いWorld窓であり、host／描画、一般4,000全稼働、長期64Hzや全Targetの受入とは区別する。

完了後は今回の私有mirror／build／CLI cacheと大きい毎Tick traceを削除し、小さい集計・source／product台帳、失敗と悪化を含む記録だけを残す。

再実行は新しい出力先を指定し、Buildの後にVerify／Legacy／Cost／Phaseを順に実行する。各Actionは旧・新、CoreCLR・NativeAOTを逐次起動する。成功済み出力の台帳は上書きしない。

```powershell
pwsh -NoProfile -File eng/verify-physics-world-preparation.ps1 -Action Build -OutputDirectory artifacts/physics-large-world/stage12-new
pwsh -NoProfile -File eng/verify-physics-world-preparation.ps1 -Action Verify -OutputDirectory artifacts/physics-large-world/stage12-new
pwsh -NoProfile -File eng/verify-physics-world-preparation.ps1 -Action Legacy -OutputDirectory artifacts/physics-large-world/stage12-new
pwsh -NoProfile -File eng/verify-physics-world-preparation.ps1 -Action Cost -OutputDirectory artifacts/physics-large-world/stage12-new
pwsh -NoProfile -File eng/verify-physics-world-preparation.ps1 -Action Phase -OutputDirectory artifacts/physics-large-world/stage12-new
```
