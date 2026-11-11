. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk'
$game=Join-Path $root 'artifacts/bs3-new'
Measure-Process 'generate' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'new-game.ps1'),'-Template','browser-surface','-Name','StageThree','-OutputDirectory',$game,'-Dotnet',$dotnet)
