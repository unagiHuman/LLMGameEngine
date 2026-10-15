# 50 Hz Refined の段階的比較

2026-10-15、親 `e6cfffc`。終端補正の判定時点・係数・走査順と、鍋の全軌道証明を独立候補として比較した。[契約](../../spec/physics-rice-refined50-v1.md)と[集計](results.json)を参照する。**Toss中の追加判定＋係数1.0・従来走査順（gain100）を明示Refinedとして通常sourceへ反映した。** guard案は見送り。既定はCompatible、安定50Hzは未達。

## 公開境界

既存constructorとCLIの既定は `RiceAdaptiveSolverProfile.Compatible=0`。`Refined=1` は Adaptive／Sphere／50 Hz／TickAligned50 の組合せだけを明示選択する。固定20 msのhost時計、0.25 mmのproduction品質上限、独立oracle 0.2501 mm、補正上限32は維持する。新旧の数値軌道・仕事量は変わり得る。同じ版と入力におけるReplay／Loadの完全一致と、拒否Stepの旧公開状態保持を要求する。

```csharp
using Engine.Physics.Grains;

var world = new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive,
    RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.TickAligned50,
    RiceAdaptiveSolverProfile.Refined);
world.Step(toss: true); // hostは20 msごと。描画frameのdtは渡さない。
byte[] saved = world.Save();
var resumed = RiceGrainWorld.Load(saved);
```

Refinedは `RICEW12` にrate／motion／adaptive profileを記録する。body offsetは60、warm行は従来と同じ172 bytes。旧W02〜W11はCompatibleとして保存・再生し、旧byte列を維持する。W12のprofile 0／未知値、不正組合せ・長さ・warmを拒否する。Load／Lab Resetはprofileを保持し、明示CLI指定との不一致を拒否する。公開の暗黙profile変換APIは追加しない。

```powershell
pwsh -File eng/physics-rice-lab.ps1 -Solver adaptive -Shape sphere -AdaptiveProfile refined -AutoToss
pwsh -File eng/verify-physics-rice.ps1 -Solver adaptive -Shape sphere -AdaptiveProfile refined -Grains 1000
```

実行ファイルの指定は `--solver adaptive --shape sphere --adaptive-profile refined`。保存を読んでprofileを引き継ぐ場合は `--load <W12>` を使う。`--refined-fixtures` はAPI／W02〜W12／warm／拒否／自己再開、`--aligned50-fixtures` は既存の鍋運動契約を確認する。

## 測定条件と①②の結果

全Stepを直接計時し `CollectTimings=false`。各入力は半秒warm 25 Tick→同じ入力を再Load→測定25 Tick、相対Tick0でToss。独立processをABBA順に実行し、各窓50標本。共通の型付きconsumerと元のCoreを固定する。旧W11のbody／warm全値を保持し、私有harnessだけがprofile1のW12へ明示拡張した。同一初期推定の比較と、各版が生成する軌道の検査を分ける。

| 候補 | 比較親 | mean変化 first／second | fresh200 | 判断 |
|---|---|---:|---|---|
| `checks`：8pass後を2pass刻みで判定 | Compatible | +18.05%／+7.35% | **失敗** | 不採用 |
| `checks-toss`：追加判定をToss中だけに限定 | Compatible | +6.04%／−27.88% | 合格 | 次段の親 |
| `gain100`：球間補正係数1.0、Toss中だけ | checks-toss | −16.44%／−20.57% | 合格 | Refinedへ採用 |
| `gain125`：係数1.25 | checks-toss | +6.97%／+26.13% | 合格 | 見送り |
| `alternating`：passごとに走査反転 | gain100 | +22.99%／+10.24% | 合格 | 見送り |

`checks-fresh` は受理Tick2の時点で次のStepを `RICE_ANGULAR_SPEED` により拒否した。原本を保持し、成功したtargeted窓だけで採用しなかった。`checks-toss` は初期settlingの数値を維持する。補正係数・追加判定はRefinedかつToss中だけに効き、Compatibleの経路は従来通り。

`gain100-direct` はgain100と旧Compatibleを直接比較した別のABBA。各列は50標本、単位ms。

| 窓／版 | mean | median | p95 | max | 20 ms超過 |
|---|---:|---:|---:|---:|---:|
| first Compatible | 25.726 | 21.934 | 48.017 | 61.250 | 29/50 |
| first gain100 | 22.952 | 17.874 | 42.206 | 147.547 | 24/50 |
| second Compatible | 24.253 | 21.698 | 43.269 | 89.557 | 31/50 |
| second gain100 | 20.468 | 18.081 | 35.938 | 42.783 | 18/50 |

