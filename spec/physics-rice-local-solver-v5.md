# 米の局所区間・非競合Solver v5

2026-10-10。明示 `RiceSolverMode.LocalContacts` の実装契約。数値契約は `physics-rice-local-contacts-q16-v5-experimental`。[進捗と測定](../plans/physics-rice-local-progress.md)／[v4](physics-rice-persistent-solver-v4.md)。同一Capsule・規定運動の球面鍋・床を扱う米専用の実験経路で、Lab／Probeの既定 `cached` は維持する。

## 選択・対象

```csharp
var world = new RiceGrainWorld(1000, RiceSolverMode.LocalContacts);
world.Step(toss: true); // 同じphase順の逐次実行
world.StepJobs(scheduler, toss: false); // caller所有のCore JobScheduler
var restored = RiceGrainWorld.Load(world.Save()); // W05のmode・warm状態を保持
```

Lab／Probeは `--solver local --workers 4`、wrapperは `-Solver local -Workers 4` で選ぶ。複数workerはlocal専用。旧constructorはLegacy、旧ContractId・W02／W03／W04・一般Rigid Worldを維持する。内部Q16.16 nearest-even、公開Q32.32、1unit=1cm、1〜1,000粒、Tick=1/64秒。半径・長軸半長・慣性・重力・摩擦と公開侵入上限0.25mmは既存契約を使う。

同mode・完全保存状態・入力に対する決定性とworker数／保存再開の一致を対象とする。v3／v4との軌道のbit一致は要求しない。描画float、測定時間、独立oracleをauthorityへ戻さない。

## Tick候補と局所clock

Tick開始に各粒のCOM箱と成分別の形状extentを作る。extentは `abs(Axis*Half)+Radius` に保守的な角移動を加え、各成分を包囲球 `Half+Radius+16raw` で制限する。COM箱をextentで広げた候補pairから、Body ID順のunionで独立groupを構成する。各groupを順に実行し、そのgroupだけのclockをTick末尾まで進める。独立group間の並列実行はこの版では行わない。

候補箱・extentはTick内で縮めない。Impulse後の物理積分予定、全NGS補正前後のCOM min/max、NGSの正規化回転弧を覆うextentを検査する。拡張しても新partnerがなければ続行。同じgroupに新partnerが現れた場合は候補を追加して現在区間のBody状態を戻し、その区間を再実行する。別groupとのpartnerが現れた場合は、異なるclockの状態を混ぜず、Tick開始の受理状態から候補groupを組み直す。Tick試行の上限16に達した場合は `RICE_PREDICTION_RESTART_LIMIT` で拒否する。

COMの各線形積分・補正線分は端点の箱に収まり、回転中の全Capsuleは検査済みextent内に収まる。したがって箱・extentが維持される間、未登録pairが接触する経路を候補外へ隠さない。候補pair65,536、持続contact32,768の上限超過も拒否する。

## 区間幅・分離証明・通過防止

各groupは残りTick以下の最大二進区間から開始し、移動不適合または品質不適合なら幅を半分にする。dt rawは16〜1024、最小幅はTickの1/64（1/4096秒）。区間はwhole Tick内に収まり、4Tickごとの作者toss keyframeをまたがない。

近傍pairの物理移動上界は、相対COM速度のL1積分、両長軸端点の角移動、丸め余裕を加え、Impulse後にも `Radius/2-4raw` 以下を要求する。これは約0.5mm。鍋には相対COM速度・pivotからのlever・作者角速度上界・pose丸めを使い、床には鉛直移動を残す。遠いpairはv4の投影分離下界と相対COM／Axis drift、または成分別AABBの分離marginが今後の移動より大きい場合だけ、大きい幅を許可する。遠い床／鍋も実分離marginまたは全包囲球が開口上に残る条件で省略する。最速粒をWorld全体の一律幅へ適用しないが、接触で一つになったgroup内では同じ幅を使う。

位置補正量Pは、各NGS補正のCOM差L1と `ceil(Half*Axis差L1)`、丸め余裕を累積する。近傍の物理移動上界Mに対して、次を受理条件とする。

| 対象 | 物理積分とNGSの合計上界 |
| --- | --- |
| 米間pair | `M + P_A + P_B <= 2*Radius - InternalDepth - 128raw` |
| 床・球面内部 | `M + P <= Radius - InternalDepth - 128raw` |

`InternalDepth=Radius/4-8raw`。区間開始のfresh侵入上限から、pairの中心線距離は少なくとも `2*Radius-InternalDepth`、床／球面内部の中心線と壁の距離は `Radius-InternalDepth`。距離の変化はこの移動上界以下なので、上式は中心線が壁・相手中心線を跨ぐまでの余裕を128raw以上残す。

遠い対象のNGS予算には接触表面のmarginをそのまま使わず、中心線までの分離下界へ戻す。床／内部球面は `surfaceMargin+Radius`、pair証明は `remainingMargin+2*Radius+Radius/2`、pairのAABBは `boxMargin+reach`（ここで `reach=2*Radius+16raw`）。これらから物理移動Mと128rawを引いた残りをPの上限にする。far判定の物理移動条件、終端侵入cap、中心線の128raw余裕を維持したまま、表面marginだけをNGSへ割り当てて過剰に拒否する問題を除く。開口上に包囲球全体が残る分岐は、その高さの余裕を使う。

