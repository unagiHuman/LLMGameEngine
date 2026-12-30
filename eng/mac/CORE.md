# Apple Silicon 用コアの確認

macOS 15 の画面にログインし、arm64 のターミナルで checkout 直下から実行する。作成機には Git、Xcode Command Line Tools、macOS SDK が必要。目安は空き **8 GB**、**5〜10 分**。初回に Microsoft、GitHub、NuGet から約489 MB を取得する。管理者権限や既設の Node は不要。

段0の2回目の出力先を下の `LakeProbe` に指定する。段0の `candidate/shaders/material-default` が Mac の固定 Slang 2026.19 で Cook 済みであること。別に保管した場合は `--material` にそのフォルダーを渡す。取得物がなければ `--downloads` は省略できる。

```sh
/bin/sh eng/mac/verify-core.sh --out "$HOME/LakeCore-$(date +%Y%m%d-%H%M%S)" \
  --material "$HOME/LakeProbe/candidate/shaders/material-default" --downloads "$HOME/LakeProbe/downloads"
```

表示された出力先は新規で checkout 外に置く。最初の窓で橙 → 青 → 意図的な構文エラー中も青 → 橙、更新で窓が一度開き直る。窓を操作せず終了を待つ。試験専用 HOME から再導入・削除し、ゲームは残す。失敗時も独立した段を続行する。

返すのは **result.json と logs/**（PNG とエラー原本を含む）、窓の様子。絶対パスの共有範囲に注意。終了値 0 はこの確認に成功、1 は失敗あり、2 は引数・機種等の問題。結果の自動送信はない。ZIP と SHA-256 は出力先直下に残る。署名・公証・一般配布用ではない。

別の Mac で試すときは、信頼する配布元の SHA-256 と ZIP を照合して新規フォルダーに展開し、そこで `/bin/sh ./install.sh` を使う。初回は不足する arm64 の .NET SDK 10.0.403、PowerShell 7.6.6、shaderc 2.23.0 を最大約323 MB 取得する。表示された PATH をその端末に設定し、`engine doctor` → `engine new js-three Lake` → `cd Lake` → `engine dev`。作品の README に撮影と停止の例がある。削除は `engine uninstall` で対象を確認して `engine uninstall --yes`。
