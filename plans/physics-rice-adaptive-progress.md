# 球形米の支持・衝突と時間分割の再構成

後続の[候補探索・支持行走査の最適化](physics-rice-adaptive-scan-progress.md)では、同じv9の全Save／29統計を保持して空間索引と支持依存伝播を導入した。下記の「次」は前工程の履歴。後続のwarm保持W09比較と、本書の旧CCD対v9・warm0変換窓は性能値を混ぜない。

2026-10-11。1,000粒の処理負荷について「まだ根本がダメ」「これの対応」を受け、全体細分化と全接触再準備を減らす `SphereAdaptive` を実装した。[v9契約](../spec/physics-rice-sphere-adaptive-v9.md)、[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。明示 `--solver adaptive --shape sphere`、保存はW09。旧CCD／W08と既定cachedを維持する。**平均を26〜32%短縮したが、15.625ms/Tickは未達。**

## 変更と診断

f47ceccの初回あおり32Tickを診断すると、幅成長／Impulse後guardの失敗152回のうち鍋120、pair32、床0だった。接近94／離反58。これは各呼出の最初の失敗理由であり、全粒・全理由の網羅分布ではない。鍋の汎用速度budgetで、支持や沿面移動まで全体の細分化へ波及していた。診断ON／OFFでSaveと全整数統計を保持し、診断を保存authorityや幅選択に使わない。

新方式は全Bodyで共通の粗い時間幅を使い、支持normalの全区間投影／距離、床最低Y、鍋chord＋曲率＋丸め余裕を証明する。危険な接近を残すnormal行だけ追加支持を解く。証明できない区間は従来の最小1/32Tickまで縮小または拒否する。粒数・半径・摩擦spin・鍋軌道・0.25mm／32repair・有限範囲を緩めていない。旧speed-budget枝も残るので、方式全体の全区間0.25mm保証とは呼ばず、受理Tick終端のfresh品質確認と区別する。

候補はTick寿命の固定slotとendpoint移動allowanceを持ち、分離証明が切れた相手だけ再検査する。各Bodyのsweep domainを余裕付きで保持し、範囲外へ出たBodyだけ新しい相手を探索する。候補appendでは既存prefix mappingを維持する。Impulse後に追加／活性化するpartnerはその接触行だけ準備し、既存行にwarmを再適用せず支持を伝える。その後に全区間coverageとguardを再確認する。非同期のBody時計や、connected component分割だけによる削減は導入していない。

## 同hostの比較

Linux x64／CoreCLR 10.0.12／SDK 10.0.401／Release／worker1、tiering・PGO・affinity・GC設定は変更していない。baselineは凍結したf47cecc、candidateは最終私有製品 `adaptive-local-final`。profile true、両側dry-run warm32後に元の入力へ戻し、32Tickを交互に測る。Load／Save／oracle／統計取得は時計外。

入力は旧CCDのTick128／256 body・clock・tossを共通W07へ完全検証付きで変換し、両側warm0から開始する。**変換直後32Tick窓**であり、warm済み定常窓ではない。旧新の軌道／Save一致を要求せず、それぞれ自身の決定性を検査する。

| 窓 | 平均ms 旧→新 | 中央値ms | p95 ms | 最大ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 35.049→23.842 | 28.403→18.869 | 59.435→52.662 | 87.479→65.752 | 31→26 |
| 二回目あおり | 35.934→26.495 | 34.380→24.852 | 57.360→50.122 | 75.907→53.299 | 32→31 |

平均短縮は31.975%／26.268%。新方式でも測定64Tick中57が予算超過し、**64Hz合格ではない**。CPUの短い窓からWindows描画性能や長期・他CPUの性能へ広げない。

| 平均処理量 旧→新 | 初回 | 二回目 |
| --- | ---: | ---: |
| 全体Substeps | 5.438→1.531 | 5.281→1.813 |
| normal行実行 VelocitySolves | 58,141→24,451 | 56,253→30,748 |
| 幾何repair pass | 3.219→0.813 | 4.906→0.500 |
| 新方式の局所行追加／再予測 | 1.438 | 0.969 |
| 新方式の追加future行 | 19.531 | 5.125 |

新方式のPreparation平均14.486／15.546msが総時間の約61／59%を占める。内訳CandidateCoverage6.367／6.728ms、ContactDiscovery5.779／5.609ms、ContactRows2.031／2.845ms。Velocityは5.292／6.390ms。内訳をPreparationやTotalへ足し込まない。次の支配項はdomain overlap検査（初回sweep以後の平均141,062／159,960件）と候補・証明の再検査（17,549／23,636件）。支持行のscanも65,111／72,464件残る。次はdomain queryを空間索引へ絞り、変更速度の伝播範囲でfuture検査／支持scanを更新する。近似で候補を落とす、時計・warmの失効を省く、品質を緩める変更は採らない。

## 品質・再開・互換

両窓とも各測定Tickで独立double oracleが1,000粒の499,500全pair、鍋、床を検査する。candidate側で計64Tick／31,968,000pair、baseline側も別に同数。最大pair侵入0.243093／0.245148mm、鍋0.221922／0.244298mm、床0、逃出0。各solver自身のReplay32と16Tick途中Load後16Tick suffixで、全Save byte・全整数統計・新方式の両work dictionaryが一致する。warm32中も独立品質を確認した。

対象adaptive fixture27とsphere fixture7は成功。高速399cm/sの接近・離反・接線、raw境界、床、曲率鍋／開口、保持済み未活性partnerの衝突後活性化、対角の新partner追加と第三粒の速度応答、遠い高速pair／床衝突と静かなpileの状態一致、warm／摩擦円／spin／再接触、W09保存／明示変換／malformed拒否、late拒否後のSave・clock・公開統計／timings／work保持を確認した。対角partnerは1Substep・1局所更新・1候補拡張で受理する。

新規1,000粒のTick0→160も受理し、落下／支持／初回あおり、Replay16／Tick128 Load後32 suffix／negative-copy検査が成功。fresh oracleは32Tickごとと最終Tickに検査し、最大pair0.239407mm／鍋0.165138mm。静かな支持96Tickの平均14.191ms、p95 21.452ms、予算超過11で、平均だけの合格を64Hz達成と扱わない。初回あおりは平均19.913ms。この単体Probeの冷開始値は同process交互比較と混ぜない。

そのwarm状態からTick160→288も受理し、二回目あおり、Replay16／Load32／negative-copy検査が成功。32Tickごとと最終Tickの独立oracleは最大pair0.229084mm／鍋0.152435mm、逃出0。このfresh経路は従来Probeのfloat変換を含むsampled oracleで、上記pairedの全Tick・独立double検査と混ぜない。新規生成から二回目までの受理済みwarm経路を確認したもので、全288Tickの自己Replayを検査したとは扱わない。

旧CCDの最終製品対f47ceccはwarm16＋測定32で全Save／整数29項が一致し、最終Save SHAは `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。旧CCD12と診断ON／OFF・受理2Tick後のlate拒否保持も成功。normal／friction row helperの切出しは旧算術・順を維持する。最終CPU Buildは警告0／error0。

## 試行の扱いと再現

初期stageはSubstepsを減らしても全行再準備・candidate queue／incident traversal・過剰な再予測が重く、旧版より遅かった。無条件の追加normal全行passも処理量を増やした。domain保持／余裕／prefix再利用だけのstage8は平均5.2／11.0%改善に留まった。その後、新partnerだけの行準備へ変更して上記最終値を得た。stageの値を最終製品へ付け替えない。失敗fixtureのうち「必ずrepairが発生する」等の旧解法に依存する期待は新方式で適切な品質／相手応答へ変更し、旧v8の期待を保持した。侵入上限は変更していない。初期対角fixtureが既に0.288mm重なっていた失敗は初期位置／速度を修正し、上限を緩めずに再確認した。中間Buildのstatic helperからinstance半径を参照したcompile errorも修正し、失敗ログを保持する。

私有原本はignored `artifacts/physics-rice-adaptive-cloud-20261011/`。最終paired report、fixture／fresh／旧互換report、診断と失敗原本、製品・入力・source hash manifestを保持する。初回入力は前工程の `artifacts/physics-rice-relative-com-cloud-20261011/before-first-toss.rice.bin`。二回目入力は旧凍結製品でTick160から追加96Tickを生成し、前工程の削除前hash `375cf029a956015f532fbe7643caecf52610902180e2b3744e891073ccada19e` と一致した。重複snapshotはhash記録後に整理する。

最終Physics DLL SHA256は `f4f4cc88ba8b8faa5830023e2c2204f4efbc8be071b5019c183088d08f2dc21e`、測定時source hash集合のmanifest SHA256は `b7dd9497bcca2d9f6e7aee128f6560f32f5c6a93ec71d0346d6e69a96e9ca21c`。最終CPU Buildは35.69秒。測定後にPhysics計算sourceは変更していない。

最終reviewで通常RiceProbeのSolver欄にadaptive枝がなく、fresh2reportが誤って `local` と表示される帳票不具合を見つけた。原本はそのまま保持し、Contract／snapshot／実solverがv9であることを照合した。writerのlabel枝だけ修正し、ProbeだけをBuildしてTick288から1Tickの正しい `adaptive` 表示を確認する。Physics DLLは同じSHAを維持し、上記測定をlabel修正後の再計測と偽らない。

Build手順は[Cloud引継ぎ](physics-codex-cloud-handoff.md#codex-cloudの環境準備)、実行CLIと測定条件は[v9契約](../spec/physics-rice-sphere-adaptive-v9.md#再現入口)／[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。Windows RiceLab wrapperにもadaptive選択を追加したが、このLinux環境ではLabの描画・GPU・NativeAOT・SDK配布を確認していない。main既定の切替や64Hz合格を主張せず、明示solverのレビュー可能な再設計として引き継ぐ。
