# Apple Silicon 用 js-three コア 段1（2026-12-30）

[手順](../eng/mac/CORE.md) ／ [設計](../spec/engine-mac-module-v1.md)。段0の Mac 担当報告を受けて作成。段1は Windows での実装確認まで。Mac 実行・正式受入は残る。

- `eng/mac/verify-core.sh` から段0の固定取得表、ビルド、デバイス列挙、PNG 判定を利用。製品用の3件を除く。共有11＋入口1、共有 IL を参照する JS 4、ゲーム1 の専用 lock を採用した。工場で Mac 製 material-default を検査し、標準ゲームでエンジンの読み込みも通してから ZIP を書く。ほかの固定 SPIR-V は段0の同一 fixture。
- `eng/mac/core/` で配布 v2 の Mac 専用組を生成。開発は osx-arm64-dev、部品は macos-arm64、JS は libnode、実行時コンパイルは shaderc。部品の pin はコアの対象記述。製品部品の取得や実行は提供しない。開発専用で IL の重複はなく links は空。実装上の生成器は PowerShell と固定テンプレート。Windows の C# 生成器、配布スクリプトと workflow を変更していない。
- インストールは外箱の目録・内側 ZIP・個々のファイルを照合し、排他下で同じ版を再利用する。新規と既存で SDK の選択を分けた。生成先と current は最後に確定。ゲームのローカル feed だけを使い、依存・SDK・固定ファイルの書換を検出する。開発窓は JsDevWatcher の世代、PID と開始時刻、PNG の応答、正常終了を確認する。
- Windows の模擬試験では実際の Mac 用入力がない2点（GPU 列挙実行ファイル、Mac 製 material-default）を代用品にして ZIP の構造を検査した。日本語・空白パス、ローカル復元、15 DLL と3 dylib、再導入・削除とゲーム保持、拒否12条件を確認。初回の Windows パス長超過をキャッシュ鍵の短縮で修正した。共有処理の Windows 既定宣言・lock は同じバイト。既存 v2 の ocean の解決も同一。全 Windows SDK・ZIP の再生成は行っていない。
- 段0の警告は [MoltenVK 1.4.2 の出力設定](https://github.com/KhronosGroup/MoltenVK/blob/v1.4.2/MoltenVK/MoltenVK/GPUObjects/MVKPipeline.mm#L1794-L1837) がブレンド非対応形式で有効フラグを問わず出す。Forward の ID 出力と初期の色・UI 2本に整合する。終了時の [Metal 確保量](https://github.com/KhronosGroup/MoltenVK/blob/v1.4.2/MoltenVK/MoltenVK/GPUObjects/MVKDevice.mm#L3486-L3494) は Renderer 破棄後で窓の破棄前。表示バッファが候補だが所有者や漏れは未特定。描画変更なし。
- 次は Mac で手順を実行し、別環境で初回導入・実入力を確認する。第三者表示の配布審査、追加部品、製品・署名、公証、iPhone は別工程。Windows 記録は共通 root の `artifacts/engine-mac-module/report-stage1.md`。
