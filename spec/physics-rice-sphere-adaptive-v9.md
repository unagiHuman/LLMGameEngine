# 球形米の支持・衝突と時間分割の再構成 v9

2026-10-11。ユーザーが[構造診断](../plans/physics-rice-relative-com-progress.md)に続く再設計を依頼した工程。旧SphereCcd／W08を維持し、新方式は明示Solverと保存versionで選ぶ。

## 目的と変更の境界

1,000粒・64Hzの15.625ms/Tickへ向け、受理済み小区間ごとの全候補／全接触準備・速度拘束の反復を減らす。旧版との軌道／Save byte一致を新方式の終了条件にせず、同方式自身の決定性・保存再開・通過防止とfresh侵入品質を評価する。

診断は既存SphereCcdの数値処理を変えず、幅成長時とImpulse後のguard失敗、pair／床／鍋、離反・接近・接線方向、対象Bodyを短く記録する。診断有無で全Save／整数統計が一致し、拒否後の公開診断も直前受理版を保持する。診断は保存authorityや幅選択に使わない。

## 維持する条件

- Q16 checked整数と明示的なnearest-even丸め、同入力の再実行／Load一致、canonicalな候補・接触の処理順を保つ。
- 粒数・半径・摩擦・spin・鍋の著者軌道、品質0.25mm／最大32repair、候補と接触の有界容量を緩めない。
- 全区間の通過防止を証明できない接触は細分化または拒否する。始終点だけ、離反／接線という呼称だけで危険なpair・曲率／開口を除外しない。
- Impulse後の新partner coverageと相互作用の伝播を確認し、証明が切れた対象を再検査する。
- 全Bodyの状態・warm・clock・toss・公開統計／timingsは最終品質確認後に一括公開し、拒否時に受理済み状態を保持する。
- 旧W02〜W08を暗黙に新解法へ適用しない。明示変換時も元保存を完全に検証してからwarmを捨てる。新方式の完全warm保存とmalformed保存拒否を定義する。

## 段階

最初に既存保存のあおり32Tickで細分化理由を診断する。その結果から、不要な全体細分化を排除する連続区間証明を実装する。
候補storageとsolve active setを分け、Tick寿命の準備を所有し、変わった領域でのみ再探索／更新する。安定支持の共通時間幅と危険な衝突の局所処理を分ける。
単純なconnected-component分割を終了条件にしない。密集pile内部の処理量と新partner／衝撃への依存を扱う。

## 必要な確認と性能判断

新guardの接近／離反／接線・丸め境界、床／曲率鍋／開口、Impulse後の新partner、静かなpile＋離れた高速衝突、密集支持と摩擦spin、保存再開、late拒否と同World再試行を対象にする。
1,000粒の初回／二回目あおりは同じ開始Body／clock入力と同host／SDK／CoreCLR／Release／worker1／profileで短く比較する。異なる解法はSaveの旧新一致を要求せず、各解法自身の一致と独立侵入oracleを確認する。平均・分位点・超過数と区間／行実行数を併記する。
変更に応じた確認が通った後に無関係な旧suiteを反復しない。Windows描画／GPU／NativeAOT・SDK・他CPU・複数worker・一般Worldの認証へ広げない。64Hzに届かなければ未達を明記し、処理量の次の支配項を示す。

## 実装する時間幅と支持

`RiceSolverMode.SphereAdaptive`／`--solver adaptive --shape sphere` を明示する。公開既定は変えない。contractは `physics-rice-sphere-adaptive-q16-v9-experimental`。各Bodyは同じdyadic時間幅で積分する。独立したBody clockは導入せず、危険な相手をspeculativeな接触行へ先に追加する方式とする。初回の幅は粗く試し、証明できない区間だけ最大32分割まで縮める。

通常のnormal／friction後、現在の速度から許容深度の半分を越える接近を残すnormal行だけ、最大4passで追加支持を解く。この追加処理は接触探索・摩擦準備・全Body積分を繰り返さない。normal impulseを増やす修正に限り、既存tangentはCoulomb円内に保つ。積分後には既存のbias緩和とtangent clampを実行する。初期の遠い接触でも予測区間で衝突しうる相手を準備する。

