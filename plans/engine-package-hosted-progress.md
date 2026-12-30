# Windows 配布 ZIP の点検　2026-12-30

基点は origin/engine の d97224fa。GitHub Actions 52663022202 では SDK 作成中の見本が Vulkan 初期化で停止し、52665128277 は Browser を外して下書きまで成功した。所要時間、容量差、次回確認とログは共通 root の `artifacts/engine-package-hosted/report.md` に記録した。

## 修正と手元の確認

- `surface-sdk` では WindowsDeferred の見本が使う能力だけを宣言する。固定 .NET 10.0.403、WebGpu.Tool の locked Release Build、Slang 2026.19。公開 SDK 61adf98 の固定入力と作業枝の browser-scene を共用し、旧版の通常 Cook、空ファイルを VK_DRIVER_FILES に指定した旧版の失敗と新版の成功を確認した。Scene Alpha も同じ制限下で成功した。
- plan.json と web/ 33 件の SHA-256 が一致。DPV5 は設定と 64 件が一致し、残る color/plan.json は composition.compiledAgainst のみ異なる。scene.json の差は毎回生成する motionIdentity の先頭 ID。実行時の端末照会、ゲーム固有の `surface-game` の端末依存と再利用条件は変更していない。
- 公開済み d97224fa の Browser 入り SDK を新しい配布スクリプトで梱包した。専用の `-InstallDir` と `-NoPath` で導入・再導入、コアのみで js-three 作成、CoreCLR、Web、fir 追加・解除、Windows 製品部品、C# と C# Web の導入、js-three-parts の CoreCLR と `web -Product` を確認した。shaderc はローカルキャッシュを使用。部品の検証は `eng/verify-engine-modules.ps1`、案内は Windows PowerShell 5.1 の導入表示、YAML と各シェルの構文、下書き本文と ZIP 名を照合した。

## 次回

新しい SDK 全体を含む hosted 環境での再実行、GPU での描画・製品検査、Wasm 実行は未確認。既存の下書きは維持した。依頼に従い統合、push、再実行、公開は依頼側が行う。
