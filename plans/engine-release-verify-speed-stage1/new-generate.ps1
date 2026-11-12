. "$PSScriptRoot/common.ps1"
$game="$root/artifacts/rv-new"
Measure-Process 'new-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Template','browser-surface','-Name','ReleaseVerify','-OutputDirectory',$game,'-Dotnet',$dotnet)
