# 球形米のCoverageから現在探索への予測共有

2026-10-11。[進捗と測定](../plans/physics-rice-current-prediction-progress.md)。明示SphereAdaptive／Sphere／W09で、成功したCoverageが計算済みの速度平均と丸め済み残差変位を、同じ試行の直後のCurrentDiscoveryへ共有する。保存形式、品質0.25mm、最大32repair、候補・solve順、warm、反復・時間分割と既定solverを維持する。

## 数値と寿命

Coverageと現在探索はともにBody昇順でX／Y／Z速度のchecked和を取り、各成分をCountでゼロ方向へ切り捨てて平均速度にする。各Bodyの`(velocity-common)*dt`はQ16最近接偶数丸めを使う。Coverage側はこの成功済みmoveから、既存の`adaptivePendingMovement`列へ`Manhattan(move)+8`を準備する。初回の全sweep構築と、初期化済みdomainの包含・拡張判定の両方が対象になる。

各成分のchecked Int64積が成功した後のQ16丸め値は±2^47の範囲にあるため、3成分のManhattan＋8はInt64でoverflowしない。元の位置差・速度和・残差積・候補列挙のchecked評価と順序を維持する。

全Coverageが成功した時だけ、Tickのローカルboolをtrueにする。同じdt・candidateVelocityの直後の現在探索へ一度だけ渡す。間のEnsurePairsやpose／curve準備は速度を変えず、normal・摩擦・支持による速度変更は後続する。現在探索は元の`UpdateAdaptiveMovementClocks`を先に完了し、元のpending計算位置でこのboolを消費する。Future subset ready flagは元のpending更新と同様に消す。

Coverageの容量不足や例外では部分的なscratch書込があり得るが、成功boolを返さず消費しない。再試行ごとにboolをfalseから作り直し、異なる幅・dt・速度、次Tick、Loadへ持ち越さない。Worldの永続receiptや追加配列は作らない。

既存のprivate PrepareAdaptiveCoverage／UpdateAdaptiveCoverage／BuildSphereSweeps／PreparePersistentContacts／PrepareAdaptivePairContactsの名前・引数数はfalse wrapperで維持する。直接fixtureや旧CCDは従来の計算経路を使う。成功Coverage→Futureの共有と、Future初回のfallback条件は変更しない。

## 診断

`RiceAdaptiveCoverageWork`末尾にCurrentPredictionReuseCalls／CurrentPredictionReuseBodiesの2項を追加する。現在探索が成功済みCoverageのpendingを消費した回数と、そこで重複計算を省略したBody数を数える。各callのBody数はCountで、試行途中の呼出しも既存workと同様に累積する。accepted Tickでだけ公開し、`BeginAdaptiveCoverage(resetWork:true)`でresetする。拒否時は最終受理済みの公開値を保持する。

既存15Coverage項の意味と増分条件を維持する。PredictionBodies／PredictionReuseCalls／PredictionReuseBodiesは以前のFuture準備・共有診断であり、新Current項へ読み替えない。Adaptive／Geometryの既存workと保存authorityを変更しない。

## 確認

`RiceProbe --solver adaptive --shape sphere --current-prediction-fixtures --output <new-absolute-directory>`で初回sweep、初期化済み包含・拡張、符号・odd raw・dt差、失敗fallback、clock更新の先行、旧CCDと既存Futureの16caseを確認する。

凍結ec6cb4d製品とのW09二窓・旧CCD一窓を同じwarm入力から比較し、全Save・29整数統計・品質と既存work全項の一致を要求する。各製品自身のReplay32／途中Load16suffixでは新項も照合する。新規1,000粒→160Tickの保存再開・不正入力拒否保持も確認する。速度が良い値を探す再測定は行わず、処理量削減と全Step時間の結果を分けて記録する。

SDK10.0.401／Linux x64 CoreCLR／worker1の限定CPU確認。PGO／GC／affinityは変更しない。Windows描画、GPU、NativeAOT実行、SDK、他CPU・workerと長期64Hzの認証は別工程とする。
