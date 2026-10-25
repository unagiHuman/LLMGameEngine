# 球形米 v9 の候補証明・摩擦行の走査削減

2026-10-11。[候補探索・支持伝播](physics-rice-adaptive-scan-v1.md)に続く工程。比較基準は `3184fc1` の凍結製品。明示SphereAdaptive／Sphere／W09の解法、Q16 nearest-even、全Body共通時計、候補65,536／接触32,768、侵入0.25mm／repair32を維持する。終了条件は同じwarm入力の**全Save byte・全29整数統計一致**。派生workの走査件数は削減対象として分ける。

## 候補集合と順序

分離証明の両endpointで `movementClock + pendingMovement < expiry` が成立するペアは、従来のfuture／guardでも直ちに省略される。それ以外だけを処理集合へ登録する。Unknownは必ず登録する。Futureの準備済みActiveは元helperが直ちにfalseを返すため除外できるが、guardでは全Activeを登録する。

共通平均速度が変われば、直接Impulseを受けていないBodyのpendingも変わる。従って全Bodyの期限gateを残し、少数失効時にそのincidentから期限切れSeparatedを集める。minimumExpiryはcurrent Separatedの真の最小値以下を保つ。Separated→Activeの古い低値は余分な走査を生むだけで、必要なペアを落とさない。dirty incidentの既存走査で最小値を再集計する。多数失効時は重複incidentを辿らず、旧roster順の線形走査へ戻る。

slotへroster indexを保存し、固定1,024 leaf word／16 group／rootの階層bitsetで旧index昇順に列挙する。leaf世代とgroupの遅延clearを使い、cursorが消費するwordは私有copyにする。新roster・mapping更新・世代wrap・trial再構築で失効させる。Tick内の配列増大やsortはない。

最後のFutureが新行0件なら、位置・速度・時計・dt・state・期限は不変。sparse集合へ全Activeを追加すれば直後guardの集合になる。dense Futureでは、元の線形走査中に有効Separated以外のindexを登録し、二度目の全roster走査を行わずguardへ渡す。新行ありの集合は持ち越さない。reuseは呼出側の直後pendingPrepared flagと、dt／mapping revision／roster generation／pair countの一致に限定する。位置更新・pending再計算・mapping変更・state／期限変更でも無効化する。幅成長・更新8回打切り・次segment・幅縮小は再収集する。

guardの最初の失敗位置を旧rosterへ一致させる。省略したvalid Separatedのproof reuseは各登録index前のgapとして加算し、末尾gapは全pair通過後・壁guard前に加算する。終端だけでまとめて加算して失敗時のprefixを変えない。mappedでないguardは従来の全走査を使う。

dense現在接触の最小期限再構築も、各pairの既存recheck直後へ融合する。recheckは自pairのstate／期限しか変更しないので、最初に全minimumをmaxへ戻し、現在Separatedの期限をその場でmin-downすれば旧二回目の全roster走査と同じ最終値になる。

## 摩擦の必要行と対称応答

各法線solve直後、`tangent0 != 0 || tangent1 != 0 || (normalImpulse != 0 && gap <= PositionSlop)` の行だけ固定friction arrayへcanonical順に追加する。後続の法線行は当該行のImpulse／gap／tangentを変更しない。全法線solve完了後にこのsubsetを解き、Gauss-Seidel順を保つ。normal0でも旧tangentが非0なら解除が必要なので除外しない。局所新行は同じrow kernelを直接呼ぶ。

`gap > PositionSlop` かつ旧tangent両0の行では、摩擦係数の初回準備を省略する。作用が必要になれば既存Ensureが準備する。normal／pair-wall kindによる係数失効は従来通り。Relaxの全行warm保存は保持する。

SphereFrictionAxisの球pairは `JacobianB=-JacobianA`、`ResponseB=-ResponseA`。RNEは奇関数なので、A側で求めた丸め積をB側にも減算すれば、元のB側負係数積の加算と一致する。Impulseを合算せず、incremental solverOmegaも再計算せず、各Bodyの更新順を保つ。未丸めA積が `Int64.MinValue` の場合は旧B積のoverflowを同じ更新位置で再現する。壁はA側のみ。generic capsuleのApplyは変更しない。

## 検証と観測

独立候補fixtureはendpoint minima／incident／active arrayを参照しない全slot oracleを使う。Unknown・prepared／unprepared Active・A／B期限等号・古い低minimum・dense fallbackと、rank63／64・4,095／4,096・65,535を確認する。摩擦fixtureは旧generic Applyでraw velocity／momentum／solverOmegaと例外後の私有状態を比較し、正負half tieとB側overflowを含める。必要行filterは独立した旧全行摩擦式との比較で検証する。

`LastAdaptiveWork`へSubsetBodyChecks／SubsetIncidentVisits／SubsetActiveVisits／SubsetDenseFallbacks／SubsetRosterVisits、FuturePairVisits／GuardPairVisits／GuardSubsetReuses、FrictionRosterRows／FrictionSolveRowsを追加する。省いたleafやgateを別管理の訪問へ付け替えて高速化率にしない。密なFutureも一回の全roster走査は残る。派生workはaccepted時のみ公開し、拒否保持・Tick再試行の累積条件を維持する。

同じW09入力から各warm32＋測定32、独立raw double全pair／鍋／床oracle、各自Replay32／途中Load16suffixで検証する。共通SphereRows変更は旧CCDのexact窓でも確認する。SDK10.0.401／CoreCLR10.0.12／Release／Linux x64／worker1／profile trueを固定し、tiering／PGO／affinity／GCを変更しない。全管理費用を含むwall分布・15.625ms超過で評価する。[結果](../plans/physics-rice-adaptive-frontier-progress.md)。
