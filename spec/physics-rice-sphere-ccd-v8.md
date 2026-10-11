# 米のSphere予測／CCD Solver v8

2026-10-11。球形米の近傍だけで区間を細分化し、孤立した高速粒や共通並進による全体の小区間の強制を避ける明示実験mode。[低反復v7](physics-rice-sphere-contacts-v7.md)／[v7の基準測定](../plans/physics-rice-sphere-fast-progress.md)を引き継ぐ。最終fresh初回あおり32Tickは平均61.026ms、今回のv7対照は20.671msで、性能優位と実時間64Hzは受理しない。[最終結果・適用範囲](../plans/physics-rice-sphere-ccd-progress.md)に原本と時間の揺れを記録する。

## 選択と維持する条件

```csharp
var world = new RiceGrainWorld(1000, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere);
world.Step(toss: true);
```

`SphereCcd` はenum末尾値5、数値契約は `physics-rice-sphere-ccd-q16-v8-experimental`。Sphereを明示し、Capsuleとの組合せは拒否する。CLIの `ccd` は `--shape sphere` を必須とする。v7の `sphere`、v6のSphere Persistent／Local、旧Capsule v2〜v5、constructorとProbe／Labの既定は変更しない。

内部Q16.16、公開Q32.32、1unit=1cm、Tick=1/64秒、粒数1〜1,000、Sphere半径R=9707raw、Half=0を保つ。質量、μ0.3、球の等方慣性と摩擦spin、法線角Jacobian0もv7と同じ。soft法線1回＋full摩擦1回→積分→hard法線1回＋Coulomb clampのみの順序、exact係数再利用、pair slotとcanonical接触順を使う。

これは全Bodyが同じclockへ進む経路。近傍判定で区間幅を選ぶが、受理する各区間で全Bodyに重力と姿勢積分を実行する。粒ごとの独立clock／局所group積分、厳密TOI時刻への直接移動、CCDのJobs並列化は実装していない。workersは1で、LocalのJobs経路へは入らない。

## 静的候補を使える証明

Tick開始に既存gridから候補を作り、そのorigin COMを保存する。`Cell=3*S/5`、`skin=S/10`、S=65536。静的候補から除外されたpairは、origin距離に対してCell付近の保守的下界を持つ。

各Bodyについて、Body0の共通並進を差し引いた現在位置と予定終点が半径 `S/12-4raw` の球内にあるか調べる。線分と球の凸性により中間もその球内で、pairの相対変位は最大 `2*S/12`。丸め余裕64rawを差し引いても次を満たす。

```text
Cell - 2*S/12 - 64raw > 2*R + skin
```

この不等式により静的候補にないpairが区間途中で接触近傍へ入らない。共通並進は相対距離を変えず、絶対移動の大きさだけでは候補を再構築しない。証明は予定速度で評価し、Impulse後にも再検査する。

## swept相対AABBと追加候補

静的証明が使えなければ、全Bodyの整数平均速度を共通移動として差し引き、各COMの始点／予定終点を包むswept AABBを構築する。各boxの拡張は `R+S/20+16raw`。双方の拡張が接触skinを含み、16rawは予定終点の丸め余裕となる。同じ共通移動を全Bodyへ使うのでpairの相対軌跡を保つ。

X最小値、同値ではBody IDで整列し、X／Y／Zのbox重なりから候補を作る。Body ID順のpairとmembership bitsetで重複を防ぎ、候補65,536の既存上限を守る。静的候補から移行するときも、準備済みpairをmembershipへ移して保持する。積分前に通常gridの再構築でswept候補を上書きしない。

法線／摩擦Impulse後に、変わった予定速度のcoverageを再検査する。新しいpartnerは既存候補とのunionへ追加する。各新pairの現在COM差について、少なくとも一軸が厳密に `abs(delta)>2*R+skin+4raw` なら、接触準備はwarm検索より前にそのpairを除外する。新pairが全てこの条件を満たす場合は現在のImpulseを変えないため、coverage unionと全pairのmotion guardを維持したまま解き直しを省く。

一つでも全軸がreach内の新pairがあれば保守的に再実行する。区間開始のVelocity／Momentumを復元し、追加候補を含めて同じ区間を解き直す。実再実行は同じ幅で8回まで。coverage容量、近傍motion条件、再実行回数の条件を満たせなければ幅を半分へ落とし、再準備する。最小幅でも満たせない場合は拒否し、候補を黙って落とさない。

