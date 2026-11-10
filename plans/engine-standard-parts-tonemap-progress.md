# 標準部品・トーンマップ選択

2026-11-11、`codex/standard-parts` の区切り2b。汎用 `RenderAuthoringBuilder` の既存 Reinhard を維持し、明示 ACES filmic 近似を既存 Shader Graph で追加。旧形式と既定画像を保持し、保存・Cook・Inspect・Catalog・SDK 文書／例へ接続した。独立色式、CoreCLR／NativeAOT、実GPU、代表画像および tidal-cove 固定画像を確認。詳細と証拠は共通 root の `artifacts/engine-standard-parts/stage2b/report.md`。

ACES は露出適用済み Linear 入力を受け、旧 Reinhard の exposure／contrast／saturation を自動適用しない。profile-owned 最終トーンはなお Reinhard で、B の composer に直接指定できない。露出の明示契約と profile の保存・再 Compile・Capability を含む接続は後続の検討対象。画質・全Target・正式受入は未実施。merge・push・SDK公開なし。