Impulse後に新しい相手や、候補に既に含まれていた未活性partnerへの未来接触が成立したら、その接触行だけ追加する。新行をcanonical順でwarm／normal／friction準備し、危険な支持の伝播を解く。既に準備した行へwarmを再適用しない。各追加処理の後は速度が変わった全区間coverageを再確認し、新partnerの連鎖がなくなるまで最大8回更新する。`PredictionRestarts` はadaptiveではこの再予測・局所行追加の回数を数え、全世界の速度rollbackを意味しない。8回で収束しない、または最終guardで証明できない場合は速度・momentum・warmを区間開始へ戻して幅を縮める。最小幅でも証明できなければ拒否する。独立した非同期clockや、証明失効を無視したsleepは導入しない。

## Tick内の候補と証明

候補storageはTick寿命の最大65,536pair、接触は既存の最大32,768行。各pairへ固定slotを割り当て、現在の候補順からslotへのmappingを保持する。Impulseのsolve順は全活性接触のcanonical順を維持する。探索queue自体はImpulseを適用せず、各pair自身のwitnessだけを更新する。

分離したpairは現在の距離からskinと丸め余裕を引いた負の証明を持つ。各Bodyの既に丸めた実移動から共通平行移動を引き、L1累積clockを更新する。未来の相対移動にも丸め余裕を予約する。どちらかのendpoint allowanceが失効したpairだけ再検査する。多くのBodyが変化した場合はincident listの重複走査を避け、current rosterを一回走査する。負の証明は接触探索と区間guard双方で再利用するが、失効判定を省略しない。

coverageは最初の全区間sweep boxに `S/40` の余裕を加え、その全overlap候補を列挙してから各Bodyのdomainとして保持する。以降は全Bodyの共通位置shift／速度を引いた同じ座標系で現在位置と未来endpointを調べ、domainから出たBodyのboxだけ同じ余裕付きで拡張する。全拡張後に新しい重なりpairを追加し、既存候補のunionとslotを保つ。候補のappendでは既存prefix mappingを再構築しない。[走査最適化](physics-rice-adaptive-scan-v1.md)により、全domainの比較／全体再走査を固定平衡AABB木のrefitと変更Body queryへ置き換えた。支持もcanonical順を保つdirty伝播へ絞り、同じv9内ではSave／全整数統計の一致を要求する。queryが容量で中断したらoverflowを保持し、再構築前にdomain内包を成功証明へ使わない。

粗いpair区間は、準備済み接触normalへの始終点投影、または全直線区間の最小距離で許容深度内と証明する。離反だけで無条件に除外せず、開始距離と丸め余裕も要求する。床は全区間の最低Y、鍋の新しい支持許可はsphere中心のchord最大距離＋著者回転の曲率項＋152raw余裕で判定する。後者は開口を横切ってもclosed ball内に残る十分条件。これらの新しい許可枝は全区間の深度を証明する。既存の微小速度budgetによる枝も残しているため、全guardを全区間0.25mm保証とは呼ばない。全Tickの受理は従来同様、fresh幾何検査と有界repair後の深度上限に依存する。

## 保存・拒否・観測

W09は48byte header、96byte/body、172byte/persistent contactと共通のwarm dtを持つ。時間幅を共有するため各contactに別clockを保存しない。暗黙LoadはW09からSphereAdaptiveを復元する。W02〜W08の暗黙Loadは元solverを保持し、明示変換だけwarmを破棄する。元形式のheader／body／contact／inertiaを検証した後に変換する。

trial warmのbackupは既存行を復元し、試行で新しく追加した行はwarm0へ戻す。外部に公開するbody／contact／Tick／toss／statistics／timings／workは受理時だけ更新する。`LastAdaptiveWork` は候補・失効・支持処理、`FutureRows`／`LocalUpdates`、`LastAdaptiveCoverageWork` はdomain queryの派生観測であり、snapshot authorityにしない。workの処理回数は受理Tickに含まれる幅縮小／全Tick再試行の作業も累計する。Stored／CurrentCandidatesは最終試行の件数、DomainPairTestsは初回sweep以後のdomain overlap検査だけ。拒否後は直前受理の値を保持する。

## 再現入口

固定SDKの私有CPU Buildは[Cloud引継ぎ](../plans/physics-codex-cloud-handoff.md#codex-cloudの環境準備)を使う。Build済みRiceProbeでは `--solver adaptive --shape sphere --adaptive-fixtures --output <new>`、保存・摩擦は `--solver adaptive --shape sphere --sphere-fixtures --output <new>`。異なるsolverの同開始Body比較は[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)のqualityモードを使う。測定・最終受理範囲は[進捗](../plans/physics-rice-adaptive-progress.md)に記録する。