## pairの連続区間判定

予定相対移動 `move=(vB-vA)*dt` に対し、近傍の移動budgetは `R/2-4raw`。`L1(move)+8raw` がbudget以下なら小移動として受理できる。それを超える場合はCOM相対線分全体の距離下界を計算し、全区間で `2*R+16raw` より遠いpairだけを受理する。両条件に入らないpairが幅の細分化を要求する。

距離下界はunscaled Int128の内積から最近点parameterを求め、整数parameterと点の丸めが作る過大評価を `ceil(|move|/S)+4raw` で差し引く。Rootのnearest値は二乗比較で厳密floorへ補正する。始点／終点だけの距離一致を中間の通過防止へ読み替えない。

高速でも遠い粒や同速並進は広い幅を使える。一方、接触近傍で798cm/sの相対速度を持つpairなどは、最小幅でもbudgetに入らず `RICE_SWEEP_SPEED` となり得る。絶対399cm/sの孤立粒を旧v7と同じ理由で拒否することは要求しない。

## 床と移動鍋の連続証明

床は静的平面Y=-4cm。Sphereの線形COM軌跡が両端で床から `R+16raw` 以上離れていれば中間も床を通過しない。床に近い場合はY移動の絶対値＋4rawを近傍budgetへ制限する。

鍋は既存の開いた球面膜と著者keyframeを使う。位置Pは4Tick単位で線形補間し、回転parameterは `|u|≤0.1`、`q=(0,0,u,1)/sqrt(1+u²)`。球面中心は `C=P+Rotate(0,BowlRadius,0)`。この軌道の `|C''(u)|≤4*BowlRadius` から、中心の弦と実軌道の差を `BowlRadius*du²/2` 以下に抑える。duは整数の上界として求める。

COMと球面中心の相対軌跡には、この曲率上界と152rawを加える。152rawはPoseAtの量子化だけでなくQ16 inverse-rotationのmetric誤差を含む余裕で、現在の有界位置と著者回転範囲に限定する。

- **内側**：相対始点／終点の距離上界の最大＋曲率＋152rawが `BowlRadius-R` 以下なら、球は全区間で膜の内側を保つ。
- **外側**：相対線分の距離下界−曲率−152rawが `BowlRadius+3*R+16raw` より大きければ、全区間で既存の有限膜近傍の外に留まる。
- **開口より上**：現在のlocal YからRと区間全体の相対変換移動上界を引いてもBowlDepthより高ければ、Sphere全体が開口より上に留まる。
- **その他の近傍**：粒とpivotの相対並進、角速度上界×lever、変換丸めを含めたwallMoveを `R/2-4raw` 以下へ制限する。

開口判定は両端のlocal Yだけに頼らない。著者軌道以外の一般回転床、任意鍋入力、厚いrim／外壁のsolid CCDを認証する条件ではない。既存の有限膜admissionと、膜外にある粒の扱いは維持する。

## 幅選択、終端repairと原子性

幅はTick内の二進整数区間で、最大S、最小S/32。残りclockを超えず、dtは `width/64`。保存された前回warmStepがあれば `max(S/32, warmStep*64)` を幅のhintに使い、coldではS/4から開始する。旧warm形式が許すdt raw16をW08でLoadした場合も、このclampで最小幅を下回らない。hintから広げる場合も予定相対sweepを検査し、実際のImpulse後のguardが最終判断を行う。warmStepは最終区間dtであり、Tick全体のdtや無検査の保証幅ではない。

Tick終端ではswept状態を解除し、静的候補を作り直してfresh residualを確認する。既存最大32passのCOM repairと公開0.25mm上限、内部1630raw境界を保つ。各repairの前に**現在の実COM／Axis**をpreviousPosition／previousAxisへコピーし、そのpassの修正応答へ使う。古いTickや以前のpassのCOMを再利用しない。

32pass後も `RICE_CONTACT_RESIDUAL` なら、未公開のTickを受理状態から再実行し、区間幅上限を半分にする。上限はSからS/32までで有限。最小上限でも残れば拒否する。このTick再試行はresidualだけが対象で、別の境界拒否を無条件に繰り返さない。

