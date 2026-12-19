# macOS（Apple Silicon）対応の進捗

2026-12-19。branch `mac-port`（`engine` の f363fdda から）。Apple M3、macOS 15、.NET SDK 10.0.403、MoltenVK 1.4.2（Homebrew）、Slang 2026.19。

## できたこと

- three.js のゲーム（`Engine.Js.Game`）が、Mac の窓で動く。表示経路は `RendererDevice`（Mac の既定）で、`GameWindow.Handle` は CAMetalLayer。
- 窓と入力：`src/Engine.Platform.Windows/GameWindow.Mac.cs`。窓の大きさはポイント指定で、`Width`／`Height` は `PixelScale` 倍の画素数。メインスレッドが必要。
- 画像（ImageIO）：`src/Engine.Rendering/MacCoreGraphics.cs`。文字（CoreText）：`src/Engine.Js/JsFontOutlines.Mac.cs`、`src/Engine.Assets/WindowsTextRasterizer.Mac.cs`。
- Node が .NET の SIGUSR1（スレッド停止に使用）を奪う問題を、Mac だけ Node の信号処理を止めて回避。

## Mac に限らない修正

`JsWebGl2Host` がページを呼ぶたびに Node-API の実行コンテキストを作り、固定したまま解放していなかった（1 コマ約 33 KB）。ページごとに 1 つを使い回す `JsPageScope.cs` に変更した。NodeApi 0.9.47 の非公開プロパティを `UnsafeAccessor` で使うため、package の更新時は確認が要る。Windows では未確認。

## 確認

- `j9b-check`、`envlight-check`：全件合格（基準は Windows の Chrome の画像）。文字の画は平均差 4.9。Segoe UI・Consolas などが Mac に無く、別の書体になるため。
- 場面 1〜5：成功。今回の変更の前後で画像は同一。Windows の基準との比較はしていない。
- 窓：キー、修飾キー、ドラッグ、右クリック、ホイール、サイズ変更、最小化と復帰、閉じるボタン、Cmd+Q。自プロセス内に送った NSEvent で確認し、人の操作では未確認。
- 開発時の再読み込み：成功、失敗時の旧ページ維持、修正後の成功。
- 速度とメモリ：下の表。

| 項目（確認用ゲーム、2560x1440、3 分、10,784 コマ） | 値 |
| --- | --- |
| フレーム間隔 中央値／p95／p99／最大 | 16.66／17.56／18.22／29.08 ms |
| 強制回収後に残る C# のメモリ | 23 MB で一定（修正前は 40 秒で 104 MB） |
| プロセス全体のメモリ | 45 秒時点 336 MB、165 秒時点 345 MB。微増の原因は未調査 |

## 未対応・未確認

- 変更後の Windows のビルドと動作。
- 音、ゲームパッド、日本語入力（IME）、複数ディスプレイ間の移動。
- ARM64 での決定論、NativeAOT、SDK の配布、開発コンソール、PowerShell の検証スクリプト。
- MoltenVK は Homebrew のものを読む。配布するなら製品に同梱する。

## 手元での再現

確認用のゲームと記録は `artifacts/mac/`、環境設定は `.tools/mac-env.sh`（どちらも git の対象外）。
