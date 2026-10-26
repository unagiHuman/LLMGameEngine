# エンジン上限 第2段階 b 進捗

2026-10-27。Material の明示 DeviceBudget ABI、可変 Uniform／Texture／Field、Program、storage Light を実装。旧 preset・既定・旧 ABI と旧保存形式を維持する設計。契約は [Material の DeviceBudget ABI](../spec/material-device-budget-abi-v1.md)。

## 代表確認

- Windows CoreCLR の対象プローブと Live のビルドは各 0 警告・0 エラー。SDK ビルドは確定入力で成功（`artifacts/phase2b-final-sdk-build.log`）。先行実行は途中のソース変更を検出して中断し、失敗原本を保持。
- `artifacts/phase2b-final-gpu2/report.json`：Intel UHD と RTX 4070 Laptop で 58 条件成功。Uniform 64・Texture 8 の独立 CPU 参照、Field 5、Light 64 の照明参照、旧／新 ABI 混在と 11 Program、実 device descriptor 超過、予算拒否時の旧 owner 保持・全回収を確認。Deferred 主描画と独立 layer の Program 9 は JSON 保存復元と旧入口の拒否を確認した。Deferred の 9 Program 実描画はこの fixture の対象外。
- NativeAOT の第1段階 A・B と新 ABI fixture も成功。`artifacts/phase2b-final-aot-gpu/report.json` は両 GPU 58 条件、`artifacts/phase2b-final-aot-restore/report.json` は別 process 復元・全回収。
- `artifacts/phase2b-final-restore2/report.json`：DPV7 と Scene を別 process で復元し、保存前の RTX 画像と一致、資源回収。
- 第1段階 A・B、C、D と第2段階 a の CoreCLR 入口は成功。C は保存119／本体46／A・B79、D Live は12、2a は46条件。A・B の代表画像3枚は基点 `8cafabe` の baseline と byte 一致。
- 33×25 の代表 fixture の forward GPU 時間は Intel 0.275 ms、RTX 0.063 ms。これは単一実行の測定で、通常 Scene の性能非退行や全 frame 60 FPS を認証しない。

## 残る範囲

Deferred 9 Program の実描画、他 Target、画質と時間品質、長期性能は未受理。新 ABI の Light は全件走査なので実 Scene の GPU 費用を確認する。作業ブランチ・統合・公開の結果は共通 root の最終報告に記載する。
