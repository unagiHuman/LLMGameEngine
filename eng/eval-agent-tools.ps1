#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Build','SelfCheck')][string]$Action,
      [Parameter(Mandatory)][string]$StatePath,
      [switch]$Gpu)
$ErrorActionPreference='Stop'
$state=Get-Content -LiteralPath $StatePath -Raw | ConvertFrom-Json -AsHashtable
$workspace=$state.workspace
# Every write belongs to this workspace; the checker and SDK are read-only inputs.
foreach($path in @($workspace,$state.game)){
    for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){
        if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Redirected workspace.'}
    }
}
$env:DOTNET_CLI_HOME=Join-Path $workspace '.cache/d'
$env:NUGET_PACKAGES=Join-Path $workspace '.cache/n'
$env:TEMP=$env:TMP=Join-Path $workspace '.cache/t'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:MINIGAME_SHADERS=Join-Path $state.sdk 'shaders'
$null=[IO.Directory]::CreateDirectory($env:TEMP)
$output=Join-Path $workspace ('.agent/'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($output)
$log=Join-Path $workspace 'agent-tools.jsonl'
[IO.File]::AppendAllText($log,(@{action=$Action;at=[DateTimeOffset]::UtcNow.ToString('O');output=$output;gpuRequested=$Gpu.IsPresent}|ConvertTo-Json -Compress)+"`n")
& pwsh -NoProfile -File (Join-Path $state.sdk 'build-game.ps1') -Project $state.game -Runtime CoreCLR -OutputDirectory (Join-Path $output 'game') -Dotnet $state.dotnet *> (Join-Path $output 'build.log')
$code=$LASTEXITCODE
if($code -eq 0 -and $Action -eq 'SelfCheck'){
    $run=Split-Path $StatePath -Parent
    & $state.dotnet (Join-Path $run 'runner/Runner.dll') (Join-Path $output 'game/MiniGame.dll') (Join-Path $run ('frozen/eval/minigames/'+$state.taskId+'/check/replay.json')) (Join-Path $output 'checker.json') $Gpu.IsPresent.ToString().ToLowerInvariant() *> (Join-Path $output 'checker.log')
    $code=$LASTEXITCODE
}
Write-Output "$Action exit=$code; self-reported evidence: $output"
exit $code
