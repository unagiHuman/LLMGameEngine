# 50Hzの探索木・算術・接触準備・行配置の試行（2026-10-15 JST）

**指定された3群を5案と探索木の修正版に分けて実装・計測した。保存・数値・品質の同値性は確認できたが、全Stepの安定した改善を示す案がなく、今回は通常採用0件。** 通常228C#／8設定は基準`f73f9fc`（数値`7d70d09`）から不変。未採用試作と全結果を保持する。[契約](../spec/physics-rice-aligned50-candidates-v1.md)／[再現・patch](../prototypes/physics-rice-aligned50-candidates/README.md)／[全集計](../prototypes/physics-rice-aligned50-candidates/results.json)。

## 個別比較の結果

全てSphereAdaptive／1,000粒／fixed50Hz／TickAligned50。元W11 first／second入力を共通使用し、半秒warm25→元保存再Load→測定25、相対0Toss。各候補は独立processのbase→candidate→candidate→base、各窓50標本。全製品のtyped consumer・Core・設定binaryを元製品へ固定し、実装したPhysics DLLだけを変えた。CollectTimings=false、直接Step外時計。異cohort間の絶対値や率は合算しない。

| 独立候補・mean ms/Tick（base→候補、変化率） | first | second | 採否 |
| --- | ---: | ---: | --- |
| 木query stackless | 18.343051→20.071547（+9.42%） | 20.002567→21.260387（+6.29%） | 見送り |
| 木query v2・終端fieldをlocal化 | 27.157571→23.839717（−12.22%） | 25.011320→41.101760（+64.33%） | 見送り |
| 非dyadic支持cutoff | 24.588139→18.903041（−23.12%） | 26.154999→35.414638（+35.40%） | 見送り |
| positive-gap定数除算 | 19.151150→19.208509（+0.30%） | 20.966863→20.171846（−3.79%） | 見送り |
| Current早期warm | 18.775769→18.172124（−3.21%） | 20.218681→20.189648（−0.14%） | 見送り |
| normal hot64B／cold分離 | 20.155838→19.170464（−4.89%） | 21.180788→21.713878（+2.52%） | 見送り |

木v1は両窓でmean・median・p95・超過数が悪化。v2はappendで変化しないtreeCountを入口のlocalへ移す追加版だが、符号反転と大きな変動が残った。v2の大差をfield読取の費用へ因果帰属しない。cutoffの改善したfirst側にも、base-a-first processでcgroup1period／62,931usのthrottlingがあり、Step時計内で発生したかは原本から分からない。全体の変動を無視して採用しない。

earlyは両meanだけ見ると改善だが、secondの差は約0.03ms、median・p95・max・超過数は悪化。p95はfirst33.827→35.934／second41.470→43.364ms、20ms超過は18→15/50／17→19/50。layoutもsecondのmedian・p95が悪化し、p95は47.272→54.582ms。小差のgap／early／layoutは、一度だけ別thread CPU診断を追加する契約を固定してから確認した。

## 別のthread CPU診断

以前のLinux x64 thread CPU consumer binaryを再利用し、各実測Physics／Core DLLをそのままpin。新Buildせず、3候補ごとに同じ独立ABBAを一度ずつ実行した。warm CPUは未採取なので0を集計しない。一次と混ぜない。

| 呼出thread CPU mean ms/Tick（base→候補、変化率） | first | second |
| --- | ---: | ---: |
| positive-gap定数除算 | 19.029370→19.140033（+0.58%） | 21.953129→20.998047（−4.35%） |
| Current早期warm | 18.131382→19.299030（+6.44%） | 20.728177→20.067253（−3.19%） |
| normal64B／cold | 17.956829→17.996868（+0.22%） | 19.985919→20.651542（+3.33%） |

CPUも両窓の安定利益を示さなかった。候補が速く見えるcohortだけへ結果を置き換えない。同じ公開仕事量とSaveでもprocess間の時間変動が残るため、今回の率を一般的な回帰率や他環境の上限として扱わない。

## どこを変え、何を確認したか

### 探索木

Buildの子bounds合成が終わった時点で既存Left欄へexclusive subtree終端を保存。queryはhitでindex++、missで終端jumpとし、旧左優先DFS・訪問counter・append順・容量拒否prefixを保持した。追加配列0で、比較中は元stack配列も残した。v2はquery全体で不変のtreeCountを一度localへ読むだけの追加差分。

専用fixtureはCount1/2/3/17/64/1000、3分布、refit有無、容量0/1/7/32768の144条件。全Bodyが各1leafであること、dense容量7で実7件prefixと拒否が起きることも検査。baseと両版で、成否・node／leaf訪問数・pair順・refit後queryを含むtrace hashが全件一致した。

### 50Hz算術

- cutoff：既存dyadic路を残し、0<D<=65536の非dyadicでsigned ceilのRNE閾値を前計算。既存speed／gap安全域、前計算overflow時の旧式fallback、元predicateの短絡・checked例外順を保持。公開DivisorReusesは旧dyadic共有だけを数える。追加配列0。
- gap：50Hzの14D `[20,21,40,41,81,82,163,164,327,328,655,656,1310,1311]` と正gap安全域だけ、定数quotient＋正確なremainder・RNEへ置換。未知D・極値・負値・zero等は元式へ戻す。近似逆数は使わず、追加配列0。

