# 物理Tickの処理量を減らす構造改善

2026-10-10のユーザー依頼「そのように進めて」。開始commit `6b4b219`、physics専用checkoutで実施する。直近18.4eまでの小改善から、計算回数・接触所有・実行単位へ主軸を移す。固定64HzとQ32決定性・既存の実験品質上限を守り、新しい算法と旧Solverの軌道完全一致を混同しない。

## 順序

1. **19.1：必要なsubstep・反復数。** Surface／Swept／LocalBlocks／Coloredを固定し、4×8、4×4、4×2、2×4、2×2、1×8、1×4を事前固定した短い品質fixtureで比較する。接触・Joint、最小支持、無入力energyを満たす中から固定順位で選ぶ。採用候補だけworker／保存再開／失敗保持と両Runtimeの同product費用比較へ進める。既定を黙って変更せず、Sceneへの一般保証と短いfixtureの受理を分ける。
2. **19.2：持続する接触面・拘束配置。** 接触Featureのwarm identityと、Dynamic endpointによるcolor／graph配置を分離する。Box専用の符号付きSATとface witnessでcold最近接336候補を減らし、幾何manifold／型別準備を保持、姿勢に依存する腕・間隔・応答だけ更新する。単純な離れたsupport頂点を接触点にせず、一般exact queryと全Tickfallbackを比較／境界経路として残す。既存Specを再度有効化するだけの試行は行わない。
3. **19.3：粗い物理workerと数値バッチ。** 一回の投入で複数色／反復を実行する物理専用ownerを検討し、毎回のgraph snapshot・callback／依存配列生成を減らす。型別の必要fieldだけを連続配置し、法線の局所連成やSIMDを別段階で評価する。worker数が数値順・失敗選択を変えないことと全drain後公開を維持する。

各段階のsourceと結果を凍結し、先の変更を同じ費用窓へ混ぜない。古い成功suite、GPU／全SDK／Consoleを繰り返さず、今回の差分・新算法品質・決定性と短窓費用だけを確認する。step数や短窓を512ragdoll／数千active／host60FPS・長期認証へ読み替えない。確認後、今回の私有Build／product／CLI cacheは削除し、小さい原本・SHAと再現sourceだけ保持する。

現在地と結果は[数千Body進捗](physics-large-world-progress.md)へ記録する。

19.1実施済み：固定品質から1×8を受理。dense短窓平均Core38.235→12.474／Native55.462→18.217ms、Core最大19.170msで安定64Hz未達。次の19.2aは[拘束配置とFeatureの寿命分離](../spec/physics-schedule-cache-v1.md)。Box face seedは `artifacts/physics-large-world/stage19-foundation-design/box-seeds/` に2sourceの未Build試作を用意した。helperの適用dry runだけであり、Worldへ未接続・品質／性能未確認。19.2a以後の凍結productは19.1実測と区別する。

19.2a実施済み：Featureだけの変更でcolor／graphを保持、全数値・warm保存は旧新一致。主窓dense／ragは対象Feature変更0のため速度利益を帰属しない。19.1の1substepでSolver Narrowphaseは既に1回なので、後続を実測に合わせて更新する。19.2bは独立final broadphaseと現在姿勢を保ったfresh Box判定のbatch／workspaceを先行する。final品質の約3.5／6msと毎Tick約2.26MB割当が対象。Box speculative face seed／Tick間manifoldは保留し、検査を省略せず準備・一時出力を再構成する。

19.2b実施済み：独立現在姿勢の全接触検査を保持し、Boxのprepared kernelとWorld私有scratchへ接続。全Save・全接触field一致、dense平均Core14.097→12.070／Native18.304→17.398ms、割当約2.26→0.725MB/Tickとして採用。次は19.3の長いworker callbackを試行し、旧color順とcanonical失敗・drainを保ったまま、同productのwhole Tick費用で採否を決める。

19.3実施済み：長いworker callbackで全Save・失敗drain／retry一致。dense248→3callback・約92KB/Tick減だが、主窓平均Core16.447→16.075／Native17.723→17.447msの小幅短縮、両最大悪化・Native別profile利益なしで通常採用見送り。productionは受理済み19.2b177sourceへbyte復元。原本・小patchだけ保持しprivate cacheを削除した。19.1〜19.3の第一試行を記録済みとし、一般SIMD numerical batch／衝突と品質の一括処理・制作ECS移行は未完了の後続に残す。
