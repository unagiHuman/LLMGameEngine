# 米の接触Solver v3

2026-10-10。専用米prototypeの明示`CachedContacts`を定義する。数値契約は`physics-rice-cached-contacts-q16-v3-experimental`。一般Rigid Worldへの統合・64Hz性能の完成は含めない。[進捗と実測](../plans/physics-rice-contact-progress.md)を参照する。

## 選択と保存

```csharp
var legacy = new RiceGrainWorld(1000);
var cached = new RiceGrainWorld(1000, RiceSolverMode.CachedContacts);
var restored = RiceGrainWorld.Load(bytes); // 保存modeを維持
var converted = RiceGrainWorld.Load(bytes, RiceSolverMode.CachedContacts);
```

旧`ctor(int count=1000)`は`Legacy`を維持する。公開`ContractId`は従来v2、`CachedContactsContractId`はv3を示し、実行中の契約は`SolverMode`／`SimulationContract`で確認する。旧Statisticsの9引数constructor／Deconstructも維持する。v3は同mode・状態・入力での決定性を要求し、Legacyとの軌道のbit一致を要求しない。

`RICEW02`はLegacy、`RICEW03`は保存されたCachedContactsとして読み込む。明示mode付きLoadは変換であり、その後の軌道は変わり得る。保存内容はCount／Tick／tossStart、Position／Axis／Velocity／world angular momentum。W02 header28bytes、W03 header32bytes、各粒96bytes。1,000粒のW03は96,032bytes、読込上限100,000bytes。

幾何・慣性・摩擦・重力は既存米契約を維持する。内部Q16.16のnearest-even固定演算を使い、公開姿勢・侵入量はQ32.32へ変換する。1unit=1cm、上限1,000粒。float描画・独立oracleから物理authorityへ値を戻さない。

## Tickと受理

- 物理dtは常に1/64秒。4〜32個の二進分割区間で、そのTickを過不足なく積分する。
- 鍋のkeyframe境界をまたがず、実端点の移動と各粒近傍の鍋速度を切上げ境界で制限する。Impulse後も確認し、不適合ならそのmicrostepのVelocity／momentumだけを戻して区間を半分にする。位置・Axisは受理まで積分しない。最小区間でも不適合なら拒否する。
- Tick全体の再試行は行わない。`RetryCount=0`、局所再試行は`SegmentRetries`へ記録する。壁時計・前Tickのstatsを物理予算の入力にしない。
- freshな実Capsule／鍋／床の侵入検査で受理する。内部境界は`MaximumDepth-8`raw、最終上限0.25mmを維持する。速度・角速度・Axis・sweep・容量の境界も維持する。
- 拒否時は公開状態、Tick、tossStart、Save、前回の受理statsを保持する。調査用例外Dataと私有scratchは受理状態ではない。

## 採用した接触処理

各microstepで法線を4pass、摩擦を最終passだけ解く。法線responseと摩擦軸は必要時に準備し、法線・T0・T1を独立連続配列へ保持する。Impulseはそのmicrostep内だけ蓄積し、跨Tickのwarm startは行わない。

同じ粒の鍋／床2端点は2×2非負LCPで解く。ほぼ平行・反平行な米同士は、長軸の重なり両端にある有効な2segment witnessを使い、両Bodyを含む2×2法線拘束へまとめる。短い重なり・非平行・重複witnessは従来1点、行列が不安定な場合は逐次処理へ戻る。ブロック後の摩擦で法線を再度解かない。

候補pair上限65,536、米間velocity row上限131,072、鍋／床は最大4row/粒。pair順・row順を固定し、容量超過は拒否する。Axis normと現在pairの固定演算kernelを再利用し、厳密な端点分岐条件を満たす場合だけclosest再計算を省く。幾何の再利用はAxis完全一致・全COM変位が共通の場合に限る。

位置補正はCOMだけを動かす。米間補正はSOR1.5、slopは侵入上限の1/4。必要な最終反復を2→4→8→…→128へ延長し、実幾何の残差で終了する。物理damping追加・Axis凍結・品質上限緩和は採用しない。

## 計測と認証範囲

Probeの`--solver legacy|cached`は既定cached、`--load`は明示mode変換、`--warmup 0..256`は未計測Tick。toss入力は絶対Tick128／256、性能区間も絶対Tickで分類する。`--profile`は主計測Worldだけに有効で、accepted Tickの時間・計算量と、拒否時の例外Dataを記録する。

Step計測には接触・積分・終端guardを含め、Save／replay／oracleは含めない。最終確認は限定CoreCLRの1,000粒384Tick、初期16Tick再実行、Tick128から32Tick Load suffix、無効入力・遅い拒否・接触境界fixture。NativeAOT、GPU込みhost、一般ECS、長期性能はこの結果から認証しない。

初回Legacy測定は別試行と約3秒間重複したため、性能baselineから除外する。最終比較は逐次実行の新しい32Tick原本を用いる。受理済みv2の別製品測定との比率も同一製品比較とは扱わない。最終同一製品・同じW02 Tick128からの32Tick比較は平均17.07%減であり、384Tick全区間の純粋なアルゴリズム改善率には拡張しない。
