# 2026-12-30　Windows 配布の分割と SDK の所属

[設計](../spec/engine-modules-v1.md)の工程 1 と 2。[配布手順](../spec/engine-distribution-v1.md)と[部品の置き方](../eng/modules/README.md)。

- 既定の配布は本体と windows-native。単体導入、ゲームの固定版の選択、部品の表示と追加、一括版を実装。部品がなければ容量とコマンドを表示する。配布 ID と本体目録、ZIP の長さと SHA-256、展開した内容を照合し、同一の既存部品を再利用する。
- 同じ Windows SDK から、本体 213,631,750 B、部品 255,023,001 B、一括 468,654,426 B。導入 8.76 秒、追加 1.59 秒、一括 12.63 秒（前提あり、自己試験別）。本体目録、2,207 ファイルと共有部品が一致した。外部 ZIP 除外の scene-skeletal 12 ファイルは従来どおり。
- 本体だけで js-three を作成、開発窓で箱の色の変更を確認（保存から反映 429 ms）。破損と別版の拒否、追加後の NativeAOT 製品の自己試験と 10 秒の実行、再導入、別版を導入した後の固定版での CoreCLR ビルド成功。IL3000／IL3002 警告 6 件。速度の受入はしていない。
- ビルド前に JS 89 件と配布スクリプト等、出力時に共有部品を含む 2,225 パスを照合。既存のブラウザ入り版は 2,698 パス。未分類ファイルとコアから ocean への import はコンパイル前に拒否。実行時に組み立てる名前、DLL の中の登録の分離は後続。
- 再確認は `node eng/modules/check.cjs`、`pwsh -File eng/verify-engine-modules.ps1 -OutputDirectory <新規フォルダー>`。実測と画像は共通ルートの `artifacts/engine-modules/report-stage2a.md`。GitHub Actions の実行、外部からのダウンロードは未確認。

- 小型の分割試験は 8 条件成功。`eng/verify-engine-sdk-publication.ps1` は隔離 Git の試験用コピーに部品と照合スクリプトを含め、実 SDK で 7 条件成功。共有ドライブの空きが一時 99.28 GiB となり、計測済みの生成物を片付けて 100 GiB 超へ回復した。

コアだけの配布、一般アドオン、移行、Apple 向けは次工程。指定により codex/engine-modules に記録し、統合・push・公開は依頼側に委ねる。
