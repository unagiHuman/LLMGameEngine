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
    # Discovery locator mirrors the pinned binding, resolved against the locator directory.
    $locator=Join-Path $output 'sdk-path.txt'
    $binding=Get-Content -LiteralPath (Join-Path $output 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    [IO.File]::WriteAllText($locator,$binding.binarySdk.sdkRoot,[Text.UTF8Encoding]::new($false))
    $rootGuide=@('', '## Pinned SDK root', '', 'Locate sdk-path.txt by absolute path; the shell working directory does not matter:', '~~~powershell',
        '$locator = Get-Item -LiteralPath "<GAME>/sdk-path.txt"',
        '$sdk = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(), $locator.DirectoryName)',
        '& "$sdk/find-api.ps1" -Type Engine.Physics.PhysicsPreview',
        '& "$sdk/build-game.ps1" -Project $locator.DirectoryName', '~~~',
        'sdk-path.txt mirrors game-sdk-manifest.json.binarySdk.sdkRoot. It discovers the pinned SDK; it does not rebind its manifest/hash.') -join [Environment]::NewLine
    Add-Content -LiteralPath $readme -Value $rootGuide -Encoding utf8
    # README and locator are generation outputs; record their final bytes.
    $manifestPath=Join-Path $output 'game-sdk-manifest.json'
    $generated=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $entry=[pscustomobject]@{path='README.md';sha256=(Get-FileHash -LiteralPath $readme -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $readme).Length}
    $locatorEntry=[pscustomobject]@{path='sdk-path.txt';sha256=(Get-FileHash -LiteralPath $locator -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $locator).Length}
    $generated.files=@(@($generated.files | Where-Object {$_.path -cnotin @('README.md','sdk-path.txt')})+$entry+$locatorEntry | Sort-Object path -CaseSensitive)
    [IO.File]::WriteAllText($manifestPath,($generated | ConvertTo-Json -Depth 32),[Text.UTF8Encoding]::new($false))
    Write-Host "Game created: $output"
}
exit $LASTEXITCODE
