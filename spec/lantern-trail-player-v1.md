# Lantern Trail Windows Player v1

2026-10-18追補：保存・検証・二作目の共通化は[共通ホストv1](code-game-host-v1.md)を適用する。`--verify-player`は常に一意な検証directoryへ隔離され、`--data`省略でも通常Saveを変更しない。F5／F9の想定内失敗も共通コマンドの拒否応答として返す。

Windows x64／Vulkan対応GPUの通常プレイを、ソース・.NET SDK・Shader compiler・開発cacheから分離する。CoreCLR runtimeを配布物へ含め、NativeAOTを要件にしない。制作モードの`--play/--export`はSource checkout用に保持する。

## 生成

```powershell
pwsh -File eng/publish-lantern-trail.ps1 -OutputDirectory artifacts/lantern-trail/player-build
```

既存の固定Shaderを使う場合は`-ShaderDirectory <a>`を指定する。出力の`player/`を任意の物理directoryへコピーし、`Samples.LanternTrail.Windows.exe`を起動する。既存binary SDKのtree検査・payload inventoryを再利用し、新しい制作SDKを作らない。Source checkout内の新規出力だけを受け付ける。

ビルド時に昼／夜の公開PlanとMaterialをCookし、既存`DevelopmentPipelinePackage`の所有closureへ保存する。256px package契約を変更せず、通常共有表示は既存1920×1080へ展開する。`distribution.manifest.json`は配布DLL／runtime／Contentの相対path・byte数・SHA256を固定する。`content/trail-content.json`は実際のEngine／Game DLL hash、Source fingerprint、各lookのpackage hashを持つ。`source-manifest.json`はビルド時に確定した参照情報で、C# sourceそのものは配布しない。

通常プレイはmanifestと所有packageを読み、制作Session／compilerを生成しない。昼夜は事前Cookされた値だけを切り替え、任意の未Cook設定は`PLAYER_LOOK_NOT_COOKED`で拒否する。任意変更の制作は従来のSourceモードで行う。既存共有GPU表示・入力・lease・revision契約は共通。

## ユーザーデータ

既定の書込先は`%LOCALAPPDATA%/LLMGameEngine/LanternTrail/`。`--player --data <directory>`で指定できる。配置先以下への書込み指定は拒否する。セッションごとのCapture／ログは`runs/<id>/`、Saveは`saves/current.save`。F5で保存、F9で停止して読込。JSONのsave／loadも同じ入口。壊れたSaveはWorldを変更せず拒否する。配置directoryを通常の保存先として使わない。

## 分離確認

`--verify-player --data <test-directory>`は通常のPlayer生成経路で、入力による回収→門→クリア、Save／Restore、Cook0、通常画像転送0、明示Capture、事前Cook候補・取り消しと資源回収を確認する。実施記録は[配布工程](../plans/lantern-trail-delivery-progress.md)。移動した配布物、書込禁止の配置先、空のworking directory、SDKを含まないPATH、存在しないDOTNET_ROOT／NuGet cache、隠したビルド元のsrc/assets/eng/cache/toolsを用いる。Windowsの別OS／別GPUでの受入とは区別する。
