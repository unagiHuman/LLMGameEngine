[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'};$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskCases=@(@('navigation-npc','verify-navigation-npc.ps1'),@('combat','verify-combat.ps1'),@('spawn-wave','verify-spawn-wave.ps1'),@('inventory','verify-inventory.ps1'),@('dialogue','verify-dialogue.ps1'))
$taskShell=(Get-Command pwsh).Source
foreach($taskCase in $taskCases){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskLabel=$taskCase[0]+'-'+$taskRuntime.ToLowerInvariant();$taskOutput=Join-Path $OutputDirectory $taskLabel
    & $taskShell -NoProfile -File (Join-Path $PSScriptRoot $taskCase[1]) -EngineProductRoot (Join-Path $SdkRoot ('lib/scene-window/'+$taskRuntime.ToLowerInvariant())) -OutputDirectory $taskOutput -Runtime $taskRuntime
    if($LASTEXITCODE-ne0){throw ('G6_CPU_FAILED: '+$taskLabel)}
}}
