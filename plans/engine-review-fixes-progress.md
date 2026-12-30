# エンジンレビュー修正　2026-12-30

優先10件と再現した追加12件を `codex/engine-review-fixes` で修正した。基点は `14044a66`。個別のコミット、再現条件、作者への影響は共通ルートの `artifacts/engine-review-20261230/fixes.md` に記載した。統合、push、SDK 公開は依頼側で行う。

## 主要確認

- Windows で JS 物理を locked build し、CoreCLR の見本で確認した。GPU は共通の札を取得。接触の格納位置再利用、姿勢問い合わせ、初回の刻み、共有形状、前フレームのコピー解放は `node eng/verify-js-bridge.mjs <CoreCLR 見本のフォルダ>` で確認できる。車両44条件も成功した。計測用のビルドで地形の旧版30個の回収を確認した。
- `eng/verify-js-webgl2.mjs` の dom-source、flip、copy-subimage を実 GPU で確認。通常見本の 400×400、3フレームの PNG は基点と同一。実動画のデコード、長時間の性能と画質は対象外。
- `eng/verify-js-watcher.ps1 -Product <CoreCLR 見本のフォルダ>` で占有、改名、通知漏れ、4 MiB 素材の差分確認を行った。開発窓でも占有、削除と復旧、失敗した候補からの復帰を確認した。
- 保存、通信、Web 出力、区画、モジュール、納品の退避復元、空白パスの子プロセスを確認した。NativeAOT と Web は同じ見本の src 目録を照合した。Web の fir は Chrome で両表記と依存を確認した。NativeAOT は公開済みランタイムと変更した梱包処理の組合せ。製品の試遊と速度測定はしていない。
- 実入力のリセットと遷移の保存復元4条件は成功した。GravityGate の既存の記録再生では基点と修正後とも103歩でゴールし、期待値112の検査が失敗する。分岐と保存復元の結果は一致した。期待値は変更せず、ゴール時刻の差の調査を残した。

Mac、iPhone と新ランタイムの NativeAOT は未確認。JavaScriptCore の通信中止は Node 上の模擬通信で確認した。
