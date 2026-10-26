# 球形米 v9 の候補探索・支持行走査の最適化

後続のfuture／guard集合再利用・摩擦必要行は[候補証明・摩擦走査契約](physics-rice-adaptive-frontier-v1.md)を参照。以下は空間索引と支持伝播を追加した時点の契約。

2026-10-11。「残る主な負荷は候補探索と支持行の走査」の対応。対象は明示 `SphereAdaptive`。比較基準は `4d71b34` の凍結製品。[v9契約](physics-rice-sphere-adaptive-v9.md)の解法、W09、Q16 nearest-even、全Body共通時計、候補65,536／接触32,768、侵入0.25mm／repair32の上限を維持する。今回の終了条件は同じ入力からの**全Save byteと全29項の整数統計の一致**。派生workの探索・走査回数は削減対象なので旧新一致を要求しない。

## 候補の空間索引

初回sweepの全overlap探索は従来通り。domain中心を各軸の全rangeで0〜1023へ整数量子化し、3軸のbitを交互に並べた30bit Morton keyとBody IDでsortする。この固定順を中央値で分割した平衡AABB木を作り、各leafをBodyのdomainへ対応付ける。軸range0は座標0。木の並びの量子化は探索の品質判定ではなく、leaf境界は元のraw domainを使う。nodeは `2*Count-1`、query stackも同上、keyはCountで構築時に確保する。Countは1〜1,000。Tick内で配列を増やさない。

domainはepoch中に縮まない。全Bodyの拡張を終えた後、変更leafの新domainをancestorへunionする。途中ancestorが既に包含していれば上位も包含するので止められる。**全refitを完了してから**変更Bodyだけをqueryし、拡張同士の重なりも列挙する。inclusive境界でnodeを棄却し、overlap leafを直接appendして既存membership bitsetで重複を除く。hit buffer／sortと同じboundsの二重検査は不要。候補を近似で落とさず、既存union／prefix mappingを維持する。

新しいoverlapには少なくとも一方の拡張が必要。両方が非拡張なら前回query時のdomainと同じなので、新規pairは生じない。各nodeは全descendantのdomainを包含し、leafとのinclusive overlapを上位nodeが棄却することはない。旧min-X全体scanと追加順は異なりうるが、探索はImpulseを適用せず、活性接触のsolve順は既存のcanonical順に戻す。

容量で中断したら従来通りoverflowをlatchする。部分的なunion／更新済みdomainの内包だけを成功証明へ使わず、trial再構築／幅縮小／拒否へ戻す。

旧coverageが全候補で計算した `needsReplay` は、adaptiveでは呼出側がfalseへ上書きし、局所更新後も破棄していた。このdeadな未来接触判定を除く。coverageは完全候補集合を供給し、その後の既存 `PrepareAdaptiveFutureRows` が新Unknownも含む全rosterを評価して必要な行を準備する。有効な分離証明以外を省略せず、未来衝突検査と全区間guardの責務を保持する。

## 支持の変更伝播

支持gateは準備済み行のdirection／wall velocity／target／gap／dtと、そのendpointのlinear velocityだけに依存する。full row準備でcacheを無効化し、最初の支持passは全活性行を検査する。局所新行準備ではslotをdirtyにし、前回支持終了時からlinear velocityが変わったBodyの全incident行もdirtyにする。角velocityはgateに入らない。

全活性行からBody adjacencyとcanonical rankを作る。新行の挿入でrankが変わってもslotの準備dirty／unsafeとgate世代を保持できる。rank bitsetを昇順に取り出し、判定が変わりうる行だけ検査する。normal impulseが変わったらendpointの速度世代を進め、そのBodyの同pass最初の変更だけで後続incident行をqueueする。後続行は検査までqueueに残るので、同Bodyの反復変更で隣接走査を繰り返す必要はない。同じ64bit wordへの途中追加も再読する。

full準備直後は全行・全速度が変わるため、密なadjacency／queue管理を避けてcanonical rankの連続走査を使う。初passのgateを全検査し、以降のpassはunsafeでも世代失効でもない行のgateを省く。世代・unsafeと終了速度は同じ条件で記録し、その後の局所行追加では上記sparse方式へ切り替える。`SupportRowChecks` はDot／深度のgate実評価数で、dense passの安価なrank／世代比較を全く行わないという意味ではない。

pass末に変更Bodyのincident行を各一度走査し、最後のgate検査からendpoint世代が変わった行だけ次passへqueueする。Bodyの最後の変更後に検査された行は再検査不要。全体のchecked Int64変更番号を進め、Bodyには最後の変更番号、行には最後のgate評価番号を記録する。どちらかのendpointの変更番号がgate評価番号より新しければ失効。外部速度変更も番号を進めて隣接行へ伝播する。Tick再試行で初期化する。

