# Scene Host game

共通Game Hostを使うWindowsゲーム。64Hzの固定更新を表示頻度から分離し、0更新frameの入力を保留、次の固定stepで一度だけ適用する。ゲーム側のC#はHostGame／Program／PNG writerの3file。binary SDK使用時はエンジンソースをCompileしない。

```powershell
pwsh -File ../EngineSdk/build-game.ps1 -Project .
pwsh -File ../EngineSdk/build-game.ps1 -Project . -Runtime NativeAOT
```

wrapperが示した製品のDLL（CoreCLRは固定dotnetで実行）またはexe（NativeAOT）へ `EngineSdk/shaders new-output-directory` を渡して試遊する。末尾へ `--self-test` を付けると180Presentの自動検証を行う。

Space: 球へImpulse、P: Pause／復帰、F5: 保存file、F9: 同じprocessの保存fileから復元、右drag: 視点、WASD／QE: 移動、F10: 終了。通常は実Stopwatchと実Window入力を使う。self-testは明示時計と対象HWNDへのkey／mouse messageで、0／複数更新・catchup上限、Pause／focus喪失、file復元と不正保存拒否、近遠／マウス回転移動、全資源回収を確認する。

HostGameが物理とScoreのcheckpointを所有し、復元後ProgramがHost.Resetで壁時計・保留入力をrebaseする。Camera／UI／Hostの時間負債を保存する完全なgame checkpointではない。callback失敗はHostをFaultedにし、clientの復旧／復元と明示Resetを必要とする。

このtemplateはWindows x64のCoreCLR／NativeAOT用。Web Host／WASM統合、Hot Reload、Light／LOD／Audio拡張は後続。描画は機能確認用の単純形状でshadowを無効にしており、写実画質・60FPSの認証とは区別する。公開契約はSDK参照sourcesの`spec/game-host-v1.md`と`spec/scene-host-sdk-v1.md`。
