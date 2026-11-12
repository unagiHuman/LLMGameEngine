# 最終検証・ZIP 高速化 進捗

2026-11-11、区切り1を `codex/release-verify-speed` で実施。公開 SDK を使った B コピーと新規ゲームの前後・無変更2回を測定し、B のゲーム独自監査と ZIP 後実行を SDK 側の工程と分離した。明示された Shader cache の per-file 予算と、同一実行中の SDK 全量検査共有を追加した。互換既定・容量診断・試行用 Shader の配布拒否を維持し、破損製品・改変 ZIP を拒否する。

B の無変更2回目 Build は83.58→43.92秒、Cook は30.714→1.382秒。診断修正版の2回とも元の20,886 frame 監査、10視点、UI 9/9、ZIP 展開後確認を通過。Shader package は前後で同一 hash。新規ゲームも修正前後各2回の NativeAOT Build・全検証・ZIP を確認。CPU・GPU lock・並行 Build、cache の warm 条件、NativeAOT 出力差、初回測定の失敗、試作で見つかった容量診断の問題とその修正を[詳細報告](engine-release-verify-speed-stage1/report.md)に記載する。

今回の結果は限定的な Windows 実機確認。B の独自監査時間・画質・60 FPS、全 Target、別 PC と正式配布は未受理。ユーザー指示により branch 内 commit のみで、engine merge・push・SDK 公開なし。

R4 で SDK 入口の文書と統合する。既定の容量・診断・監査は維持し、engine 反映・SDK 公開の結果は共通 root の `artifacts/engine-round2-integration/R4/report.md` を参照。
