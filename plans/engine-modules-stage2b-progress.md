# 2026-12-30　コアから始める JS ゲームと追加 ZIP

[設計](../spec/engine-modules-v1.md)の工程3・4のうち Windows の分割配布、ゲームの選択と固定、JS の名前解決を実装。手順は [Quickstart](../eng/binary-sdk/QUICKSTART.md) と [配布](../eng/binary-sdk/docs/distribution.md)。

- 公開 SDK は v1 全部入り。外部向けの分割時に v2 を生成し、単一の固定目録にコアと任意部品のファイルを記載する。既存ツールと同じ相対位置に検査済みのファイルを追加する。未導入の部品は全件不在、導入済みの部品は全件照合。共通 IL は同一内容をコアで一度だけ格納する。C# の制作に例、詳細資料、Slang、Surface Cook を含める。C# Web はブラウザ入りの出力から別送。従来の一括版はブラウザなし。
- 分割版の新規 js-three は engine.modules.json と engine.modules.lock.json を保存。JS の取得は一式、選択はゲームごと。ソースの import を解析して依存を生成し、明示的な追加でだけ選択を変更する。未選択の JS は製品にコピーしない。記録のないゲームは全アドオンを使用できる。DLL 内の5登録は共通。外部配布の ID を版とし、個別更新と自動移行は扱わない。
- コア 102.25 MB、addons 2.56 MB、csharp 118.93 MB、windows-native 255.02 MB、csharp-web 48.52 MB。Windows でコア導入から開発、反映、不足拒否、ocean 追加、Chrome と NativeAOT での描画まで確認。記録なしの sea、moves、cloth は変更前後の PNG 一致。C# の game-three はビルド成功、browser-host は作成まで。画像は機能確認用で、地形の繰り返し、岩の単純な形等を含む画質や速度は未受理。
- 再確認は `pwsh -NoProfile -File eng/verify-engine-modules.ps1 -OutputDirectory <新規フォルダー>`、環境変数 TYPESCRIPT_JS に固定 TypeScript 5.7.3 の絶対パスを指定して `node eng/verify-js-web.mjs`。実測は共通ルートの `artifacts/engine-modules/report-stage2b.md`。実 ZIP の測定後に追加した復元、Web の既存製品照合、再起動は個別に確認。最終版 ZIP の再計測、Mac と iPhone、Wasm 実行、GitHub Actions と外部配信は未確認。
- 動的な import、独自 import map と Worker の全経路の静的診断は未対応。ブラウザの Worker では相対名を使う。残りは実機確認と制作ツールの個別化。C ドライブの空きは試験物の整理後も一時 100 GiB 未満。新規ビルド前に確認する。

作業枝は codex/engine-modules-b。統合・push・SDK 公開は依頼側。
