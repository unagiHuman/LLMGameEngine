# 米の持続接触Solver v4

2026-10-10。専用米prototypeへ追加する明示`PersistentContacts`の実装契約。数値契約は`physics-rice-persistent-contacts-q16-v4-experimental`。同じCapsule・鍋・床を扱う実験経路であり、一般Rigid Worldへ変更を適用しない。性能測定と残務は[専用進捗](../plans/physics-rice-persistent-progress.md)へ分ける。

## 選択と数値境界

```csharp
var legacy = new RiceGrainWorld(1000); // 旧constructorはLegacy
var persistent = new RiceGrainWorld(1000, RiceSolverMode.PersistentContacts);
var restored = RiceGrainWorld.Load(bytes); // 保存modeとwarm状態を維持
var converted = RiceGrainWorld.Load(bytes, RiceSolverMode.PersistentContacts);
```

Lab／ProbeとPowerShell wrapperは`--solver persistent`／`-Solver persistent`で選ぶ。既定`cached`を維持する。公開`ContractId`は旧v2のまま、v4は`PersistentContactsContractId`、実行中の選択は`SolverMode`／`SimulationContract`で確認する。旧constructor署名とStatisticsの旧constructor／Deconstructを維持する。以下の持続接触・分離証明・相対鍋motion guard・摩擦clampはv4専用で、旧v2／v3の数値・保存経路へ適用しない。

内部演算はQ16.16のnearest-even固定演算、公開姿勢・侵入量はQ32.32。1unit=1cm、1〜1,000粒、物理Tickは1/64秒。半径・長軸半長・慣性・重力・摩擦は既存米prototypeを維持する。描画floatと独立oracleをauthorityへ戻さない。同mode・完全状態・入力に対する決定性と保存再開一致を対象とし、Legacy／CachedContactsとの軌道のbit一致は要求しない。

## 持続接触とwarm start

米間接触はBody IDの`A<B`と`Feature=0/1`で識別する。接触の長軸parameter、法線、作成時のAxisとPosition、法線・二方向摩擦Impulseを保持する。鍋／床は`B=-1`とし、Feature0/1が鍋の二端点、2/3が床の二端点。鍋を有限質量Bodyへ変えず、作者poseから接触点速度を計算する。

米間manifoldは、両Axisの差の長さが1/40以下、相対COM変位が1/25unit以下なら局所parameterと法線を再利用する。範囲外なら実有限segmentのwitnessを再生成する。ほぼ平行な二点支持は既存の有効な両端witness、その他は一点。二点から一点への移行では未使用featureを無効化する。鍋／床の候補・法線は各区間で更新する。これは各Tickの全Narrowphaseを厳密に一回へ制限する契約ではない。

再生成後も、旧法線との内積が19/20を超え、両parameter差が1/25unit以内の場合だけ旧法線Impulseを引き継ぐ。摩擦Impulseの引継ぎには法線の完全一致も必要。同じfeature番号だけでwitness対応を決めない。

区間開始時は前回区間のdtに対する比でImpulseを拡大・縮小し、現在のBodyへwarm startする。法線Impulseは0〜512unit、摩擦は二方向の合成を`μ=0.3`の円内へ制限する。離れた接触の摩擦は解かない。法線responseと摩擦responseは必要時だけ準備する。Impulseは跨区間・跨Tickで保持し、最後に受理された有効接触だけを保存対象にする。

摩擦のcapは従来の固定`3·Scale/10`と法線Impulseから求める。合成Impulseがcapを超える場合、各成分についてexact Int128分子`成分·cap`を合成長の上界で割り、符号付きのゼロ方向へ切り捨てる。上界は`Root(t0²+t1²)+1`とし、丸めたQ16 scaleを再乗算しない。これにより大きいImpulseの量子化でも摩擦円を外へ拡大しない。保存検証の4raw余裕は演算capを拡張する設定ではない。

## 非接触pairの分離証明

`RiceGrainSeparationCache`は、接触reach（`2·Radius+0.1unit`）を超えて離れた候補pairについて、後の区間でclosest再計算を省くためのderived cacheを保持する。closestのwitness方向を手掛かりに任意の非zero法線`n`を選ぶが、closestが最短距離を返したことを証明の前提にしない。両segmentをその軸へ投影し、COM投影から`Half·(|AxisA·n|+|AxisB·n|)`の切上げと64rawを差し引く。その正の値を`ceil(|n|)`で下側へ整数除算し、raw値で`floor(projectionRaw·Scale/ceilNormRaw)`を求めると、丸めと端点範囲を控除した分離距離のlower boundになる。さらに接触reachと64rawを引いて正のmarginが得られる場合だけ証明を保存する。

証明作成時の相対COMと両Axisを保持する。相対COM差のL1長に、`Half·(AxisA差L1+AxisB差L1)`の切上げを加えた移動上界がmargin未満の場合だけ、証明は有効。共通並進は相対COM差から消え、L1は平方根なしでL2を上から覆う。marginを使い切った場合、または候補列の`pairRevision`が変わった場合は失効し、再判定する。接触manifoldの再利用判定と分離証明は別の判定である。

この証明は幾何だけから再生成でき、warm Impulseを含まない。Save対象へ追加せず、Load後は証明のない状態から再構築する。終端のfresh侵入guardにはこの省略を適用しない。

## Soft StepとTick受理

各区間では重力を加え、接触を準備してwarm startし、位置bias付きの法線を2pass、摩擦を1pass解く。姿勢積分後に現在のarm・gap・responseを更新し、biasなしの法線relaxationを1pass、摩擦を1pass解く。二点支持は2×2の非負LCPを使い、不安定な行列は逐次処理へ戻る。交差responseを対称化する。

