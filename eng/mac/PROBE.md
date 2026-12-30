# Apple Silicon で js-three の初回試験

macOS 15 を基準に、画面にログインした状態の **arm64 のターミナル**で実行します。Rosetta と SSH は避けてください。NativeAOT と GPU 列挙には使用可能な Xcode Command Line Tools と macOS SDK が必要です。不足時は導入せず、そのまま結果を返してください。

このファイルを含む checkout のルートで、次を **1 回だけ** 実行します。出力先は checkout 外の新規フォルダーです。空きは **12 GB 以上**を目安にしてください。公式の GitHub Releases、Microsoft、NuGet から合計 **約 527 MB** を毎回取得します（再試行分を除く）。

```sh
/bin/sh eng/mac/probe-js-app.sh --out "$HOME/LakeProbe-$(date +%Y%m%d-%H%M%S)" \
    --material <Mac で Cook した material-default のフォルダー>
```

- `--material` は必須です。`eng/ios/build-js-game-package.sh` が使う `JsGameTool cook-material <root> <出力先>` で作れます。エンジンは、その OS の固定 Slang で作った素材だけを受け付けます（同梱の `shaders.zip` の素材は Windows 製）。
- 2 回目からは `--downloads <前回の出力先>/downloads` を足すと、大きさと hash が合うファイルを使い回し、通信をほぼ省けます。

- 開発窓の箱は橙 → 青 → 構文エラー中も青 → 橙の順です。エラーは意図的です。窓を操作せず、製品の窓が順次開閉してコマンドが戻るまで待ってください。途中の失敗後も独立した検査を続けます。
- 専用の .NET 10.0.403、PowerShell 7.6.6、MoltenVK 1.4.2、libnode と空のキャッシュを使います。管理者権限、Homebrew、既設の Node は不要です。署名は ad hoc のみです。鍵の許可やセキュリティ設定の変更は行わず、止まった場合は表示内容を控えてください。公証・結果の自動送信はありません。
- **返すもの** は最初に表示されたフォルダー内の `result.json`、`logs/`（画像・失敗時の原文を含む）、`locks/`（存在する場合）です。絶対パスを含むので共有先に注意してください。ZIP、アプリ、キャッシュやフォルダー全体は不要です。見えた窓の数、色、異常終了や警告も一言添えてください。

終了値 1 は失敗あり、2 は引数・出力先・機種などの問題です。`result.json` の `stages` に `passed`、`failed`、`skipped` と理由が残ります。製品は平置き、通常の ad hoc、Hardened Runtime ＋ JIT 権限付き ad hoc（試験用に library validation も外す）の順に実行ファイルを直接起動します。Finder からの初回起動や一般配布の合否は判定しません。
