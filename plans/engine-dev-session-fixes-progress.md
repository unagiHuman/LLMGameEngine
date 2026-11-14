# 開発 session の不具合修正（2026-11-15）

作業指示は [engine-dev-session-fixes-workorder](engine-dev-session-fixes-workorder.md)。初回 run の未完了記録と再開後の実測・失敗原本・最終的な統合／公開結果は、共通 root の `artifacts/engine-dev-session/fixes/report.md` を参照する。

## 変更

- skeleton のルート直下 `work/` と `reference/` を作業用として予約し、開発入力から除外する。両ディレクトリ内のファイル変更は通知し、それ以外のファイルは従来どおり入力に数える。動的 C# と既定の MSBuild glob からも予約フォルダを除外し、生成文書に利用上の制約を記載した。
- Material と post を同時に変更した場合、両 module と GPU pipeline を準備し、両候補を組み合わせた private renderer の有限性を含めて検査する。確定前の失敗時は候補を破棄し、成功時は両方を確定した後に旧 pipeline を解放する。交換後の資源記録も解放後に取得する。開発専用処理を通常製品・NativeAOT から除く。
- iteration Shader の正常な開発状態は `GAME_SHADER_ITERATION_ACTIVE` を通常出力へ出し、候補 process の stderr を保存して失敗結果に例外型・message・stack 先頭を含める。旧 host の同時変更は明示診断付き process 交換を維持する。作者 Shader の製品 Cook 未対応は生成 README／AGENTS に記載した。
- 診断索引の不整合を直し、対応する既存コードを維持した。Shader と C# の同時変更は従来どおり process 交換とし、理由を結果に残す。

## 代表確認

`hr-fix-check` の実 GPU session で、作業画像＋Material、画像のみ、両 Shader 同時、壊した post、修復、GameRules、新規 C# を順に確認。全操作で旧 PID を維持し、失敗は module 名付きで拒否、後続の修復に成功した。混在変更時の候補クラッシュを再現し、型・コード・message・stack を記録した。`SHADER_NATIVE_BOUNDS` の既存の括弧上限は変更していない。

最終候補 DLL と checkout の修正済み session script を使った別の実 GPU session では `work/bin/` と `reference/obj/` の変更通知、両 Shader の同時交換・失敗保持・復帰を確認。両 session の終了時、renderer 185/185、presenter 23/23、handle 9/9 を回収した。方針ファイル付き SDK コピーでは cold-restart と旧 process の終了コード 0 を確認した。

SDK の完全性検査、診断索引・文書検査、`eng/verify-game-skeleton.ps1`、CoreCLR／NativeAOT 製品 Build、作者 Shader と iteration 製品の拒否を確認。無効な C# を `work/`、Shader 風ファイルを `reference/` に置いた製品 Build も成功し、既定画像は `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` と一致した。実行ごとの時間・CPU 負荷・重い process・GPU lock と失敗原本は上記の専用報告を参照。

対象は skeleton の開発 session と代表 Windows 実 GPU。作者 Shader の製品 Cook は引き続き未対応で、長期安定性、他 Target、組合せ交換処理だけの GPU 時間は未測定。実測の frame 統計を全 frame 60 FPS の受理としない。
