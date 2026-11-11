# Build速度改善の進捗

2026-11-11：`codex/build-speed` の区切り2は途中。Shader cacheの明示予算、上限超過diagnostic、作者Build結果のmemory／disk内訳、compiler入口別時間を追加し、B・新規ゲームで主要経路を確認した。Bの明示2 MiB warm Cookは4.235秒、Shader変更→絵は18.818秒（Buildに他系統の重なり）。Slang `-O2` の大きなShaderは21.469秒のうちdownstream 20.96秒。SDK検査の1回化、明示iteration設定と配布拒否、作者Scene分離は未実装。検査・予算を緩めず、理由と失敗／未確認は[区切り2報告](engine-build-speed-stage2/report.md)に記録した。merge・push・SDK公開なし。
