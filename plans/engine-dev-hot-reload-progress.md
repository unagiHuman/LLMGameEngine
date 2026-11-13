# 開発中の C#／Shader 差し替え：区切り1途中

`codex/dev-hot-reload` で三段の設計と、Reload Alpha の方法を用いた開発用 method delta の準備・適用部品を検討した。単独 CPU fixture で実 delta・compile error・構造変更・warning の拒否／fallback、5回の連続更新、20個の独立 ALC の回収を確認した。既定 skeleton への接続ではない。既存 skeleton の process 交換は5回測定し、条件と値は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md` に残す。

**当時の未完了。** `dev-game.ps1` と skeleton への接続、同一 process の候補交換と安全な状態／入力の移送、失敗時保持、実 Present の段1・2測定、実 GPU／メモリの20回検証、隔離 SDK・NativeAOT 製品の確認は未実施。shader の compile／交換部品は並行する別系統が担当し、この作業では変更していない。engine への merge・push・SDK 公開なし。

## 2026-11-14 続行

公開 SDK 生成ゲームへ作業中 template を反映して `dev-game.ps1` から起動し、既定 rules の HUD 文字列は段1 delta、単純な `StateData` の型・field は段2 ALC 交換を実 Present まで確認した。入力 queue 後の5回は段1 120.87〜282.32 ms、段2 204.02〜350.54 ms。旧段3は 14.46〜14.84秒で、時刻取得方法と CPU 条件に差がある。先行測定も保持した。物理ありの Tick・`Value=37`・physics hash と、交換中に注入した2回の押下／解放の順序、compile・型・Load・候補描画の失敗時保持を実ゲームで確認した。共有違反による最初の host 終了も原本を保持し、要求・応答を再試行する修正を確認した。

同一 process の対応は厳しい安全範囲に限る。入力 bool を条件にした単純な数値 `Step` は段1で扱え、実ゲームで2回の入力により state が37→39になった。任意の呼出しを含む `Step`、一般 method・signature・追加 source は段3であり、一般 C# の hot reload を完成扱いにしない。既定画像 hash と CoreCLR Release の開発部品不在は確認したが、GPU History の内容、修正済み隔離 SDK から標準生成した実ゲームで既定画像一致、段1・2を各5回測定した（段1 179.54〜253.87 ms、段2 194.40〜259.03 ms）。SDK の物理付き生成ゲームでも状態・注入入力・compile／Load／描画準備失敗の旧版保持を、別の既定ゲームで型不一致注入を確認した。同じ隔離 SDK の別ゲームで NativeAOT 製品の self-test と開発部品・Roslyn の代表的な非混入を確認した。20回交換では候補を含む40個の ALC は追加 GC 後に全回収され、GPU 資源79個・81,990,560 bytesは一定だった。直後の最初の GC では1個が残り、managed／private memory の増加も記録しているため長期安定性の証明ではない。作業は `codex/dev-hot-reload`、詳細・全測定・失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md`。engine への merge・push・SDK 公開なし。
