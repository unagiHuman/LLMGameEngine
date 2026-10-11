# 球形米の候補探索・支持行走査の最適化

後続の候補証明・摩擦subsetは[最新進捗](physics-rice-adaptive-frontier-progress.md)を参照。本書は3184fc1へ保存した空間索引・支持伝播工程の記録で、以下の時間・hash・次工程を後続製品へ付け替えない。

2026-10-11。「残る主な負荷は候補探索と支持行の走査」の対応。[走査契約](../spec/physics-rice-adaptive-scan-v1.md)、[v9契約](../spec/physics-rice-sphere-adaptive-v9.md)、[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。対象は明示SphereAdaptive／Sphere／W09。旧版との全Save byte・全29整数統計の一致を保つ処理量削減として実装した。**中央値は5〜6%短縮したが、平均・p95の改善は安定せず、15.625ms/Tickは未達。**

## 変更

初回sweep後のdomainを、整数Morton順の固定平衡AABB木へ登録する。全domain拡張を先に完了し、全leaf／ancestorをrefitしてから変更Bodyだけqueryする。inclusive境界とmembershipで完全候補unionを保ち、容量失敗はoverflowを保持する。探索中のhit sort・二重bounds検査と、呼出側が捨てていたcoverageの未来接触判定を除いた。実際の未来行準備と全区間guardは保持する。

支持は、準備dirty／unsafeとendpointの速度変更世代から必要なgateだけ評価する。full準備後は連続rank走査、局所新行ではadjacencyとrank bitsetを使い、canonical順・最大4pass・clamp時の反復実行も旧版へ一致させる。Bodyごとの隣接再登録をpass内一回へまとめ、最後の変更後にgateを検査した行の再評価を省く。支持normalはgateの丸め済み速度Dotを再利用する。

最終stageではdyadic dtの深度gateを、正負のhalf tieまで同値な整数cutoffへ前計算し、毎gateのQ16乗算を省いた。非対応dt・前計算overflow・元checked積／加算の安全域外は旧式へ戻す。最後の未来行scanが新行0件のときだけ、直後guardで同dt／同速度のpending移動を再利用する。更新8回の打切りや幅成長では再計算する。

Q16 nearest-even、粒数・半径・摩擦spin・鍋軌道、候補65,536／接触32,768、侵入0.25mm／repair32、共通時計、W09 warm authority、拒否後の受理状態保持を維持する。derived scratchはconstructorで有界確保し、保存形式を増やさない。

## 同条件の比較

baselineは `4d71b343ba87ec3159df3e162d1a175d90097d49` の凍結製品。SDK10.0.401／CoreCLR10.0.12／Release／Linux x64／worker1／profile true、tiering・PGO・affinity・GC設定は変更していない。同じprocessの独立AssemblyLoadContextで、初回／二回目あおりの各32Tickを交互に測る。各製品をdry-run warm32した後、元入力へ戻して測定する。Load／Save／照合／oracle／再現確認は時計外。

入力はbaselineのTick128／256で、W09のwarm5,363／5,412件とdt raw1,024を保持する。solver変換を行わない。前工程の旧CCD対v9のwarm0変換窓と性能値を混ぜない。

最終candidateは `adaptive-scan-stage5`。同じCPU時計対応harnessと凍結4d71を使った、各窓一回の最終比較は次の通り。

| 窓 | wall平均ms 旧→新 | 中央値ms | p95 ms | 最大ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 34.530→39.181 | 28.146→26.618 | 83.608→136.893 | 131.668→179.283 | 30→30 |
| 二回目あおり | 26.020→24.761 | 22.491→21.093 | 48.724→48.887 | 52.133→58.816 | 28→26 |

中央値は5.43%／6.21%短縮。平均は初回13.47%悪化、二回目4.84%改善で、p95／最大は両方改善していない。新側56/64Tickが予算超過した。**全Tickを安定して短縮したとも、64Hzへ合格したとも扱わない。** CPUの平均は34.532→39.171ms／26.024→24.765msでwallと近く、今回の悪化をhost実行待ちだけで説明しない。CPUだけから予算を判定しない。

最終のCoverage phase平均は8.892→7.372ms／6.271→5.128ms、Velocityは7.112→11.249ms／5.520→5.400ms。初回の大きな尾が全体平均へ効いている。段階間でも時間分布が大きく変わるので、tailを除外した「合格値」へ置き換えない。ContactDiscoveryは8.143→9.422ms／5.420→5.096ms、ContactRowsは3.044→3.169ms／2.517→2.582ms。これらはPreparationの内訳で、Totalへ足し込まない。

## 処理量

| 平均work／Tick 旧→新 | 初回あおり | 二回目あおり |
| --- | ---: | ---: |
| 支持gate実評価 | 53,805→34,672 | 57,014→38,393 |
| 支持normal実行 | 6,308→6,308 | 6,929→6,929 |
| domain partner leaf検査 | 125,091→21,590 | 133,766→19,662 |
| 新tree node訪問（leafを含む） | 91,345 | 83,614 |
| 新tree refit | 1,382 | 1,232 |
| 新支持graph構築行数 | 4,957 | 4,149 |
| 新支持bitset登録 | 9,050 | 8,153 |

支持gateは35.56%／32.66%、partner leaf検査は82.74%／85.30%減る。木の内部bounds検査・初回sweep・全Body containmentとguardは残る。leaf件数の削減率を候補探索全体の演算数や時間の削減率と呼ばない。full支持passも安価なrank／世代比較を残す。追加管理費用を含む全Tick時間で採否を判断する。

## 品質・再開・互換

両窓のwarm32＋測定32で、毎Tickの全Saveと29整数統計を旧新照合する。測定の各製品・各窓で独立raw double oracleが15,984,000全pair、鍋、床を確認する。warm中も同じ検査を行う。各製品自身のReplay32、16Tick途中Load後16Tick suffixでSave・全統計・両work dictionaryが一致する。workの旧新一致は削減対象なので要求しない。

最終の独立raw double最大侵入は米間0.246760／0.246422mm、鍋0.230203／0.208593mm、床0・逃出0。両窓の最終Save SHA256は旧新とも `a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`／`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`。

adaptive27、sphere7、旧CCD12、診断ON／OFFのfixtureを確認する。専用支持fixtureは16graph×6call＝96で、独立した旧全行scanと全Impulse／全速度／累積normal実行数を比較する。137行／73Body、wall・chain・cross-link・反対normal・diagonal・512clamp、64／128rank境界、外部速度変更・新行挿入・target変更・dt変更を含む。gate評価21,841→7,729、削減call80、clampでImpulse無変化のnormal実行1,490も一致する。これは依存・順序・応答の検査であり、物理幾何の独立oracleとは分ける。

整数cutoffの6,920caseも成功。非対応条件のfallback1,750case、旧と同じoverflow362caseを含み、短絡で評価されない積を準備時の新しい拒否へ変えていない。

新規1,000粒のTick0→160を受理し、Replay16／Tick128 Load後32suffix／negative-copy検査が成功。最終Saveは旧4d71のfresh160と全byte一致し、SHA256は `a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`。このfresh経路の32Tickごと＋最終Tickのfloat変換を含むoracleは、上記の全Tick独立raw double検査と分ける。全160Tickの自己Replayを確認したとは扱わない。

freshのsampled oracleは米間0.239407mm／鍋0.165138mm。静かな支持96Tickの平均14.113ms／p95 21.526ms／16超過、初回あおり32Tickは平均25.165ms／p95 39.013ms／28超過。平均だけで64Hz合格と呼ばず、この単体冷開始値も同process交互比較へ混ぜない。

旧CCDも同じW08 warm入力のwarm16＋測定32で全Save／29統計、Replay32／Load16suffixが一致する。最終Save SHA256は `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。shared caller／row準備の変更はadaptive条件内へ限定する。

## 試行と再現

初期のmin-X順木と行ごとの隣接再登録は、全Tick平均が3%／15%悪化した。Morton順、Bodyごとのpass内再登録、dense／sparse切替と世代stampへ直して処理量を削減した。stage4の全Tick利益も未確定で、初回22.711→22.352ms、二回目27.391→29.275msだった。CPU時計追加後の同製品は33.886→32.941ms／45.968→47.251msで、thread CPUも33.532→32.913ms／45.974→47.258ms。時間変動をhostの実行待ちだけで説明できず、良いrunだけを最終値へ選ばない。全原本を保持する。

私有原本はignored `artifacts/physics-rice-scan-cloud-20261011/`。source／製品／入力hash、各stageの比較・fixture・fresh・失敗Build、最終集約を保存する。GitHubへSDK・cache・DLL・測定原本を送信しない。Windows描画／GPU／NativeAOT／SDK／他CPU／複数worker／長期64Hzは今回の認証に含めない。

最終Physics DLL SHA256は `37512108a7a889235c2bdf2c3f4d30eea7aecc7c1f1e820388d793f18e5b4277`、測定source／製品manifestは `31cffab8f5087d73b99ce76c43b132124bd14a443e9adabdc5b795d427744924`。最終Buildは警告0／error0。最初の追加fixture Buildでreflection型のtrim注釈不足IL2075を見つけ、既知のnested row type取得へ修正した。Physics計算sourceを測定後に変更していない。

残る処理は候補の証明／未来接触の全roster走査と接触行準備。最終でも候補再検査15,912／18,275、dense候補訪問14,574／21,373件が残り、この工程では変えていない。次はendpoint変化と分離証明の寿命から、その更新範囲を絞る。支持のunsafe応答はexact互換に必要なので、実行回数だけを減らさない。今回の木・dirty gate管理も時間利益が確立したとは扱わず、後続の全体改善で管理費用ごと再評価する。

固定SDKの私有Buildは[Cloud引継ぎ](physics-codex-cloud-handoff.md#codex-cloudの環境準備)。最終比較は上記[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)のexactで、baseline／candidateの製品と同じW09入力を渡し、`--warm 32 --profile true --toss-at 0` を使用する。supportedなLinux x64では呼出thread CPU時間も記録するが、予算判定とphaseはwall時間のまま。CPUだけから64Hzを判断しない。
