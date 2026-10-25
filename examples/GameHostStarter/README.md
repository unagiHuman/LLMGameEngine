# GameHostStarter

G7の共通Game Hostを使う独立DLL例。ゲームのC#はProgram／HostGame／共有PNG writerの3fileだけで、Engine ProjectReferenceを持たない。通常はStopwatch、self-testでは明示192000Hz時計を使い、64Hz固定更新と表示を分離する。

試遊はcheckout rootから `pwsh -File eng/play-game-host.ps1`。`-Runtime NativeAOT`も対応。Spaceで球へ軽いImpulse、PでPause、F5保存／F9復元、右dragとWASD／QEで自由Camera、F10終了。確認製品を起動し、操作ごとに新しい保存先を作る。

任意の修正後は `eng/verify-game-host-window.ps1 -EngineProductRoot <runtime> -ShadersRoot <shaders> -OutputDirectory <new-directory> [-Runtime NativeAOT]` でBuild／自己テストする。CPUは `eng/verify-game-host.ps1`。NativeAOTには既存MSVC／Windows SDK工具が必要。

HostGameは実PrimitiveSceneの物理、renderer／GPU presenter、日本語UIとゲーム固有checkpointを所有する。client内で全domainを検証した後に復元し、ProgramがHost.Resetで壁時計をrebaseする。Camera・UI・Hostの保留時間はcheckpointに含まない。詳細と確認結果は[進捗](../../plans/instant-game-game-host-progress.md)／[公開契約](../../spec/game-host-v1.md)。
