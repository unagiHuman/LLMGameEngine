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

## main（72ee99d4、J21・J21b・J22）の取り込み

- J21（コマ N の記録・表示をコマ N+1 の JS と重ねる）：macOS の窓とイベントはメインスレッド専用なので、Mac では窓をメインスレッドに残し、描画器と表示だけを表示スレッドに置く。Windows は main と同じ配置。
- J22（Web Audio）：`Audio/WebAudioIo.Mac.cs`。出力は AudioQueue、MP3・AAC・M4A の復号は AudioToolbox。
- 確認：上の画像検査と場面 1〜5（画像は取り込み前と同一）、窓の入力、再読み込み、js-ecs の自己検査。音は WAV・M4A・AAC・MP3 の復号と、装置へ渡した波形（440 Hz）。耳での確認はしていない。
- 速度（同じゲーム、2560x1440、40 秒、2,388 コマ）：中央値 16.64、p99 18.39、最大 23.63 ms。画面の更新待ちで 60 fps に揃うので、重ねる効果はこの軽いゲームでは測れていない。強制回収後の C# のメモリは 32 MB で一定。

## 未対応・未確認

- 変更後の Windows のビルドと動作。
- 音の出力先の切り替え（再生中のイヤホン抜き差しなど）、ゲームパッド、日本語入力（IME）、複数ディスプレイ間の移動。
- ARM64 での決定論、NativeAOT、SDK の配布、開発コンソール、PowerShell の検証スクリプト。
- MoltenVK は Homebrew のものを読む。配布するなら製品に同梱する。

## 手元での再現

確認用のゲームと記録は `artifacts/mac/`、環境設定は `.tools/mac-env.sh`（どちらも git の対象外）。

## 2026-12-21：手作りの Mac 用 SDK に JS の追加の DLL を足す

- Mac 側から、手作りの Mac 用 SDK に `Engine.Js.Offload` が無く、変換済み C#（`offload/`）を持つゲームが build できないと報告があった。engine の SDK の作成（`eng/private/sdk-*.ps1`）は win-x64 だけで、Mac 用 SDK は手作業で作っているため。
- `eng/mac/sdk-add-js-extras.sh <EngineSdk>` を足した。`sdk-fast-soft.ps1` が Windows で `lib/js` に入れる DLL（Engine.Js.Offload、Engine.Js.Physics、SoftStep、Engine.Js.Ecs.Fast、Engine.Simulation.Fast、Engine.Numerics.Deterministic）のうち、SDK に無い物だけを osx-arm64 で、その SDK の `lib/scene-window/coreclr` に対して build し、`lib/js/coreclr` と `lib/js/nativeaot` に写す。`--all` で全部を作り直す。
- osx-arm64 の SDK 用 lock は repository に無いので、restore は lock を固定せず、lock は一時の build フォルダーに書く（`src/` は書き換えない）。
- 確認（Windows）：Offload を抜いた SDK の写しに `--rid win-x64` で実行し、Offload だけが作られ、xml は公開 SDK と同じ byte。2 回目は「足りない物は無い」で終了。`src/` に差分なし。Mac での実行と、変換済み C# を戻したゲームの build・自己確認は Mac 側で行う。
- 残り：Mac 用 SDK を engine の手順で作る事（`sdk-fast-soft.ps1` 等の `win-x64` 固定、osx-arm64 の SDK 用 lock）。
