# 50Hz基準の鍋動作と境界分割の削減（2026-10-15 JST）

**鍋動作を50Hzの整数Tickへ揃え、境界由来の余分な分割を削減した。実Substepsは2.52→1.60／1.36回/Tick（36.51%／46.03%減）。ただし全体の処理時間改善は確認できていない。** ユーザー指定の50Hz動作変更として採用し、高速化成功とは扱わない。新規50Hzは新動作、旧W10／64Hzは従来動作を保持する。[契約](../spec/physics-rice-aligned50-v1.md)／[再現と集計](../prototypes/physics-rice-aligned50/README.md)／[CPU入口](../tests/Engine.Physics.RiceFixedStep.Probe/README.md)。親`546f1a94df422910b8f91eaa89a47ec120762f5d`。

## 鍋の50Hz動作

Toss全長は25Tick＝0.5秒、位置／tiltの9制御点を維持し、時刻を`RNE(25*i/8)`＝`[0,3,6,9,12,16,19,22,25]`Tickへ再配置した。旧3.125Tick均等配置から最大10msずれる。3Tick区間の物理速度は約4.17%増、4Tick区間は21.875%減になるため、位置補間・線速度・角速度を実durationから計算し直した。guardも同じ区間のceil角速度・曲率上限を使う。動作境界の片側だけ旧係数32を使う過小評価は避けている。

旧動作ではkeyframe clipとdyadic幅選択だけで25Tickあたり最低42区間になった。新動作の境界は全てTick端へ揃うため、この境界由来の下限は25区間。運動guard／CCDによる再分割、dyadic幅とhalve、warm dt許可集合、絶対境界RNE差分による50Tick＝1秒は維持した。新しいTick配列は共有9int（36byte payload）、新規Tick割当は追加していない。

公開`RiceBowlMotionProfile.Continuous`／`TickAligned50`と5引数constructor、`BowlMotionProfile`を追加。4引数の新規50Hz生成はTickAligned50既定、64HzはContinuousのみ。Lab／通常Probeは新規Aligned、`-BowlMotion continuous`／`--bowl-motion continuous`で旧50Hz動作を明示できる。LoadとResetは保存／現在profileを保持し、矛盾する明示profileは拒否する。

新`RICEW11`は56byte prefixへrate50とprofile1を保存。旧W10はContinuousとして元の数式・52byte prefixとwarmを保持し、旧W02〜W09の64Hzも数値・保存を維持する。W11のrate／profile／solver／shape／warm／長さは割当前に検査し、Load後の鍋poseも保存profileから復元する。一般World・他grain solverの50Hzには広げていない。

## 一次比較：分割削減と処理時間

同じtyped consumer sourceの二製品（旧Continuous／新Aligned）、同50Hz・独立process OFF→ON→ON→OFF。各自freshの2秒／4秒入力から半秒warm25→元保存再Load→半秒測定25、相対0でToss、`CollectTimings=false`の直接Step外時計。各窓2process×25標本。first入力はヘッダ／profile以外の全Count・Tick・toss・rate・solver／shape・warm・粒状態が一致し、secondは一度目のToss後の異軌跡。異profile間のSave／仕事量一致は要求していない。

| 旧→新、ms／Tick | first | second |
| --- | ---: | ---: |
| mean | 22.641843→27.210001 | 26.979799→26.202917 |
| median | 19.681550→24.067377 | 22.464576→22.897973 |
| p95 | 45.322350→57.743337 | 56.017371→48.993318 |
| max | 54.225344→78.695683 | 101.818641→114.903836 |
| 20ms超過 | 23→32/50 | 29→30/50 |

| 実仕事量、平均／Tick、旧→新 | first | second |
| --- | ---: | ---: |
| Substeps | 2.52→1.60 | 2.52→1.36 |
| BodyIntegrations | 2520→1600 | 2520→1360 |
| VelocitySolves | 35522.20→28005.48 | 36057.84→24612.80 |
| SupportRowChecks | 52897.36→50958.88 | 51589.16→48956.76 |
| SupportSolves | 9446.20→10173.52 | 9459.16→10462.12 |
| PositionIterations（最終投影） | 0.56→1.92 | 1.76→2.64 |

新は62/100Tickが20ms超過、旧は52/100。前工程の34/100とは別cohortなので差を直接比較しない。分割・速度拘束の量は減ったが、最終投影と支持solveが増えた。最終投影の1passは全候補pairの投影と全粒の鍋処理、所定passで残留侵入検査を行う実仕事である。`PositionRepairs`字段はこの比較では全0であり、`PositionIterations`と混同しない。

## 別のthread CPU診断

