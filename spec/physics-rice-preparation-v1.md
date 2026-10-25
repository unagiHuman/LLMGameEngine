# 球形米の現在接触・行準備の厳密再利用

2026-10-11。[進捗と測定](../plans/physics-rice-preparation-progress.md)。SphereAdaptiveの現在接触探索とnormal／摩擦／支持行で、同じ入力から成功済みの値だけを共有する。旧SphereCcdにも共通のnormal・摩擦kernelを適用する。品質0.25mm、最大32repair、候補順、反復・時間分割、既定solver、W08／W09保存形式は維持する。

## 現在接触探索

`PrepareAdaptivePairContacts`の一回の呼出中、Bodyのmovement clock＋pendingを一度だけchecked加算する。キャッシュは呼出入口で全valid flagを消し、必要となった元の評価位置で遅延計算する。成功後だけvalidにする。最初のBody判定、A→Bの短絡、例外位置を保ち、Future／guardの判定や異なるdt・trialへ転用しない。

接触判定の距離平方は、元のaxis判定を通った位置で計算する。接触が成立した時だけAppendへ渡し、Append内のbasis選択・Math.Absの後、元のLengthRaw位置でRootへ使う。checked積、X²＋Y²＋Z²の評価順、fallback normalとnormalizeを保つ。非AdaptiveのAppendと未準備経路は元のLengthRawを使う。

## normalと摩擦

normalの初回準備では元のchecked Dotとdenominator構築を先に実行する。Q16 scaleをS=65,536、normをnとし、S−32≤n≤S＋32の時だけ、wallは`2*S-n`、pairは`(2*S-n+1)/2`を使う。n=S+dならS²/n=S−d＋d²/(S+d)で、余剰は0以上0.016未満。wallの最近接偶数丸めはS−d、pairは奇数dの半整数に正の余剰が付くため切上げとなる。範囲外は元のGrainScalar除算へ戻す。Prepared行はそのまま返し、失敗ではInverseMass／Preparedを更新しない。

摩擦は同じnormal行のt0／t1で一回の線形速度差を共有する。t0のDot・角速度項・checked impulse更新を完了してからt1を評価する。Clamp、角速度・線形速度へのApply、丸め、早期returnとgap判定順を維持する。二軸間にBody速度更新はない。

## 支持行

支持グラフのslot endpointの寿命とcanonical rankの寿命を分ける。同trialの局所更新は不変endpointのslotを追加するため、隣接chainには未登録slotだけを追加する。rankは全active行について毎call更新する。chainはbitsetへのseed集合を作り、solveは元の昇順rankで実行する。

Begin、全行準備、支持cacheのcold経路、dt変更ではtopologyを失効させる。次のsparse callでheadsを初期化し、世代stampを使って再構築する。int世代のwrapでは全stampをclearする。active行の削除やendpoint変更を許可する最適化ではない。

支持cutoffのdyadic dt divisorは一回のsolve callで求め、各dirty行へ渡す。Sは2の冪なので正の2の冪step≤Sは必ずSを割り切る。無効dtと極値・checked overflowは元のpredicateへfallbackする。gapの安全域、limitとhalf tie、targetとのMinは維持する。

## 所有と診断

追加scratchはBodyごとのlong allowance＋bool valid（1,000粒でpayload9KB）、slotごとのint topology世代（32,768slotで128KiB）。World私有で、snapshot・Save・権威状態へ含めない。各call validのclearとtopology失効費用も全Step測定に含める。

`RiceAdaptiveCandidateWork`へ7項を追加する：CurrentAllowanceEvaluations／CurrentAllowanceReuses／PairLengthSquareReuses／FrictionLinearReuses／SupportTopologyBuildRows／SupportTopologyReuseRows／SupportCutoffDivisorReuses。accepted Tickの処理量として公開し、retryのreset／累積規則を既存workに合わせる。摩擦の新counterはAdaptiveだけに加算する。既存logical workは全項維持し、SupportGraphRowsは今後もsparse支持のgraph／rank登録で走査したactive行数を数える（dense支持では加算しない）。物理的なedge追加／共有量は新counterで区別する。

normalの実fast初回準備数はprivate `adaptiveNormalMassFastRows`で数える。Prepared cacheは継続Tick間に保持されLoadでcoldになるため、この実回数は途中Loadで変わり得る。比較Probeはaccepted Step後に時計外で読み、Sample.NormalMassFastRowsへ記録する。公開workと保存authorityへ含めず、同じcold入力からの自己Replayでは照合するが、途中Loadの一致対象にはしない。Save・29統計・全公開workのLoad照合はそのまま維持する。

## 確認範囲

focused `RiceProbe --solver adaptive --shape sphere --preparation-fixtures --output <new-absolute-directory>`で旧式・独立整数参照、失効とchecked例外を直接比較する。凍結旧新製品のW09二窓、旧CCD一窓では全Save・整数29統計・品質・既存workを比較し、自己Replay／Loadでは新workも比較する。新規1,000粒のあおり・保存再開・不正入力時の状態保持も確認する。結果と製品hashは進捗へ記録する。

Linux x64 managed CPU／worker1の対象確認であり、Windows描画、GPU、NativeAOT、SDK、他CPU・worker、長期64Hzの認証は別工程とする。処理量削減と短窓の全Step時間を区別し、速度が合格範囲へ入ったと推測しない。
