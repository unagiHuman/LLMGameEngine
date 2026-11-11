# GPU2 を既定ゲームへ：進捗

## 2026-11-11：区切り1、調査・設計

`origin/engine` `e4fba5d` から `codex/gpu2-default` を作成。既定 skeleton は同期 Forward で非空の文字 overlay を持ち、現行 GPU2 は fused Deferred shared presentation のみ、overlay も明示拒否する。Forward の描画意味を保った GPU2 と frame 別 overlay を推奨し、FIFO／mailbox／immediate の明示選択、失敗時の旧版保持、既定化に必要な画像・資源・性能確認を設計した。方向光 shadow は光方向が既存 layout に固定され、移動方向への拡張は別作業。詳細・選択肢・既存の単回測定の制限は共通 root の `artifacts/engine-gpu2-default/stage1/report.md`。

今回は静的調査のみで production／template／画像 baseline の変更・Build・GPU 実行・新規時間計測はない。GPU2 既定化・60 FPS・画質は未受理。engine merge／push／SDK 公開なし。
## 2026-11-11：区切り2、明示 opt-in

Default Forward を frame slot／shared publication に接続し、画像 UI は frame 別頂点と immutable texture descriptor で合成、texture 集合の変更時は先行 frame を drain する。default shader paths の `RenderThreadWindowPresenter.CreateDefault` と FIFO／Mailbox／Immediate の明示選択を追加し、未対応は診断で拒否する。既定 template は同期のまま。package 型 local presenter は画像 overlay shader の入力口がなく、非空画像 UI では従来の `UI_OVERLAY_SHADERS_REQUIRED` が残る。

公開 SDK から生成し隔離 SDK に接続したゲームでは CoreCLR／NativeAOT とも GPU1／GPU2 の HUD 初期・変更・なし・Resize 4画像が一致、native 候補失敗後の旧 owner と回収を確認。tidal-cove 既定 hash と B の2視点も一致。新ゲームの Profile なし各30秒・FIFO の caller loop 平均／p95 は GPU1 17.12／25.07 ms、GPU2 16.85／24.58 ms。Mailbox／Immediate は scanout ではない caller loop が約0.79〜1.02 ms。測定条件・CPU・lock・失敗原本・未確認は共通 root の `artifacts/engine-gpu2-default/stage2/report.md`。画質・物理 scanout・全 frame 60 FPS・template 既定化は未受理。作業 branch のみ、merge／push／SDK 公開なし。