不安定な壁時計の原因を待機だけに帰さず、同じ数値DLLを再利用してLinux x64 `CLOCK_THREAD_CPUTIME_ID`を追加した別consumerを一度だけBuild。旧／新は同一consumer binaryで、Core／Physics DLLは元製品と同SHA。時計はStepの壁時計窓を囲み、近傍の時計費を含み、実行待ちや他thread CPUは含まない。warm CPUは未測定で0。診断8reportは一次時間へ混ぜない。

| 呼出thread CPU、旧→新、ms／Tick | first | second |
| --- | ---: | ---: |
| mean | 20.230840→18.984941 | 19.899923→21.111601 |
| p95 | 34.289645→37.762596 | 33.544460→46.286875 |

CPU平均も一方改善・一方悪化。同診断の壁時計meanは20.228358→19.004865／19.896734→21.106826msとCPUへ近く、少なくともこの8窓の結果を待機だけでは説明できない。CPU20ms超過も35→37/100。各要因の排他的CPU時間・周波数／cache影響は特定していない。新profileの追加演算は鍋pose／guard単位の区間検索・除算であり、粒／接触行ごとの新ループはない。50Hzの非dyadic算術fallbackは今回不変。

## 半Tick上限の追加案：見送り

最終投影増加への対処として、AlignedのToss中だけ幅上限をS/2（名目0.01秒）にする1箇所の試作をprivate snapshotへ作った。鍋の制御点・時刻・速度、guard／品質・warm・保存は維持し、通常sourceへは残していない。新軌道になるため自己再開を検証した。境界clipだけの下限25と、このselector上限での下限50は別の値である。

別ABBAでmean23.133471→30.659561／34.830013→23.451607ms、20ms超過21→35/50／37→22/50。Substepsは1.60→2.44／1.36→2.48、PositionIterationsは1.92→1.52／2.64→2.08。投影は減ったが追加区間の費用が増え、両窓で安定利益がなく見送り。別cohortの絶対時間や率を一次比較へ混ぜない。再現[cap.patch](../prototypes/physics-rice-aligned50/cap.patch)と全原本を保持する。

## 正しさ・保存・実行範囲

- 新focusedは独立BigInteger pose／速度／角速度1,621、guard／曲率3,232、codec46、境界下限42→25、Replay28、終了・再Toss2、実late拒否保持1が合格。旧Continuousの時計15,106／pose1,607／codec16／Replay28／拒否1も再確認した。拒否は2Tick受理後、新経路でcandidateが境界を超えて`RICE_POSITION`となり、Save・全粒・Bowl・統計・timing・公開work・診断を保持した。
- 新Alignedとcapをfresh1,000粒各4秒＝200Tick進め、全Tickの独立499,500球間＋鍋／床oracleが0.2501mm以内、escape0。採用Aligned最大は球間0.248689mm／鍋0.241775mm／床0。capは別候補として確認。firstの新旧差はヘッダとprofileのみ、capとAlignedのfirstは全byte一致。
- Lab新規Aligned／明示Continuous／W11読込／旧W10読込／明示profile不一致拒否、通常Probeの両profile matched各4Tick Replay／Loadを確認。capのfocusedとLabも合格した。
- 一次8＋旧W10／64互換4＋CPU8＋cap8、計28report／1,428 warm・measured行／56gzipを直接照合。各自Replay25（64は32）／中間Load13（64は16）、同profile・同製品の反復、旧原本との全Save bytes／29統計・公開work42／17／7が一致し、独立レビューも合格。全測定GC0、全対象processのcgroup throttling増分0。

SDK10.0.401／.NET10.0.12、Debian13 managed CPU、Xeon8573C／AVX2・cgroup4CPU。Build／engineは直列。通常228 C#／8設定、236入力は計測済みuncapped candidateと全byte一致。runtime／focused／Labの3Buildは警告0・error0でPhysics DLLも同一SHA。CPU consumerとcap runtimeも警告0・error0。cap focused／Labは変更していないconsumerを再利用した。途中のexec接続切断後もBuildは継続しており、完了log／manifestを確認してからengineを実行した。

原本はignored `artifacts/physics-rice-aligned50-cloud-20261015/`、private source／製品は`/workspace/.cache/llmge-rice-aligned50-20261015/`。[集計JSON](../prototypes/physics-rice-aligned50/results.json)に全cohort・source／製品hashを保持する。SDK／cache／DLL／測定原本はpushしない。Actionsはskip。

依頼された50Hz基準の鍋動作と境界分割削減は完了。処理負荷の合格・安定50Hzは未達で、次の対象は新動作で増えた最終投影と支持solveの費用を分けて計測して選ぶ。侵入0.25mm・repair32を緩めていない。Windows可視描画／GPU／NativeAOT／他CPU・ISA／一般World／他solver50Hz／長期安定性は未確認。