Soft Stepの角周波数は`ω=1024 rad/s`、臨界減衰。侵入gapを`g`、位置slopを`s`、区間dtを`h`とすると、biasは`-min(0,g+s)·ω/(2+hω)`、softの係数は`a=hω`、`m=a(2+a)/(1+a(2+a))`。離れた接触は`-g/h`の予測targetを用いる。固定演算の丸め・Impulse clampを含む実装を契約とし、この式だけから完全一致を導かない。

Tickを1〜32個の二進区間で過不足なく積分する。従来の無条件quarter-Tick分割はv4では使わないが、最も厳しい粒に合わせてWorld全体を細分化するsweep guardは維持する。作者keyframeをまたがず、区間前後で各粒の線速度・長軸端点の回転・近傍鍋速度・pose丸めの境界を検査する。従来の`SelectSubsteps`による入力sweep拒否も残す。

v4の区間motion上界は、長軸端点の回転速度`endpointAngular=ceil(|(ω_i×Axis_i)·Half|)`に、`Max(absoluteLinear, ceil(|v_i-startPose.LinearVelocity|) + 旧leverの回転上界)`を加える。`absoluteLinear`は線速度の切上げ長であり、床／粒同士へ残す。鍋の並進には作者keyframeの一定COM微分に対する相対線速度を使う。leverには従来と同じ、粒から鍋pivotまでの距離・Half・Radius・粒の区間drift・鍋の並進・丸め余裕を含める。移動する鍋の並進丸めに4raw、回転に従来の8raw/cmのpose余裕を残し、切上げ移動が`Radius/2-4raw`以下か確認する。

Impulse後にも検査し、不適合なら区間のVelocity／momentumを戻して幅を半分にする。最小区間でも不適合なら拒否し、位置・Axisを積分しない。この相対速度化は局所CCDや粒別の区間実行ではなく、全体分割が残る。

最終時刻の実Capsule／鍋／床の侵入をfreshに検査する。内部境界は`MaximumDepth-8`raw、公開上限0.25mmを維持する。残差がある場合はCOMだけの位置repairを最大32pass行い、1／2／4／8／16／32pass後にfresh残差を確認する。米間repairは既存SOR1.5とslop、鍋／床は既存COM補正を使う。通過できなければ拒否し、上限を緩めない。

公開位置・Axis・Velocity・momentum、Tick、tossStart、warm接触、前回受理statsはまとめて受理する。拒否時はこれらと`Save()`を保持する。scratch・hash世代・profiling情報は受理状態から分離する。候補pairは65,536、持続接触は32,768までで、容量超過も拒否する。壁時計の測定時間で物理予算や数値処理順を変えない。

## W04保存形式

W02／W03のレイアウトと100,000bytesの上限を維持する。W04は固定上限6MiB、header44bytes、各粒96bytes、各接触172bytes。1,000粒・32,768接触の最大実サイズは5,732,140bytes。`BinaryWriter`のlittle-endian整数と長さprefix付き`RICEW04`文字列を使用する。

| 順序 | 内容 | bytes |
| --- | --- | ---: |
| header | `RICEW04`／Count／Tick／tossStart／SolverMode／contactCount／前回区間dt raw | 44 |
| 粒 | Position／Axis／Velocity／world angular momentumの4vector | 96/粒 |
| 接触先頭 | A／B／FeatureのInt32 | 12 |
| 局所parameter | ParameterA／ParameterBのInt64 | 16 |
| 接触vector | Normal／AxisA／AxisB／PositionA／PositionB | 120 |
| warm Impulse | Normal／Tangent0／Tangent1のInt64 | 24 |

接触はA／B／Featureの昇順で重複なく保存する。count／clock／mode／総byte数、Bodyとfeature、parameterの±Half範囲、Position境界、Axis norm、法線norm、非負法線Impulseと摩擦合成上限を検証する。読込時の摩擦検証には固定丸めの4raw余裕を含める。非空接触の保存dtは16／32／64／128／256／512／1024raw、空接触はdt0を要求する。現在の区間実行は32〜1024rawを使用する。

`Load(bytes)`はW04のwarm状態を保持する。W04をLegacy／CachedContactsへ明示変換する場合も全接触を検証し、warm状態を捨てて粒とclockを保持する。W02／W03をPersistentContactsへ明示変換すると空のwarm状態から始まる。Scratch、空間索引、分離証明、hash世代、timings、statsは保存しない。

## 確認経路と残る限界

Probeの`--identity`は同入力の再実行、Load suffix、公開copy隔離、拒否状態保持、finite segment境界を確認する。v4では非空の正Impulseを持つ保存の再開、旧modeとの冷却変換、不正count／dt／順序／key／parameter／法線／Axis／Impulse／摩擦／長さの拒否も対象にする。性能計測はStepだけで、Save／replay／独立oracleを含めない。

`ManifoldRefreshes`は米間witness再生成、`ReusedManifolds`は米間manifold再利用、`WarmStartedContacts`は非zero法線warm startの適用回数、`PersistentContacts`は受理保存対象数を示す。区間を跨いだ回数と、最後の保存対象数を混同しない。

局所CCD／粒ごとの細分化、非競合Jobs、独立Island並列化、一般ECS／Rigid Worldへの統合はこのv4で実装しない。終端repairとfresh guardも残るため、持続接触の導入だけで大規模接触の費用削減や実時間64Hzを保証しない。NativeAOT、GPU込みhost、SDK、別CPU／他Target、長時間性能と正式出荷受入は今回の実装契約から認証しない。
