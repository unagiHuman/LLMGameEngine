# 50Hzの補正収束・区間再試行ピーク（2026-10-15 JST）

**補正の山と再試行時の拒否条件を確認し、同値な3案を実装・比較した。今回は通常採用0件。** 不変pairの再利用は別CPU診断で両入力約3〜4%短縮したが、通常時間と指定ピークの利益が揃わなかった。通常228C#／8設定は`340197c`（数値`7d70d09`）から不変。[契約](../spec/physics-rice-peak50-v1.md)／[再現・patch](../prototypes/physics-rice-peak50/README.md)／[全集計](../prototypes/physics-rice-peak50/results.json)。

## 補正は何回で収束していたか

元の判定点は1・2・4・8・16・32pass。追加のContactResidual呼出しは候補列・revision・testsを変えるため使わず、純読取の全499,500球間＋鍋／床の整数残差を各passで記録した。元typed consumerを使い、観測版の全Save／公開workを元通常製品と直接照合した。観測の時間は通常性能へ混ぜない。

| 入力／相対Tick | 8passの球間残差raw | 初めてInternalDepth=1630raw以下となるpass | 16pass残差raw | 16passで位置が動いたBody数 |
| --- | ---: | ---: | ---: | ---: |
| first／12 | 1905 | 11 | 1148 | 890 |
| first／13 | 1688 | 9 | 989 | 812 |
| second／12 | 2093 | 10 | 903 | 872 |
| second／13 | 1814 | 11 | 1257 | 830 |

品質判定の間隔によって5〜7pass進む例はあるが、残りpassも位置を変える。単純に9〜11passで終了する案はSave非同値であり、今回は通常最適化に含めない。途中残差も単調ではない。first相対12は0→1→2passで2136→2485→3050rawへ一度増えてから収束するため、単調減少を仮定した外挿も使えない。補正終盤でも約8〜9割のBodyが動いており、疎な更新だけで大幅削減できる条件ではなかった。

これは正常で有界な元W11二入力の観測。全pairを追加評価する私有oracleは、極端なsynthetic入力で元broadphaseが回避したchecked overflowを生み得るので、一般入力の例外互換observerと称さない。private long118個＝944B、新配列0。

## 区間再試行はどこで発生するか

各25測定Tickで失敗trialはfirst13回（0.52/Tick）、second9回（0.36/Tick）。全てpost-impulseのmotion guardで、coverage失敗・追加更新上限は0、whole-Tick RetryCountも0だった。別counter版で最初に拒否する条件を分けた。

| 最初の拒否条件／25Tick | first | second |
| --- | ---: | ---: |
| 粒同士 | 6 | 4 |
| 鍋 | 7 | 5 |
| 床 | 0 | 0 |
| 別の幅成長提案の拒否・粒同士 | 4 | 0 |

幅成長拒否は区間trialのrollbackではなく、上表のpost-impulse22回へ足さない。先頭8event/Tickの固定long記録でtruncated0。guard版はprivate long72個＝576B＋bool1、新配列0、速度証拠に用いない。

同じfirst相対0、同じ粒62／212でも、最初の全幅では相対移動L1が5579raw、半幅の再solve後は5769rawだった。幅を半減してもratio・response・重力・衝突応答が変わり、前trialの支持解をそのまま流用したり、移動量を単純比例で予測したりできない。これらはguard量であり実侵入量ではない。pairの記録L1には元gateの+8 allowanceを含めていない。

失敗trialも完全な捨て計算ではない。新contact slot・候補union・pair証明等の一部は残り、Restoreは既存warmを戻して新slotのwarmを0にする。粗幅を先に飛ばせば元Saveのまま全失敗費を省ける、という結論にはならない。観測したのは最初に拒否した保守的guardであり、実衝突／侵入原因の確定でもない。

最初の計時ON観測では、guard合否までの失敗trial平均は4.411／4.610ms/Tick、その内訳は準備3.414／3.660ms、速度0.992／0.946msだった。acceptedは区間guard合格を表し、whole-Step commitではない。このscopeにrollback・本積分・Relaxは含まれず、観測形状も異なるため、通常性能の削減可能時間とは扱わない。

## 同値な試作と一次比較

全て同じSphereAdaptive／1,000粒／fixed50Hz／TickAligned50と元W11二入力。半秒warm25→元保存Load→測定25、相対0Toss。各案で独立processのbase→candidate→candidate→base、各入力50標本。元typed consumer／Core／設定binaryをpinし、Physics DLLだけを変えた。CollectTimings=false、直接Step外時計。

| 個別案・全Step mean ms/Tick（base→候補） | first | second | 指定ピークのmean変化 first／second |
| --- | ---: | ---: | ---: |
| 不変pairのno-op判定再利用 | 19.118636→19.327508（+1.09%） | 21.716272→20.647133（−4.92%） | +0.63%／+8.07% |
| Adaptiveの二重rollback削除 | 19.082317→18.771770（−1.63%） | 20.810804→20.342208（−2.25%） | −8.76%／+0.37% |
| Sphere残差の同一鍋端点2→1評価 | 18.931241→18.007024（−4.88%） | 19.749215→19.866509（+0.59%） | −13.66%／+4.67% |

