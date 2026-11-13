# 開発中の C#／Shader 差し替え：区切り1途中

`codex/dev-hot-reload` で三段の設計と、Reload Alpha の方法を用いた開発用 method delta の準備・適用部品を検討した。単独 CPU fixture で実 delta・compile error・構造変更・warning の拒否／fallback、5回の連続更新、20個の独立 ALC の回収を確認した。既定 skeleton への接続ではない。既存 skeleton の process 交換は5回測定し、条件と値は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md` に残す。

**区切り1は未完了。** `dev-game.ps1` と skeleton への接続、同一 process の候補交換と安全な状態／入力の移送、失敗時保持、実 Present の段1・2測定、実 GPU／メモリの20回検証、隔離 SDK・NativeAOT 製品の確認は未実施。shader の compile／交換部品は並行する別系統が担当し、この作業では変更していない。engine への merge・push・SDK 公開なし。