これは完全通過を防ぐ条件で、区間内部の侵入が常に0.25mm以下であるという認証ではない。開口より上のendpointには壁guardが適用されないため、rim近傍をこの内部球面の距離下界へ含めない。開口からの出入り・既存の外側粒の扱いを保ち、厚いrim／外壁との一般CCDは未対応。

## 持続manifold・計算準備

Tick／候補追加時にpairのFeature0/1、鍋／床のFeature0〜3のslotを準備する。安定した区間はslotを直接参照し、v4と同じAxis変化・相対COM変化の範囲内で局所parameterと法線を再利用する。範囲外または位置品質不足なら、その近傍だけwitnessを再生成する。米間の予測row範囲は中心線距離 `2*Radius+Radius/2`（接触から約0.05cm先まで）。候補のswept集合全体とrow生成の近傍集合は別に保持する。

数値rowのarm・法線・両Axisが完全一致する場合だけ、Jacobian・慣性response・自己K・摩擦responseを再利用する。gapと鍋接触点速度は現在poseで更新する。二点block行列は同じpose epoch・dt・soft設定内で再利用する。接触集合が同じ間はcanonical順とphase coloringを再利用する。全NarrowphaseをTick一回へ固定する契約ではない。

warm Impulseは接触ごとの `PreviousStep` からdt比を求める。witness再生成時と速度rowからの保存時に、Body・feature対応、parameter差1/25以内、法線内積19/20超を確認する。摩擦引継ぎには法線の完全一致も必要。別attemptの未準備row、新witness、離れた接触の摩擦を流用しない。v4のInt128切捨てによるCoulomb円clampを維持する。

## Soft Step・Jobs・局所NGS

重力とwarm startの後、bias付き法線を2pass・摩擦を1pass解く。姿勢積分後は現在arm／Axisでrowを更新し、biasなし法線を1pass・摩擦を1pass解く。角周波数は `ω=2048rad/s`、臨界減衰。dtをh、gapをg、slopをsとするとbiasは `-min(0,g+s)*ω/(2+hω)`、soft係数は `a=hω`、`m=a(2+a)/(1+a(2+a))`。離れた接触は `-g/h` の予測targetを使う。

同pairの二点支持を2×2非負LCPへまとめる。行列不適合なら逐次rowへ戻る。共有Dynamic Bodyを書き換えるblockを異なるphaseへ割り当て、phaseを固定順で進める。phase内の非競合blockは128個ごとのrangeでCore Jobsへ渡す。worker1とworker4でも同じphase・block順を使い、壁は読み取り専用。schedulerはcallerが所有し、Worldは作成・破棄しない。worker例外は完了待ち後にownerへ伝える。

積分・relaxation後の現在幾何に対して侵入上限を検査する。投影下界で侵入上界を証明できるpairはその証明を使い、それ以外は有限segment closestを再計算する。品質不足の場合だけwitnessをrefreshし、COMと角poseを連成する局所NGSを各区間最大4sweep行う。侵入が `InternalDepth` を超えるrowだけ従来のPositionSlopへ戻す正のrhsを設定し、許容内のrowはrhs0とする。ただし二点blockの交差項K01が負なら、rhs0の側にも連成した補正が生じるため、違反row以外が全く動かない契約ではない。NGSは実Velocityとworld angular momentumを変えない。修正中のCOM min/max・形状extent・累積移動を全て検査し、終端だけのCOM repairは行わない。

各区間終端で `InternalDepth` 以下を要求する。通過できなければ区間を戻して半分にし、最小幅でも不適合ならTickを拒否する。最終Tick末尾にも、別の静的broadphaseとfresh実Capsule／鍋／床で全groupを一緒に検査する。品質上限を緩めず、Body・clock・toss・warm保存・前回受理statsをまとめて公開する。拒否時は受理状態とSaveを保持する。

## W05保存・診断

`RICEW05` はheader44bytes、粒96bytes、接触180bytes。v4の接触172bytesに各contactのInt64 `PreviousStep` を加える。最大サイズは1,000粒・32,768contactで5,994,284bytes、保存上限6MiB内。W02／W03の100,000bytesと旧レイアウト、W04を変更しない。

接触順序・重複・key・parameter・法線／Axis norm・Impulse・摩擦円・総長に加え、各contactのdtを16／32／64／128／256／512／1024rawに限定する。同mode Loadは全warm状態を保持し、別modeへの明示変換は入力保存を検証したうえでwarmを捨てる。候補箱・証明・phase・数値K・Jobs graph・timings・statsは再生成可能なscratchであり保存しない。

`Substeps` は全groupの受理区間数の合計、`BodyIntegrations` は実際に実行した局所Body積分数、`PositionRepairs` は局所NGS sweep数。`PositionIterations=0` は終端COM repairを廃止した意味で、位置補正が全くないことを意味しない。`LocalGroups`、`PredictionRestarts`、`JobPhases`、`JobBatches`も既存の統計へ追加する。

一般ECS／Rigid World／SDKへの統合、NativeAOT、GPU込みhost、別CPU／他Target、長時間性能と正式出荷受入はこの版で認証しない。固定品質を守る実験経路として保持し、実時間64Hzの達成と既定採用は別の判断とする。