Body、warm、clock、toss、公開stats／timingsは全guardとwarm候補検査が終わるまで更新しない。失敗後のscratchと候補unionを受理状態として保存せず、同じWorldの再試行で作り直す。受理時のtimingsは失敗したTick試行の費用も含む。`RetryCount` はTick再試行、`SegmentRetries` は受理Tick内の幅縮小、`CandidateExpansions` は成功したcoverage再検査で候補が増えた回数（追加pair数ではない）、`PredictionRestarts` は同幅の実再実行だけを表す。`BodyIntegrations=Substeps*Count` は受理Tickの積分数で、失敗したTick試行の積分数までは加算しない。

## W08と明示変換

`RICEW08` はSphereCcd／Sphereだけを許可し、W07と同じheader48bytes、Body96bytes、warm contact172bytes。Solver値5はoffset28、shapeは32、contactCountは36、warmStepは40、Bodyは48から始まる。LocalのPreviousStepは追加しない。

`Load(bytes)` はmode／shapeとwarmStepを含むwarm状態を復元する。二引数Loadは保存shapeを保持するので、Capsule保存をSphereCcdへ変える場合は拒否する。三引数 `Load(bytes, SphereCcd, Sphere)` は明示変換としてBodyとclockを保持し、modeまたはshapeが変わればwarm／warmStepを捨てる。捨てる場合も元形式のcontact、順序、Impulse、摩擦、dt、形状と角速度境界を全て検査する。

W06は旧Sphere Persistent／Local、W07はSphereContacts、W08はSphereCcdと対応させ、headerとmodeの取り違えを拒否する。W02〜W05の旧Capsule形式は保持する。Snapshotへswept box、membership、追加候補、係数cache、幅上限の試行状態やtimingsを保存しない。同v8・完全状態・同入力での再実行／warm Load一致を対象とし、v7との軌道一致は要求しない。

## 手動入口と確認範囲

新しいoutputを指定し、ビルド済みProbeから短い専用fixtureを実行できる。

```powershell
# <Probe.dll> は今回のSourceから作ったCoreCLR製品の絶対pathへ置き換える。
& ./.tools/dotnet/dotnet.exe '<Probe.dll>' --solver ccd --shape sphere --ccd-fixtures --output artifacts/physics-rice-ccd/manual-fixtures
& ./.tools/dotnet/dotnet.exe '<Probe.dll>' --solver ccd --shape sphere --sphere-fixtures --output artifacts/physics-rice-ccd/manual-sphere
./eng/verify-physics-rice.ps1 -Grains 1000 -Solver ccd -Shape sphere -Packing matched -Warmup 128 -Ticks 32 -Identity -OutputDirectory artifacts/physics-rice-ccd/manual-probe
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -OutputDirectory artifacts/physics-rice-ccd/manual-lab
```

`--ccd-fixtures` は孤立高速粒と床pileの一致、Cell外の接近pair、Impulse後の新partner、共通並進、床／鍋への接近、曲率付きtoss、近傍最小幅拒否とlate位置拒否、warm suffix、同じWorldの再試行を対象にする。`--sphere-fixtures` のMode5はpair／鍋／床、spin、離床／再接触とlate原子性を確認する。Mode5では準備skin内に支持0のspeculative rowが残っても、surface gapがPositionSlopを超えれば物理的な離床として扱い、Coulomb cap0と再接触時の正の支持を検査する。旧v7の離床期待と床上孤立399cm/s拒否caseを変更しない。

最終CPU比較は同SourceのCoreCLR／Release、1,000粒、matched cold中心配置、128Tick warmup後の初回あおり32Tickで実施し、再実行、Loadと独立oracleを測定Stepの外へ置く。限定CCD12＋Sphere7の計19fixtureはpassed。新partner fixtureは `CandidateExpansions>0`／`PredictionRestarts=0` を確認した。不活性pairの解き直しを省く前の試作と、最終Save SHA `672e3808…d3895` は完全一致する。数値を保つ仕事量削減と、v7比の性能優位未受理を区別する。[最終進捗](../plans/physics-rice-sphere-ccd-progress.md)に速度、仕事量、最大侵入、拒否／retryと保存一致を結び付ける。GPU込みLab／host、一般ECS、SDK、NativeAOT、他CPU／Target、長時間・全root Build・正式出荷の認証には含めない。
