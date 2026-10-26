# 50Hzの終端補正・区間再試行ピークの観測と試行

2026-10-15 JST。基準`340197c`、通常数値は`7d70d09`から不変。SphereAdaptive／Sphere／1,000粒／fixed50Hz／TickAligned50の同じ元W11二入力を使う。

- rootは補正の観測と同値省略、算術担当は区間再試行の準備・支持の同値再利用を担当し、実装は最大2系統。独立レビューは読取だけ。Build／engineはrootが直列で実行する。各試作は新しい私有snapshotへ適用し、通常sourceは採否確定まで維持する。
- 補正の各pass残差は純読取の全pair・鍋／床整数oracleで調べる。ContactResidualを余分に呼ぶと候補列・revision・testsを変えるため観測に使わない。観測版の時間は通常性能へ混ぜない。観測counterはStepPersistent入口でresetし、whole-Tick RetryCount=0を確認する。
- 補正側は不変Body pairの成功済みno-op結果を再利用する案と、Sphereで一致する鍋端点の残差評価を2回から1回へする案を独立比較する。前者は元tests増分も再現し、pair roster revision変更時にdenseへ失効、鍋補正は元順のまま全Bodyを評価する。後者はCapsuleの2端点を維持する。
- 区間試行は成功／失敗、幅、coverage／motion／追加更新上限、失敗trialの準備・速度費用を粗いscopeで記録する。局所時計は通常性能の証拠としない。
- 初回観測で失敗trialは全件motionだったため、別のcounter観測版で最初に拒否するpair／floor／bowlと、幅成長／post-impulseを区別する。各Tick先頭8件のBody・clock・width・guard移動量／budgetを固定long fieldへ記録し、新配列0。これも通常性能へ混ぜない。
- 保存全byte・丸め・checked例外・接触順・公開workの同値を原則とする。途中passの品質合格は後続補正のno-opを意味しない。単純早期終了やdt・品質0.25mm／oracle0.2501mm・repair32・支持pass数を緩めた変更を同値最適化として採用しない。
- 個別案は同一の元typed consumer／Core binaryへpin。半秒warm25→元入力Load→測定25、相対0Toss、CollectTimings=false、独立processのbase→candidate→candidate→base（各入力50標本）。Save・29統計・公開42/17/7、全行の独立499,500球間＋鍋／床oracle、自己Replay25／Load13を照合する。各Tickの山、mean／median／p95／max／20ms超過、GC／割当／cgroupを残す。
- 同値性と主要focusedを通り、両入力の全Stepと対象ピークに安定利益のある案だけを通常採用候補にする。反対符号や大きな変動は原因未確定として保持し、成功するまで反復しない。小差の場合だけ事前に目的を固定した一度のthread CPU診断を追加できる。異cohortの時間・率は合算しない。
- repair／retry一次完了、residual結果未確認の時点で、3案へ一度だけ別thread CPU ABBAを追加する。repairのmeanは+1.09／−4.92%でピークも混在、retryは−1.63／−2.25%だがsecondピーク+0.37%で小差だった。目的はCPU実仕事の変化とピークへの効果を補助確認すること。既存CPU consumerと今回の正確な数値DLLを共有し、新Build・一次への合算や置換を行わない。
- 変更に直結する成功／拒否保持を確認し、成功済みの無関係な全旧回帰を反復しない。採用案だけ旧Continuous50／64の主要互換も確認する。失敗原本・未採用patch・再現手順は保持する。SDK・cache・DLL・測定原本はpushせず、既存承認でbranch／PRを更新しActionsをskipする。
