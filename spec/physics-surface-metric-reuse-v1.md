# 接触面の対角応答再利用

2026-10-10の「つぎよろ」による18.4c。実験BatchedのSurface準備に限り、元のQ32数値・保存契約を保つ。前工程のconjugate行列共有、Box workspace、単一range Jobsは両比較経路で使う。

## 計算と所有

MakeRowはresponseA/Bを作り、左結合で `massA*Dot(linearA,linearA) + massB*Dot(linearB,linearB) + Dot(angularA,responseA) + Dot(angularB,responseB)` を求めていた。BlockMetric(row,row)も同じ条件・同じ順の式であり、Prepare中の質量・応答列は不変。そのpre-softness k.Rawをoutで返し、SurfaceのX／Y対角へ再利用する。ScalarRowの保存・サイズ・寿命を増やさず、local変数として準備中だけ消費する。

X→Y→Twistの作成順、k>0検査、両scalar逆数 `1/(k+softness)` を維持する。XX／YYのchecked softness加算は元のTwist後の位置で行う。XY／YXは個別に計算して元のSymmetricAverageを保つ。Q32の丸め、near-singular／coordinate fallbackのscalar逆数、法線・warm・面radius・Solver処理は変更しない。PlaneのB<0は元のmass条件とdefault response、static A/Bは元の零逆質量／応答を使う。

内部旧自己metricスイッチはaccepted／candidate双方へ設定する比較用で、ResetFromやSnapshot authorityへコピーしない。診断counterは最後に受理したPrepareSurfaces phaseの再利用／旧再計算row数（eligible面ごとX/Yの2行）。全substep／Tick／拒否候補やSpec再試行の合算ではなく、保存・公開Statisticsへ追加しない。PointRowsは0。公開設定／v4／fingerprintと旧World／制作入口を維持する。

## 必要な確認

`eng/verify-physics-batched-foundation.ps1 -Probe SurfaceMetric`。同productの旧自己metric／対角再利用を比較する。dense、回転raw／Geometry、Plane spin／slide、共有static A/B、softness0、実Spec再試行、準備済み面の強制coordinate fallback、Point対照について完全Save・全Statisticsを照合する。短いworker1／2、関連Load／Fork suffix、Solver後のlate失敗の保持・drain／retryを対象にする。自然な特異配置やworker算術overflowの全認証へ広げない。

同じ凍結sourceのWindows x64 CoreCLR／NativeAOTで全focused verify fieldを比較する。成功済み数学／codec／Box kernel／Jobs失敗注入／GPU／Console／SDK全suiteは反復しない。CostはSurface／Swept／LocalBlocks／Colored Jobs4でwarm16／measure16、自然GC／JIT、主窓の工程時計は無効。完全最終Saveの対向再実行と測定Tickの独立fresh品質は計測外。別warm16／profile8のConstraintPreparation（WarmStart込み）と全phaseを記録し、悪化も保持する。rag4は面がない測定窓では対角再利用の効果を測れない対照である。

採用判断と次の作業は[進捗](../plans/physics-large-world-progress.md)へ。必要な確認後に今回の私有source／Build／product／CLI cacheを削除し、小さい結果とSHAだけを残す。共有tools／packages、旧工程の原本は維持する。短期測定を64Hz、512ragdoll、数千active Body、host60FPS・長期・crossCPUへ読み替えない。
