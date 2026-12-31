# Apple Silicon 用コアと追加部品の確認

macOS 15 の画面にログインし、arm64 のターミナルで checkout 直下から実行する。作成機には Git、Xcode Command Line Tools、macOS SDK が必要。変更・欠落・未追跡ファイルのない完全な checkout を使う。更新試験では段1の `5057c7d8` を Git から読み、当時のひな形・導入器・起動スクリプトと今回の DLL で旧版を組み直す。目安は空き **12 GB**、**約10 分**（段3は未測定）。初回に Microsoft、GitHub、NuGet から約527 MB を取得する。管理者権限や既設の Node は不要。

段0の2回目の出力先を下の `LakeProbe` に指定する。段0の `candidate/shaders/material-default` が Mac の固定 Slang 2026.19 で Cook 済みであること。別に保管した場合は `--material` にそのフォルダーを渡す。取得物がなければ `--downloads` は省略できる。

```sh
/bin/sh eng/mac/verify-core.sh --out "$HOME/LakeCore-$(date +%Y%m%d-%H%M%S)" \
  --material "$HOME/LakeProbe/candidate/shaders/material-default" --downloads "$HOME/LakeProbe/downloads"
```

`--downloads` は段1・2の `downloads` でもよい。足りない NativeAOT の3件は約38 MB。任意の `--fresh-install` を末尾に足すと、通常試験に加え別の HOME で既設ツールも取得物も使わず、PowerShell・.NET・shaderc を再取得して新規作成とビルドを試す。追加通信は約323 MB。

表示された出力先は新規で checkout 外に置く。最初の窓で橙 → 青 → 意図的な構文エラー中も青 → 橙、更新で窓が一度開き直る。続く窓で海と物理を確認する。`logs/sea.png` は中央に青緑の水面、`logs/physics.png` は SoftStep で24回進めた高さに緑の箱が出る。窓を操作せず終了を待つ。試験専用 HOME から再導入・削除し、ゲームは残す。使用中の解除、破損 ZIP、中断復旧、共有部品を外した状態からの復元、新旧どちらからの削除も試す。失敗時も独立した段を続行する。`scene` と `js` の時間は result.json の `restoreSeconds` と `buildSeconds`、内訳は `logs/*-build.log` に出る。

段3では物理の窓と同じ JS を使い、初回の `engine release` で製品部品を入れる。署名後の自己検査と10秒の `--stats` 1回、秘密ファイルを明示した再作成の拒否と前の製品の保持、部品の削除・再導入・修復を確認する。試験用 SDK を削除後、空白と日本語のある場所へ移し、最小環境で2回撮影する。`logs/physics.png` と `firstPlay.png` は同じ緑の箱、`resume.png` は保存値を読んで青。`launch.png` は LaunchServices（`open -n -W`）経由。Finder の人手の確認や別の Mac での配布確認は含まない。

返すのは **result.json と logs/**（PNG とエラー原本を含む）、窓の様子。絶対パスの共有範囲に注意。終了値 0 はこの確認に成功、1 は失敗あり、2 は引数・機種等の問題。結果の自動送信はない。ZIP と SHA-256 は出力先直下に残る。製品は手元用の ad hoc 署名まで。公証・一般配布は対象外。

別の Mac で試すときは、信頼する配布元の SHA-256 と ZIP を照合して新規フォルダーに展開し、そこで `/bin/sh ./install.sh` を使う。初回は不足する arm64 の .NET SDK 10.0.403、PowerShell 7.6.6、shaderc 2.23.0 を最大約323 MB 取得する。表示された PATH をその端末に設定し、`engine doctor` → `engine new js-three Lake` → `cd Lake` → `engine dev`。作品で `engine modules list` → `engine add ocean`。`addons-<id>-macos-arm64.zip` は展開せずに導入元かその親に置く。別の場所は `--source` でフォルダーか ZIP を指定する。海を置く例は [sea.js](core/sea.js)（初期ページの `scene.add(ground);` と置換し、描画直前に `sea.update(time / 1000);`）。部品を変更したら `engine dev update`。作品の README に撮影と停止の例がある。[製品の設定](core/README.md)と同じ版の `macos-arm64-<id>.zip` を使い、`engine release` で作成する。削除は `engine uninstall` で対象を確認して `engine uninstall --yes`。

## iPhone 用の部品も試す

作業場が最新のコミットで、変更も未追跡のファイルもない状態で、先に部品を作る。`verify-core.sh` に `--ios-parts` で渡すと、`ios-arm64-<id>.zip` を作り、追加・修復・削除と、署名なしのアプリの組み立てまで試す。iPhone には触れない。Xcode 26.3 で確認した。

```sh
eng/ios/module/build-player.sh <新しいフォルダー>
/bin/sh eng/mac/verify-core.sh --out <新しいフォルダー> --material <material-default> --ios-parts <部品のフォルダー>
```

署名と実機の確認は[作る側の手順](../ios/module/README.md)。
