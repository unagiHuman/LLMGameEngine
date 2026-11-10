# 標準部品・profile のトーンマップと露出

2026-11-11 の統合 I1／I2 では既定 tidal-cove 画像の指定 hash 一致と tone GPU fixture 16条件を確認した。B近景の水平境界は旧・統合ランタイム双方で再現し、package を入れ替えると境界も package に追随。History 警告だけでは説明できず、package 内の原因と画質は未受理。条件・画像は共通rootの `artifacts/engine-speed-parts-integration/I1/report.md`、反映・公開は `I3/report.md` を参照。

2026-11-11、`codex/standard-parts` の区切り2c。`RenderAuthoringComposer`／`RenderTargetCompositionBuilder` の最終段で明示 Reinhard／ACES と露出を選択し、設定の二重適用を防止。保存・旧形式・再Compile・Capability・Inspect・共通Plan export・SDKへ接続。既定画像、実GPU、独立色式、候補拒否とBコピーのCook・画像を確認した。詳細と証拠は共通rootの `artifacts/engine-standard-parts/stage2c/report.md`。

明示露出の変更は候補再構築が必要。B近景の水面の水平境界、白い泡、UI文字の低コントラストとHistory reset警告を観察し、原因・画質は未受理。B exposure slider操作、他Target、長期性能と正式受入は未確認。merge・push・SDK公開なし。