危険gateだった行はclamp／丸めでImpulseが変わらなくてもunsafeとして次pass／次callへ残す。終了条件は旧版と同じ「いずれかのImpulseが変わったか」で、最大4passも維持する。最終passで残る世代差分とunsafeは次の局所更新へ引き継ぐ。省略するのは、最後に安全と判定されてから依存値が変わっていない行だけ。従って旧full scanのnormal実行数とcanonical Gauss-Seidel結果も保持する。

支持normalはgateで求めた同じ丸め済み速度Dotを再利用する。gateからsolveまで速度は変わらず、`speed < Target` により正のcorrectionが確定する。既存normalのhard／m=One枝と同じ逆質量・積・加算・clamp・Apply・実行countを保ち、二回目のDotだけ省く。摩擦準備・warm適用・末尾のbias緩和／Coulomb clamp・全区間guard・終端fresh品質検査は変更しない。trial復元後のfull準備、全Tick再試行でcacheを再初期化する。派生配列は保存authorityではない。

dyadic `dt.Raw=S/k` の支持gateでは、`H=-InternalDepth/2`、`L=H-gap` とする。`k>=2` なら `C=k*L-k/2+(L&1)`、`k=1` なら `C=L` として、整数速度の `RNE(speed/k)<L` は `speed<C` と同値である。Lが偶数のhalf tieはLへ丸めるので除外し、奇数ならL-1へ丸めるので含める。行準備のdirtyを根拠に、次の支持gate評価前に `min(Target,C)` を前計算してgateの積と深度加算を省く。元Targetはnormal応答に使い続ける。非dyadic、前計算overflow、元checked積／加算の安全域外は元predicateへ戻し、短絡や拒否を隠さない。全行／局所行の再準備でcutoffも更新する。

最後のfuture scanが新行0件で戻った直後は、そのscanが同dtのpending移動を準備し、速度を変えていない。呼出側のlocal flagで直後guardだけ同じ値を再利用する。8回更新の打切り、幅成長guard、次segment／幅縮小は再計算し、flagを持ち越さない。

## 観測と検証

`SupportRowChecks`／`SupportSolves`に加えて、adjacency構築行数 `SupportGraphRows` とbitsetへの新規登録数 `SupportSeeds` を記録する。後者は同じrankの異なるpass登録も数える。

coverageの `DomainPairTests` は初回sweep以後のpartner leaf overlap検査。`TreeNodeVisits` は棄却nodeを含む訪問、`TreeLeafVisits` は自身を含む到達leaf、`TreeRefits` は変更boundsのnode数。`GlobalQueries` は全roster query数なので今回0。旧密度切替条件を満たしたbatch数は新しい `DenseExpansionBatches` に分ける。木の内部node判定をleaf検査へ付け替えず、双方を結果へ記録する。workは受理時のみ公開し、拒否保持／全Tick再試行の累積条件を維持する。

専用fixtureは、全行を走査する参照支持と16個の有界synthetic graphを比較する。137行／73Body、wall・chain・cross-link・反対normal・diagonal・512clamp、64／128rank境界、同cacheの再呼出、外部速度変更、rank64への新行挿入、target変更、dt変更＋cache無効化を検査する。参照側は旧normal kernelを呼び、candidateは同じhard算術で既知速度を再利用する。依存・順序・応答の厳密一致を検証し、物理幾何や基礎丸めの独立oracleとは区別する。

cutoffは旧checked Int64積＋RNE＋深度加算と直接照合する。全dyadic、正負・parityのhalf tieと前後、Target clipping、非dyadic／無効dt、極端なgap／speed、前計算・積・加算overflow、Target短絡の6,920caseを検査し、boolとoverflowの両方を一致させる。

物理fixtureと1,000粒の初回／二回目あおりでは、元のW09 warm入力を保持したexact比較、全Save／29統計一致、毎Tickの独立raw double全pair／鍋／床oracle、各自Replay32／途中Load後16suffixと派生work一致を確認する。[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)、[結果](../plans/physics-rice-adaptive-scan-progress.md)を参照。前工程の旧CCD対v9のwarm0変換窓とは入力・方式が違い、速度値を混ぜない。

SDK10.0.401／CoreCLR10.0.12／Release／linux-x64／worker1／profile trueを固定し、tiering・PGO・affinity・GCを変えない。15.625ms/Tickへの到達は時間分布と超過数で判断する。Windows描画・GPU・NativeAOT・SDK・他CPU・長期64Hzはこの短いCPU窓の認証に含めない。
