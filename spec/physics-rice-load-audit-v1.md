# 米の残留処理負荷の計測範囲

2026-10-15（日本時間）。[結果](../plans/physics-rice-load-audit-progress.md)／[診断sourceと再現](../prototypes/physics-rice-load-audit/README.md)。目標は現行SphereAdaptiveの時間と仕事量を測り、未試行の削減箇所を特定すること。今回は最適化を通常採用しない。

## 固定するもの

基準HEAD89bc556の通常214 C#／7設定、元W09二入力、warm・solver・shape・toss relative0、dt1024raw＝1/64秒・予算15.625ms、production侵入0.25mm／repair32・既独立oracle0.2501mm／escape0を維持する。入力・ソース・製品hashを確認し、新しいrunへ保存する。通常Tier／PGO／GC／affinityを変えず、同時Build／engine実行を避ける。現行数値sourceは前工程b528705系から不変。

通常測定は現行とbyte一致する凍結数値sourceの旧scalar型付き製品を再使用する。二窓をfirst→second→second→firstの別process4run。各runはdry warm32→元serialized W09再Load→measured32、直接Step(bool)のみを計時。Save・圧縮trace・JSON・全統計／work・独立double品質は時計外。各自Replay32／Load16suffixは全Save byte／29統計／公開work42／17／7を厳密比較する。cache・検証・圧縮が次Tickへ与える影響は残る。二入力の繰り返しを独立多数軌跡と称さない。

## 診断版の扱い

`detail`は私有snapshotに56long観測counterとdt scratch1を追加し、通常と同じ4runを実行。元の数値演算と枝順を維持し、通常と全Save／統計／公開workを照合する。counterは外側Stepでresetし、whole-trial retryも累積。private項目は正式Save／Loadの同値契約へ加えない。

Count1000の追加配列payloadは3,738,552bytes、7headerを含む初回Step割当は3,738,720bytes。再Load後のTick0だけ追加、Tick1〜31の割当は通常と一致する。初期化・clearとtimer/counterの費用、初回GCとcache変化があるため、**診断時間を通常速度の比較へ混ぜない**。このpatchの対象は二W09のSphereAdaptive full Step専用。他solverやfocused helper直呼出しでは診断配列を初期化しないため使わない。

時間項目の包含関係：

- 既PreparationはCoverage／Current／Future／Rows／guard等を含む。CoverageTreeBuild／Refit／Queryはその内側である。
- 既Velocityはinitial normal／friction／support、local Futureのsolve、Advance後のRelaxを含む。新Normal／Frictionはinitial passだけ、Supportはinitialとlocal支持を含む。これらの和をVelocityの厳密な全内訳としない。
- ResidualPair／Bowlは全ContactResidual、FinalResidualは初回だけ。FinalRepairはPreparation／Position／Geometryと重なる。
- 初回診断配列確保・ResetはLastTimings.Total stampの前だが外側Step clock内。Future marks clearもFutureDiscovery stamp前で全Step内。
- `auditLoadFutureDt`はprivate receiptのscratchであり、平均や合計を仕事量と扱わない。

## 観測counterの意味

Coverage KnownLeafはその葉到達時の動的membershipで、同query中に追加済みになったpairも含む。割合の分母をnonself leafと全nodeで区別する。EarlierExpandedは全refit後・Body昇順queryで、同batchのより小さいexpanded Bodyへの葉到達。対象葉の幾何だけを省略し得る量で、内部nodeの走査は残る。

Future→Guardの再lowerは、最後のzero-row Futureで**実際にlowerを評価した**rankだけを記録し、dt・delta・moveがGuardと全raw一致する場合を数える。元lowerも実行して結果一致を検査する。small-motion／axis早期return、以前の非zero-row Future、Bowlの別lowerは混ぜない。

AdvanceTouchedはそのsegmentの失敗attemptも含む摩擦書込Bodyのunion。省略可能Bodyは保守的な下限で、成功attemptだけの実変更量とは異なる。Ωのincremental更新とResponse(momentum)は丸めで異なるため、書込Bodyのcanonical再計算は残す。

same-position movement clockは二走査を終えた実COM差が全zeroの場合。Residualの重複端点はSphereかつhalfAxes=zeroのみ。SolveBowlの途中position mutationを同じ重複と扱わない。

## 再試行理由とstatic grid観測

通常の既公開CCD診断はAdaptiveがrecord前にreturnするため、Adaptiveで全zeroでも「拒否無し」を示さない。計測用`adaptive-reasons.patch`が既optional hooksを接続し、別製品で理由を観測する。PostImpulseはsolve後の検査、WidthGrowthは成長候補の検査。各reasonはそのcallの最初の拒否で、全危険接触の数ではなく、Growth拒否はsegment retry数とは異なる。truncated=0を確認する。Floor Deltaはplane→COM、GapはRadiusを引いた値。Bowl GapはR−r−floor(radial距離)、正が内側の余裕。

`Certifies`は分離marginを作る呼出し、`SameRelativePositionCertifies`は呼出し前からSeparatedでRelativePositionが今回deltaと全raw一致する候補。新配列無しでmarginを再利用できる可能性を示すが、expiryのchecked更新とstate／counter更新は元のまま必要。実際のsqrt省略や速度利益はまだ測っていない。

観測consumerは同元入力から32Tickを時計無しで進め、最新通常測定の全Save byte・29統計／workと一致を検査する。独立oracleと自己再開はこのconsumerで再実行せず、全byte一致する通常測定の品質を引き継ぐ。

Gridは実際の**最後のstatic gridのpairOrigin**を読み、元のcell／近傍順／昇順Body／Q16 RNE distance predicateでordered rosterの全pairを再構成して一致を検査する。repair後のaccepted COMを代入しない。4件batch対象量は各27近傍bucketのj>i chain長を4で区切った量で、実SIMD実行率・時間短縮率ではない。

prepared contact graphとstatic candidate graphは親配列を初期化し直して独立集計。外部の動く鍋をdynamic endpointとして結合しない。accepted-Tickの最大成分であり、拒否attempt中のgraphや将来のinterval独立性の証明ではない。

通常128Tickの時間・診断128Tickの仕事量・理由64Tickを区別し、閾値を緩めず、失敗や未接続診断の原本も保持する。GPU／描画／他CPU／新NativeAOT／一般World／長期64Hzは今回の対象外。
