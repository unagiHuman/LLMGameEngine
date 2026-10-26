# 局所更新・探索並列の未採用候補

[結果・全測定](../../plans/physics-rice-local-parallel-progress.md)／[契約](../../spec/physics-rice-local-parallel-v1.md)。基準`b5287053ee3133e4eee0569f1ff731534ef7358a`。局所更新はcommon変更により省略が稀、探索並列はv1／compact v2ともCurrentDiscovery全窓が悪化し、通常採用を見送った。

- [local-update.patch](local-update.patch)：基準へ単独適用。性能を測ったlocal-v1の全physics sourceと同一で、focusedは強化local-v2。`--solver adaptive --shape sphere --local-update-fixtures --output NEW_DIR`。
- [parallel-search-v1.patch](parallel-search-v1.patch)：基準へ単独適用。48byte result／lazy Step確保。`--solver adaptive --shape sphere --exploration-fixtures --output NEW_DIR`。
- [parallel-search-v2.patch](parallel-search-v2.patch)：v1の後に適用。16byte resultとprivate事前準備、同CLI。初期化費を別計測する。
- [comparison-harness.patch](comparison-harness.patch)：基準の比較Probeへ適用するharness-v4。`--candidate-exploration-workers 2`又は`4`でcaller-owned poolを全Load／Replay／Loadsuffixへ設定、private prepareがあるv2はLoad時に呼ぶ。worker1ではpool無し。既exact検査は維持し、process CPU／allocationとclock外setupを追加する。旧v1性能は事前準備の無いharness-v3の原本である。

全patchのapplyとsource byte再構成を確認済み。通常Core／Physics／RiceProbe／比較Probeのcompiled sourceは基準を維持する。SDK・package cache・DLL・測定原本をpatchへ含めない。正式公開Jobs API、一般mapping破損、他CPU・Runtime・長期性能の検証とは区別する。
