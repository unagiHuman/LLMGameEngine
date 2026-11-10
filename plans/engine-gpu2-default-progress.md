# GPU2 を既定ゲームへ：進捗

## 2026-11-11：区切り1、調査・設計

`origin/engine` `e4fba5d` から `codex/gpu2-default` を作成。既定 skeleton は同期 Forward で非空の文字 overlay を持ち、現行 GPU2 は fused Deferred shared presentation のみ、overlay も明示拒否する。Forward の描画意味を保った GPU2 と frame 別 overlay を推奨し、FIFO／mailbox／immediate の明示選択、失敗時の旧版保持、既定化に必要な画像・資源・性能確認を設計した。方向光 shadow は光方向が既存 layout に固定され、移動方向への拡張は別作業。詳細・選択肢・既存の単回測定の制限は共通 root の `artifacts/engine-gpu2-default/stage1/report.md`。

今回は静的調査のみで production／template／画像 baseline の変更・Build・GPU 実行・新規時間計測はない。GPU2 既定化・60 FPS・画質は未受理。engine merge／push／SDK 公開なし。
