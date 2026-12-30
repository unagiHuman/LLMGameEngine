# ios-arm64 の部品（作る側）

利用者の手順は[ゲームの README](../../mac/core/README.md)の「iPhone app」、決めたことは[仕様](../../../spec/engine-ios-module-v1.md)。

- `build-player.sh <新しいフォルダー>`：Xcode と iOS 用 .NET（`eng/ios/setup.sh`）のある Mac で、端末側の部品と Mac 側の道具を作る。依存の版を変えた時だけ `--update-lock`。
- `eng/mac/verify-core.sh … --ios-parts <そのフォルダー>`：同じコミットの Mac 版 SDK と一緒に `ios-arm64-<id>.zip` を作り、ソースを使わずに試す。
- `Program.cs`・`Player.csproj`・`Info.plist`：全ゲーム共通のアプリ。ゲームは `js-game/` のデータ。
- `ios.ps1`：利用者の Mac で動く本体。場面の収集と再走、リンク、署名、端末への導入。

試験用の環境には署名の鍵がないので、署名と実機は手で確かめる。

1. 表示された出力先の `unpacked` から普通に導入し、`engine new js-three Lake` で作る。
2. `engine release -Target ios-arm64 -Run`。`iPhone: started, PLAYER_OK …` が出て、iPhone に絵が出ること。
3. 指の操作、音、ホームに戻って復帰、保存、上書き後の保存を見る。
