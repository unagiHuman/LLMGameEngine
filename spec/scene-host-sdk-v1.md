# 共通Game Host SDK v1

2026-10-21。G7の共通Game Hostを通常binary SDKから使用するための契約。[Host API](game-host-v1.md)を再利用し、`scene-host` template（`scene-host-v1`、schema31）を追加する。SDK manifestのschema1とは別の版。

## 生成とBuild

Sourceでは通常入口 `eng/engine.ps1 sdk build --output <new-sdk>` から出力する。消費側は固定.NET 10.0.403、PowerShell 7、NativeAOT時は既存MSVCを用意する。

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template scene-host -Name MyHost
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyHost
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyHost -Runtime NativeAOT
```

製品DLL／exeへ `<sdk>/shaders <new-output-directory> [--self-test]` を渡す。新しい保存先を必須とし、過去の出力を上書きしない。Source不要の生成・Buildと空cacheは進捗に記録した実確認範囲で扱う。

## 境界

scene-window familyの公開11assemblyを使い、新しいfamilyを増やさない。GameHost／GameFixedStepClockはEngine.Gameplay、WindowsGameHostはEngine.Platform.Windowsにある。Development側の旧時計は同じGameplay時計へ委譲するため、通常SDKのPhysics推移閉包へGameplayも含める。古いSDKのDLLやwrapperを部分的に差し替えない。

descriptorはid・版・TFM／RID、factory `HostGame.Create`、serializer `HostGame`、migration `engine-g7-host-strict`、Source順序、Content空、公開assembly列とShader列を固定する。不正な宣言はgame source出力前に拒否する。Source3fileはHostGame／Png／Program。Source modeは既存ProjectReference、binary modeはSDK内DLLのHintPathだけを使う。SDK内の参照sourcesはBuildへ含めない。

GameHostのdt・catchup・入力batch・epoch・停止復帰・失敗契約を変更しない。例のcheckpointは物理SessionとScoreだけ。F5でfile保存、F9で読み戻した後、Host.Resetで時刻・保留入力を破棄する。UI・Camera・全game ownerの保存を含めない。

## 確認範囲

自己テストは両runtimeで実Window／GPUを使い、明示192000Hz時計で180表示・138更新、0／複数更新・上限超過、入力4回、Pause／focus停止、保存file復元／不正保存保持、近遠・中間・右drag／D移動、通常画像転送0・全資源回収を検査する。実時間60FPS・物理deviceの手操作認証とは区別する。CPU fixtureは共通Hostと旧Development APIの46条件を配布DLLで確認する。

既存29templateの生成file互換と新descriptor拒否は生成器の直接検査で確認する。既存29gameの全Build／全suite再実行の認証ではない。Web／WASM・Hot Reload・Light／LOD／Audio拡張、一般game lifecycle・全game checkpointは残務。