meanは **−10.78%／−15.61%**、事前指定peakのmeanは−11.33%／−24.96%。指定peakはfirst `[0,9,12,13]`、second `[3,9,10,12,13]`。first最大値は悪化し、新側も計42/100 Tickが20 msを超えた。50 Hzの安定処理完了とはしない。別stage間の率を掛け合わせず、この直接比較を①②の最終的な速度根拠とする。

`cpu-gain100-direct` は別consumerのThread CPU時計を使った別cohort。Thread CPU meanは25.106→19.455 ms／28.649→20.601 ms（−22.51%／−28.09%）。この標本や率を上のwall-clock標本へ合算しない。warm費・GC・割当・cgroup情報も `results.json` と各command原本に残す。

gain100のfresh200は全Tickで499,500球間＋鍋／床oracleを確認し、最大pair 0.248689 mm／bowl 0.226401 mm／floor 0 mm。自分のfreshから作った2秒／4秒seedの各試行も自己Replay25／Load13を通過した。各測定版の全Save・統計・公開workを同じ版内で照合し、旧Compatibleは既存保存列とも照合する。Labは数値checkと保存Loadを確認済みで、Windows可視操作・Vulkan GPU描画は未確認。

## ③ guard の観測と候補

`guard_trace.py` は最初のpost-impulse拒否だけを固定prefixとlong列で記録する。width growthは記録しない。ログはwarm／測定／Replay／Loadの重複を含むので、全値一致でunique化し、不完全な行は列数で捨てる。Console／文字列割当を含む時計を速度採否に使わない。同じ版のSave／全公開workとの一致を確認してから読む。

unique pair拒否はCompatible 6＋4、Refined 9＋1で、全20件が準備済みactive行。body別RNE積分の真の線分closestも全て `2*Radius−InternalDepth` 未満だった。Future準備閾値や数rawの余裕だけでは救えない。

鍋のunique拒否はCompatible 7＋5、Refined 4＋6。margin256raw、single-key、q各成分±16S／u±S/4で、全軌道closed OR openの整数Bernstein／深さ4証明をoffline評価すると各窓2件ずつ成立した。**全件が深さ0のclosedだけで成立**したため、実行候補はclosed quarticのBernstein全5係数≤0だけへ絞った。これは最初の拒否の救済数であり、trial全体が成功する件数ではない。

`guard_proof.py` は旧guardの全predicate後、最後のbowl false直前にだけRefinedの十分条件を追加する。単一key／domain外、証明不成立、追加算術のoverflowは元のfalseへ戻す。準備済み支持へのInternalDepth付与条件も元と同じ。InverseRotateの非直交な量子化metricを含む誤差は208raw未満、margin256rawで覆う。閉球power係数は2^78未満、共通scale12のBernsteinは2^84未満でInt128内。実行helperの追加heap配列は0、stackallocはInt128×5だけ。open／深さ4はoffline再検討用に保持する。

guard候補のfresh200と全Step品質・自己Replay／Load、独立Bernstein fixture137条件／直接幾何1,918評価／fallback26／実trace4は合格。実測Physics DLLはfocusedとruntimeで同一だった。一方、ABBA全Step meanは24.599→21.205ms／23.435→30.317ms（−13.80%／+29.36%）、指定peakは−2.92%／+9.15%。secondのcandidate-b process全体ではcgroup throttle 51.252msも記録しており、この全差をproof算術の費用とは解釈しない。各入力25Tickのretryは13→13／7→7、substeps40→40／33→33。全50行のSave bytes・全公開workも親と厳密一致し、今回の実Stepで不要分割を削減できなかったため見送った。個別proof成立をtrial全体の救済と扱わない。

通常の数値変更はgain100の2ファイルだけ。公開API／CLI／fixtureを含む凍結237入力のうち236入力が通常sourceと全byte一致し、除外はprivate consumerのseed作成入口だけ。final-normal-source-manifestに採用製品hashと照合対象を記録した。一次direct／CPU別cohortのcgroup throttle増分は0。全cohortでは上記guardとchecks-toss base-a-secondの34.306msがあり、標本から除外していない。

## snapshot・patch・再現手順

私有source／productは `/workspace/.cache/llmge-rice-refined50-20261015/<stage>/`、raw原本は `artifacts/physics-rice-refined50-cloud-20261015/`。各 `*-source-manifest.json`、`*-runtime-product-manifest.json`、`*-as-built-product-manifest.json` にhashを保存する。consumerのpin前製品と実行した製品を区別する。SDK・cache・DLL・rawをpushせず、このREADME・変換器・集計・仕様を引き継ぐ。

親子関係は `api → checks-toss → gain100 → alternating`、`api → checks`、`checks-toss → gain125`、`gain100 → guard-proof`。[全patch](patches)と変換器が各差分を再現し、`guard_proof.py` は数値patchとfixture patchを分ける。`api` は今回の公開API追加後・候補数値追加前の凍結snapshot。`manage.py prepare api` は通常sourceの私有copyを作り、採用済みgain100数値があれば同梱patchを逆適用してAPI-onlyへ戻してからconsumerのseed入口を追加する。最終通常sourceからこの復元を実行し、元apiの237入力すべてのhash一致を確認した。通常sourceへ数値変換を重ねない。

