# 拘束準備の局所行列共有と単一rangeのJob融合

2026-10-10の「つぎよろ」による18.4b。対象は実験Batchedの準備とColored Jobsで、Q32の数値・保存契約を変更しない。前工程のBox workspaceはそのまま使う。

## 準備の共有

接触点localA/Bと面のcentroidは、元の `Orientation.Conjugate().Rotate(offset)` をBody別の局所行列へまとめる。Rotateは `ToMatrix3().Transform` と同じなので、初回の評価位置でconjugate quaternionから行列を生成し、同じ準備phase中だけTransformを再利用する。既存world回転行列のtransposeで代用しない。

各SolverがBody数の行列・valid配列を所有する。Prepareの既存設定／step／manifold／接触容量検査を先行し、phase開始で全validをfalseへ戻す。準備中にOrientationは変更せず、次phase・再試行で行列を再生成する。ResetFrom・Snapshotへ行列やvalidをコピーしない。内部旧Rotate経路はfriend probeの比較用で、公開設定や保存へ追加しない。

## Jobsの同期

既存Solverはすでに全色・全反復を一つのJobGraphへ構築し、substepごとにSchedule／Completeを一回行っていた。今回はwidth16以下の色に限ってrangeとFinishColorを同じcallbackへ融合する。元もrange1個なので並列性を失わず、range内の順序、各拘束catch、色末のcanonical最初失敗選択、次色への依存barrierを維持する。width17以上の複数range＋joinと、旧1024node予算によるserial fallbackを維持する。

node減少はgraph submission時のdependencyコピー、Run配列と依存List、queue／gate／PulseAllの回数を減らす。worker内Schedule／Completeを導入しない。graph delegateはSolverと整数だけを保持し、候補Storeは提出中だけ選択、全worker drain後に解除する。旧graphスイッチは両Solver ownerへ指定し、切替時graph cacheを破棄する。数値結果・canonical schedule・warm・v4を変更せず、ScheduledJobCountは実node数を報告するため減少し得る。

## 必要な差分確認と測定

`eng/verify-physics-batched-foundation.ps1 -Probe PreparationJobs`。同productの旧準備／旧graph、行列共有／旧graph、行列共有／融合graphの三構成で、完全SaveとScheduledJobCount以外の決定論的統計を比較する。dense64／rag4、回転・spin、共有static A/B、Point、実Speculative再試行、Load／Fork／workerの必要な短期だけを対象にする。

32独立支持Box＋隣接Ball16のfixtureでwide32とnarrow16の二色を観測し、旧160→新128node/Tickを確認する。friend probeは選択色の最初／最後の拘束で異なる失敗を注入し、実range catch／FinishColorでcanonical最初のCodeを採用する。wide／narrow、旧／新、候補Save／Tick／統計保持、全drain・scheduler再利用・注入解除後のretryを比較する。自然なoverflowの認証とは区別する。従来のlate bounds失敗も対象にする。

同じ凍結sourceのWindows x64 CoreCLR／NativeAOTで全決定論的verify fieldを比較する。Costは三構成ともSurface／Swept／LocalBlocks／Colored Jobs4、warm16／measure16、自然GC／JIT、通常時計なし。対向旧経路の完全最終Saveと各測定Tickの独立fresh品質は計測外。別warm16／profile8でConstraintPreparationとSolver（Jobs待ち込み）を比較し、悪化も保持して採用判断を記録する。成功した旧math／codec／Box kernel／GPU／Console／SDK suiteは再実行しない。

結果・残務と今回のprivate source／Build／product／CLI cache削除は[進捗](../plans/physics-large-world-progress.md)へ。共有tools／packagesを維持し、小さい結果／SHAだけを残す。64Hz、512ragdoll、数千active Body、host・長期・crossCPUは今回の短期確認で認証しない。