指定ピークは直前の基準観測から先に固定したfirst `[0,9,12,13]`、second `[3,9,10,12,13]`。各案・入力でそれぞれ8／10標本。新結果から速いTickを選んでいない。別cohortの絶対値・率は合算しない。

- **repair**：既存positionDirty／nextPositionDirtyを補正loop内へ閉じて使用し、Sphereで未使用のpairKernels.EndpointSに直前の非分離flagを置く。前pass全体と今pass prefixの両方でendpointが不変なら、成功済みseparated／ProjectPair=falseを再利用し、元tests増分も再現する。pairRevision変更でdenseへ失効。鍋は全Bodyを元順のまま毎pass評価し、位置変更を次passへ伝える。pass数・順・全残差検査を維持、新配列／field0。一次secondのp95は36.276→39.204ms、ピークmeanは両入力で悪化した。
- **retry**：Adaptiveのpostguard失敗時は、body velocity／momentumとwarmを一度復元した直後に、無書込みの条件判定だけを挟んで同じ復元を再実行していた。2回目だけを省く。最小幅のthrow位置、coverage失敗の復元＋continue、非Adaptiveの元復元順、次幅の全準備／支持解決を維持、新配列／field0。一次second p95は34.409→42.290msで、全meanの小差だけで採用しない。
- **residual**：SphereはHalf=0／halfAxes=0なので、残差検査の−1／+1端点は同じchecked演算とmax更新。成功済みの2回目だけを省き、Capsuleは2端点のまま。全Sphere solverへ及ぶ試作であり、Adaptive専用ではない。新配列／field0。一次secondの全mean・ピーク・p95が悪化した。

## 別thread CPU診断

repair／retry一次完了・residual結果未確認の時点で、3案へ一度だけ同じ独立ABBAを追加する契約を固定した。以前の同一CPU consumer binaryへ今回の正確な数値／Core DLLを接続し、新Buildしない。warm CPUは未採取なので0を集計しない。一次とは分けて扱う。

| 個別案・thread CPU mean ms/Tick（base→候補） | first | second | 指定ピークCPU mean変化 first／second |
| --- | ---: | ---: | ---: |
| repair | 20.276476→19.667790（−3.00%） | 21.755958→20.819381（−4.31%） | −14.75%／−24.07% |
| retry | 19.305008→19.573645（+1.39%） | 20.975517→21.927937（+4.54%） | +6.80%／−5.46% |
| residual | 18.767363→18.578278（−1.01%） | 20.711109→20.694067（−0.08%） | +0.22%／−32.87% |

repairのCPU利益は再評価余地として残すが、一次の指定ピーク悪化を別cohortの改善で置き換えない。retryはCPU全meanが両入力で悪化、residualのsecond全meanは約0.017msの小差。全Stepと指定ピークの安定利益は未確認のため、今回は全案見送りとした。大きな比率の全てを削除した命令の費用へ因果帰属しない。併用版や通常sourceへのコピーは行っていない。

repairのno-op再利用については専用hit counterを追加しておらず、各pairで実際に何件の省略が起きたかは未採取。16passへの実到達と全Save／公開workの一致は確認済みだが、CPU差から省略数や命令ごとの費用を逆算しない。

## 検証と現在地

一次24＋別CPU24＋2種類の観測各2＝52report／2,600 warm・measured行／104gzip列、52比較で全Save bytes・SHA・29統計・公開work42／17／7が一致。全runが自己Replay25／中間Load13、全行の独立499,500球間＋鍋／床oracleに合格。最大侵入は球間0.246049mm／鍋0.230566mm／床0、escape0。全測定GC0、cgroup throttling増分0。各Tick・mean／median／p95／max／20ms超過・warm／割当・別CPU・manifestは集計JSON、全run詳細はignored原本へ保持する。

共通focused consumerを1回Buildし、基準と3数値版へ実測Physics／Core DLLそのものをpin。4製品で旧aligned pose1621／guard3232／codec46／Replay28／Restart2／実late拒否保持1と、二重復元の冪等性9条件が合格。後者は旧contact全field・新slot warm0・極値vector copy・公開保存不変の補題で、実Stepの到達は22回のpostguard失敗と原本対照で確認する。repairは既存adaptive suiteも合格。repair／residualの旧projection149条件も合格したが、これはSphereSweepDistanceLowerの算術確認でありrepairloop直試験ではない。residualの他Sphere solver／Capsuleの新しい全suiteは未実行で、通常採用見送りの範囲に留める。

全成功Buildは警告0・error0、PhysicsのAOT互換解析を有効のまま維持。通常source236入力は元基準とbyte同一。SDK10.0.401／.NET10.0.12／Debian13 managed Linux／AVX2・4CPU、Build／engine直列。Windows可視／GPU／新NativeAOT／他CPU・ISA／長期性能は未検証。品質0.25mm／oracle0.2501mm、repair32、dt・支持pass・丸め・接触順・保存を緩めていない。安定50Hzは未達。

独立レビューでも全52report／104gzipの展開byte・公開work・全manifest／製品pin・集計・通常236入力不変を確認した。

原本はignored `artifacts/physics-rice-peak50-cloud-20261015/`、私有snapshot／製品は`/workspace/.cache/llmge-rice-peak50-20261015/`。未採用patchと再現手順を保持し、SDK／cache／DLL／測定原本はpushしない。今回の具体的な同値実装の結果を、他方式の改善余地がないことの証明としない。