以下は保存したapi状態からの手順。既存のstage／rawは上書きしない。別再現では新しい `RICE_REFINED50_ROOT`／`RICE_REFINED50_RAW` を設定し、元api snapshot・元W11入力・固定Core／consumer製品をhashで照合して用意する。Buildとengineは直列に実行する。

```bash
python3 prototypes/physics-rice-refined50/manage.py prepare api
python3 prototypes/physics-rice-refined50/manage.py build api focused
python3 prototypes/physics-rice-refined50/manage.py prepare checks api checks
python3 prototypes/physics-rice-refined50/manage.py build checks runtime
python3 prototypes/physics-rice-refined50/manage.py inputs targeted

python3 prototypes/physics-rice-refined50/manage.py prepare checks-toss api checks-toss
python3 prototypes/physics-rice-refined50/manage.py build checks-toss runtime
python3 prototypes/physics-rice-refined50/run.py fresh checks-toss
python3 prototypes/physics-rice-refined50/run.py measure checks-toss compatible

python3 prototypes/physics-rice-refined50/manage.py prepare gain100 checks-toss gain100
python3 prototypes/physics-rice-refined50/manage.py build gain100 runtime
python3 prototypes/physics-rice-refined50/run.py fresh gain100
python3 prototypes/physics-rice-refined50/run.py measure gain100 checks-toss
python3 prototypes/physics-rice-refined50/run.py own-seeds gain100
python3 prototypes/physics-rice-refined50/manage.py alias gain100-direct gain100
python3 prototypes/physics-rice-refined50/run.py measure gain100-direct compatible

python3 prototypes/physics-rice-refined50/manage.py verify gain100 api
python3 prototypes/physics-rice-refined50/run.py focused gain100-verify --refined-fixtures
python3 prototypes/physics-rice-refined50/run.py focused gain100-verify --aligned50-fixtures
python3 prototypes/physics-rice-refined50/run.py probe-smoke gain100-verify
python3 prototypes/physics-rice-refined50/manage.py build gain100 lab
python3 prototypes/physics-rice-refined50/run.py lab-smoke gain100
```

比較枝は `prepare gain125 checks-toss gain125`、`prepare alternating gain100 alternating` の後にそれぞれ `build <name> runtime`／`run.py fresh <name>`／`run.py measure <name> <parent>`。失敗原本の再現は `run.py fresh checks` で、非0終了が期待結果。CPU別診断は次の既存CPU consumerを使う。

```bash
python3 prototypes/physics-rice-refined50/manage.py cpu cpu-gain100-direct
python3 prototypes/physics-rice-refined50/run.py cpu gain100-direct compatible
```

guardの独立変換とfocused入口は次の通り。traceとproofは別copyへ適用する。

```bash
python3 prototypes/physics-rice-refined50/manage.py prepare guard-trace gain100 trace
python3 prototypes/physics-rice-refined50/manage.py build guard-trace runtime
python3 prototypes/physics-rice-refined50/run.py trace guard-trace gain100

python3 prototypes/physics-rice-refined50/manage.py prepare guard-proof gain100 guard-proof
python3 prototypes/physics-rice-refined50/manage.py build guard-proof runtime
python3 prototypes/physics-rice-refined50/manage.py build guard-proof focused
python3 prototypes/physics-rice-refined50/run.py focused guard-proof --refined-fixtures
python3 prototypes/physics-rice-refined50/run.py fresh guard-proof
python3 prototypes/physics-rice-refined50/run.py measure guard-proof gain100
```

変換器を直接使う場合は `guard_proof.py PRIVATE_SOURCE --patch NUMERIC.patch --manifest CONTRACT.json --fixtures --fixture-patch FOCUSED.patch`。`--dry-run` でsourceを変えずpatch／manifestを作れる。BigIntegerの直接幾何5点→Newton補間による独立係数oracle、境界・極値・fallback、実ログ4入力、旧Compatible無影響と既存late拒否を `--refined-fixtures` で確認する。

`python3 prototypes/physics-rice-refined50/audit.py` は原本の全Save hash・品質・比較ペアを読取りで再確認し、初期cohortの数値差記録を原本から補う。`report.py` は集計のみ。新CLI4Tick／W12暗黙Load1Tick／明示Compatible不一致拒否、Lab4Tick／Load1Tickを確認した。初稿smoke harnessの不一致拒否はexit1を期待したが、Linux CoreCLRの未捕捉ArgumentExceptionはSIGABRT（−6）だった。例外名・出力未作成を原本で確認し、期待値を修正した。engineの正常経路や数値を修正したものではない。
