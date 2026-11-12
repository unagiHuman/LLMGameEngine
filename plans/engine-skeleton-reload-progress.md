# 既定 skeleton Reload の進捗

2026-11-12：区切り 1 は未完了。通常／Physics の未対応診断と公開 SDK での基準確認、browser-surface の既存 Shader Reload、compiler server の単回試行を記録した。既定 skeleton の Reload・状態移行・15 秒目標は未実装／未測定。[詳細](engine-skeleton-reload-stage1/report.md)。

2026-11-12：区切り 1b で既定 skeleton に process 候補交換・Save／Load・失敗時の旧 process 保持を実装。実 GPU の 20 回交換で renderer live 79／割当 81,990,560 byte 一定、固定 tick 画像は通常 Release と `0f9dafa5…` 一致。Physics・browser の代表経路と private SDK export を確認。正式 export SDK の C# 書込み開始から応答は単回 11.699／11.959 秒（別 Build の重なりを観測）。意味互換・一時停止中入力・未検証範囲は[報告](engine-skeleton-reload-stage1b/report.md)。