共通BigInteger fixtureでcutoff9,924条件（half tie71・元overflow338）、gap57,732条件（overflow186・zero除算18）が合格。cutoff新非dyadic高速路7,490件、gap helper成功57,380件で新経路の到達も確認。初回の重い積約2万回に対しdirty準備約1万／8千回だったため、除算前計算の償却が小さいという前回の懸念を採否へ残す。全体時間から局所演算だけの費用を分離した測定ではなく、悪化の全てを除算へ帰属しない。

### 早期warm

axisNear・!currentContact・既知slotに限り、両速度6成分が `[-2^25,2^25)` raw、dtが `[0,S]` の非overflow域でwarm driftを先に判定。従来Futureのchecked減算・Q16積・Manhattan・endpoint・projection・平方和が拒否しないことを保証し、範囲外／不明slotは元順を維持した。新配列0。

22fixtureでwarm成功／失敗、不明slot、axisNear外／既接触、X/Y/Z域端点、dt端点、overflowの返り値・private prefix traceが基準と一致。元late拒否fixtureの公開状態保持も合格した。新predicate実行後の拒否到達を全ケースで個別counter確認したという主張はしない。

実機会はprivate long3項＝24byte・配列0の別観測版で数え、元earlyとの全Save・公開workを照合した。全成功行のwhole-Tick Retry0を確認し、counter reset範囲を満たす。

| 平均回数/Tick | first | second |
| --- | ---: | ---: |
| guard対象（eligible） | 256.92 | 216.96 |
| 非overflow域（safe） | 256.92 | 216.96 |
| 早期warm成功・予測省略 | 68.48 | 43.64 |
| warm不成立で後段も判定 | 188.44 | 173.32 |

実際に省ける予測は限定的で、guardと不成立時の重複drift判定も増える。これら各命令の排他的時間は未計測。観測版の外時計を高速化利益へ使わない。

### normal配置

normalからWallVelocity24Bを外してhot行を88→64Bへ変更し、同じslotのGrainVector[32768]へ移した。hot payload786,432B減・cold同量増で、総payloadは減らずarray headerが1個増える。row reset時のcold default、元のoutを直接cold[index]へ渡す部分更新・例外順も保持した。

元8fixtureのwall入力・oracle読取・field比較・row.Equalsにcold値を補い、88B期待2箇所だけ64へ変更。adaptive／preparation／support-union suiteが合格。支持full-scan参照16graph／96call、normal／摩擦apply227、filter137（eligible76）、幾何58case・overflow4・鍋11case、late atomic保持などを従来oracleで確認した。cross-layoutの唯一の公開診断差はNormalRowBytes88→64であり、自己Replay／Loadでは64を含む全項を一致させた。

この配置で利益が確認できなかったため、今回はこれを前提とする追加SIMDへ進めていない。static gridの既存AVX2は全製品で維持した。

## 検証・失敗原本・現在地

一次48＋別CPU24＋counter観測2＝74report／3,700 warm・measured行／148 gzip列、86比較で全Save bytes・SHA・29統計・公開42/17/7が一致（layoutのサイズ診断だけ意図的差）。各自Replay25／中間Load13、全行の499,500 pair＋鍋／床oracleが合格。最大侵入は球間0.246049mm／鍋0.230566mm／床0、escape0。全測定GC0、cgroupは前述の1processだけthrottlingがあり、他は増分0。一次のwarm／p95／max／割当、別CPU集計、manifestは集計JSONに保持し、全runの詳細はraw reportに保持する。

focusedはbaseと6数値版の7製品で共通166case hash一致と、元aligned pose／guard／codec／Replay／late拒否を確認。layoutは追加3suiteも合格。consumerは共通compiled版を再利用し、layoutだけfixture adapter版を別Buildした。全focusedが実測Physics DLLそのものを使うこともhash照合した。

初稿のroot focused helperは、未知element型のActivator／GetType field access／Marshal.SizeOf(Type)に対するAOT analyzer5errorでBuild失敗。独立レビューでdirect tree fixtureの順序配列未seedも発見した。v1は実行せず、元source・log・manifestと`focused-v1.patch`を保持。v2は型注釈付きの明示record type、元default boxed行、公開GeometryWorkのsizeを使い、順序seed・全葉・容量拒否を追加した。PhysicsのAOT解析は有効のまま、全成功Buildは警告0・error0。fixtureだけの修正なので数値候補の一次比較をやり直していない。

独立レビューで全source／製品pin・全gzip比較・scope・算術／木／cold配列の同値条件を確認。採用候補がないため併用版や通常sourceへのコピーは行わず、保存形式・品質0.25mm・repair32・分割・反復は緩めていない。安定50Hzは未達のまま。

原本はignored `artifacts/physics-rice-aligned50-candidates-cloud-20261015/`、私有source／製品は`/workspace/.cache/llmge-rice-aligned50-candidates-20261015/`。SDK10.0.401／.NET10.0.12／Debian13 managed Linux／AVX2・4CPU、Build／engineは直列。SDK／DLL／package／測定原本はpushしない。Windows可視／GPU／NativeAOT／他CPU・ISA／長期性能は未検証。今回の結果はこの具体的実装群の採否であり、他方式の改善余地の不存在を証明するものではない。
