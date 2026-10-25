#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development','scene-game','scene-window','scene-ui','scene-audio','scene-events','scene-kit','scene-flow','scene-camera','scene-tween','scene-sprite','scene-flipbook','scene-physics2d','scene-tilemap','scene-skeletal','scene-animation-mixer','scene-animation-state','scene-navigation-npc','scene-combat','scene-spawn-wave','scene-inventory','scene-dialogue','scene-host','browser-host','browser-scene','browser-surface')][string]$Template='gravity-gate-development',
      [Parameter(Mandatory)][string]$Name,[string]$OutputDirectory,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
if(-not $OutputDirectory){$OutputDirectory=Join-Path (Get-Location).Path $Name}
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(-not $PSBoundParameters.ContainsKey('Dotnet')){
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
}
& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --binarySdk $sdk --template (Join-Path $sdk ('templates/'+$Template)) --name $Name --output $output
if($LASTEXITCODE -eq 0){
    $readme=Join-Path $output 'README.md'
    $stateExample=Join-Path $sdk 'examples/state-checkpoint/README.md'
    $startGuide=Join-Path $sdk 'docs/getting-started.md'
    Add-Content -LiteralPath $readme -Value ("`n## State and checkpoints`n`n[Generic Step → display → Inspect → Save/Load example]("+$stateExample.Replace('\','/')+"). [Getting started]("+$startGuide.Replace('\','/')+"). Use the pinned SDK find-api.ps1 to search a type or diagnostic.`n") -Encoding utf8
    Add-Content -LiteralPath $readme -Value ("`n## Launch`n`nUse PowerShell 7: & '"+(Join-Path $sdk 'run-game.ps1')+"' -Project .`nFor a bounded check add -Smoke -Frames 120 -Keys '0:w;30:-'.`nThe launcher builds a new product generation and uses the fixed .NET 10.0.401 host and SDK shaders. If PATH dotnet reports a missing runtime / SDK, use this launcher or -Dotnet <fixed dotnet.exe>; changing global.json or the pinned SDK is unnecessary.`n") -Encoding utf8
    # README is part of generation, so record the bytes after adding launch instructions.
    $manifestPath=Join-Path $output 'game-sdk-manifest.json'
    $generated=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $entry=[pscustomobject]@{path='README.md';sha256=(Get-FileHash -LiteralPath $readme -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $readme).Length}
    $generated.files=@(@($generated.files | Where-Object path -CNE 'README.md')+$entry | Sort-Object path -CaseSensitive)
    [IO.File]::WriteAllText($manifestPath,($generated | ConvertTo-Json -Depth 32),[Text.UTF8Encoding]::new($false))
    Write-Host "Game created: $output"
}
exit $LASTEXITCODE
