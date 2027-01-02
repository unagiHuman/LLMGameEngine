#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development','scene-game','scene-window','scene-ui','scene-audio','scene-events','scene-kit','scene-flow','scene-camera','scene-tween','scene-sprite','scene-flipbook','scene-physics2d','scene-tilemap','scene-skeletal','scene-animation-mixer','scene-animation-state','scene-navigation-npc','scene-combat','scene-spawn-wave','scene-inventory','scene-dialogue','scene-host','game-skeleton','game-three','browser-host','browser-scene','browser-surface','js-three','js-three-parts','js-ecs','js-ecs-fast')][string]$Template='game-skeleton',
      [string]$Name,[string]$OutputDirectory,[string]$Dotnet,[switch]$Physics)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
if(($Template -like 'browser-*') -and (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk.json') -Raw | ConvertFrom-Json).browser -eq $false){
    throw 'SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。'
}
if([string]::IsNullOrWhiteSpace($Name)){throw 'Specify -Name for the new game.'}
$newClock=[Diagnostics.Stopwatch]::StartNew()
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
if($Physics -and $Template -cne 'game-skeleton'){throw 'SDK_PHYSICS_TEMPLATE: -Physics requires game-skeleton'}
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
if(-not $OutputDirectory){$OutputDirectory=Join-Path (Get-Location).Path $Name}
$output=Resolve-SdkPath $OutputDirectory
if(-not $PSBoundParameters.ContainsKey('Dotnet')){
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
}
if([IO.File]::Exists((Join-Path $sdk 'modules.json')) -and !(Test-Path -LiteralPath (Join-Path $sdk "templates/$Template"))){
    $pack=if($Template -like 'js-*'){'addons'}elseif($Template -like 'browser-*'){'csharp-web'}else{'csharp'}
    throw "SDK_MODULE_MISSING: $Template requires engine modules add $pack"
}
$generatorOutput=@(& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --binarySdk $sdk --template (Join-Path $sdk ('templates/'+$Template)) --name $Name --output $output *>&1)
$generatorExit=$LASTEXITCODE
if($generatorExit -eq 0){
    if($Template -eq 'js-three' -and [IO.File]::Exists((Join-Path $sdk 'modules.json'))){
        . (Join-Path $sdk 'game-modules.ps1')
        $null=Get-GameModules $output (Get-ModuleCatalog $sdk) -Create
    }
    . (Join-Path $sdk 'command-output.ps1')
    $log=Join-Path $output '.cache/new-game.log'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($log))
    [IO.File]::WriteAllLines($log,[string[]]$generatorOutput)
    if($Physics){
        $shell=Join-Path $output 'GameShell.cs'
        [IO.File]::WriteAllText($shell,([IO.File]::ReadAllText($shell).Replace('public static bool PhysicsEnabled => false;','public static bool PhysicsEnabled => true;')),[Text.UTF8Encoding]::new($false))
    }
    $readme=Join-Path $output 'README.md'
    $quickstart=(Join-Path $sdk 'QUICKSTART.md').Replace('\','/')
    $readmeBody=if(Test-Path -LiteralPath $readme -PathType Leaf){[IO.File]::ReadAllText($readme)}else{''}
    [IO.File]::WriteAllText($readme,("[Start here: QUICKSTART]("+$quickstart+")"+[Environment]::NewLine+[Environment]::NewLine+$readmeBody),[Text.UTF8Encoding]::new($false))
    # Discovery locator mirrors the pinned binding, resolved against the locator directory.
    $locator=Join-Path $output 'sdk-path.txt'
    $binding=Get-Content -LiteralPath (Join-Path $output 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    [IO.File]::WriteAllText($locator,$binding.binarySdk.sdkRoot,[Text.UTF8Encoding]::new($false))
    [IO.File]::Copy((Join-Path $sdk 'check.ps1'),(Join-Path $output 'check.ps1'),$false)
    $rules=Join-Path $sdk 'templates/js-three/AGENTS.md'
    if($Template -cin @('js-three','js-three-parts') -and [IO.File]::Exists($rules)){
        [IO.File]::Copy($rules,(Join-Path $output 'AGENTS.md'),$false)
        [IO.File]::WriteAllText((Join-Path $output 'CLAUDE.md'),"@AGENTS.md`n",[Text.UTF8Encoding]::new($false))
    }
    if($Template -ceq 'game-skeleton'){
        $agentPath=Join-Path $output 'AGENTS.md'
        $agentText=@'
# Game development

For Three.js concepts see the pinned SDK `docs/threejs-map.md` or use `find-api.ps1 -ThreeJs MeshStandardMaterial`.

Register the scene in `SetupScene` and apply changed values in `UpdateScene`. For many static copies, start with `find-api.ps1 -ThreeJs InstancedMesh` and its `RetainedInstanceSet` example. Use `find-api.ps1 -Query 'draw calls'` for the performance guide. Existing rules can keep `Describe` as a compatibility entry point.

Edit GameRules.cs for game logic and scene composition. For local C# edits, resolve the pinned SDK from sdk-path.txt and use its dev-game.ps1 before a full rebuild; see README.md and the SDK docs/fast-edit-and-delivery.md for the session protocol, state transfer, explicit reset and limits. AuthorShaders modules can be exchanged in the development session. build-game and release-game Cook both modules with the Standard profile and include only cooked packages in the product. Regenerate older hosts with the new SDK. Keep normal Build, validation and delivery checks for release.

Root work/ and reference/ are for working and reference files only: game execution, Build and Cook must not read them, and the development session excludes them from inputs.
'@
        $agentBytes=[Text.UTF8Encoding]::new($false).GetBytes($agentText)
        $agentFile=[IO.File]::Open($agentPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$agentFile.Write($agentBytes,0,$agentBytes.Length)}finally{$agentFile.Dispose()}
    }
    # README, check entry and locator are generation outputs; record their final bytes.
    $manifestPath=Join-Path $output 'game-sdk-manifest.json'
    $generated=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $entry=[pscustomobject]@{path='README.md';sha256=(Get-FileHash -LiteralPath $readme -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $readme).Length}
    $locatorEntry=[pscustomobject]@{path='sdk-path.txt';sha256=(Get-FileHash -LiteralPath $locator -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $locator).Length}
    $checkEntry=[pscustomobject]@{path='check.ps1';sha256=(Get-FileHash -LiteralPath (Join-Path $output 'check.ps1') -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath (Join-Path $output 'check.ps1')).Length}
    $generated.files=@(@($generated.files | Where-Object {$_.path -cnotin @('README.md','sdk-path.txt')})+$entry+$locatorEntry+$checkEntry | Sort-Object path -CaseSensitive)
    if($Template -ceq 'game-skeleton'){
        $agentEntry=[pscustomobject]@{path='AGENTS.md';sha256=(Get-FileHash -LiteralPath $agentPath -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $agentPath).Length}
        $generated.files=@($generated.files+$agentEntry | Sort-Object path -CaseSensitive)
    }
    if($Physics){
        $shellEntry=$generated.files | Where-Object path -CEQ 'GameShell.cs'
        $shellEntry.sha256=(Get-FileHash -LiteralPath $shell -Algorithm SHA256).Hash.ToLowerInvariant();$shellEntry.bytes=(Get-Item $shell).Length
    }
    [IO.File]::WriteAllText($manifestPath,($generated | ConvertTo-Json -Depth 32),[Text.UTF8Encoding]::new($false))
    [IO.File]::AppendAllText($log,"Game created: $output"+[Environment]::NewLine)
    Write-SdkCommandSummary $log $newClock
    Write-Host "Game created: $output"
}else{
    $generatorOutput | ForEach-Object { Write-Host $_ }
}
exit $generatorExit
