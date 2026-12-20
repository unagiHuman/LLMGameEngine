# The `engine` command of an installed SDK (J26). engine.cmd beside it runs this in PowerShell 7.
# It finds the SDK through ..\current.json (written by install.ps1) and forwards to the SDK's scripts:
#   engine new <template> <Name> [folder]   new-game.ps1 (template js-three, js-ecs-fast, game-three, ...)
#   engine dev [start|iterate|stop|...] ...  dev-game.ps1 in the current game folder
#   engine build [...]                       build-game.ps1
#   engine check [...]                       check-game.ps1
#   engine release [...]                     release-game.ps1 -Deliver deliverables (NativeAOT product + 30 s run)
#   engine sdk | doctor | uninstall | help
# Options after the verb go to the script unchanged (-Capture shot.png, -Runtime NativeAOT, ...).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$recordPath = Join-Path $root 'current.json'
function Write-Usage {
    @'
engine new <template> <Name> [folder]   make a game (templates: js-three, js-ecs-fast, game-three; engine new list)
engine dev                              open the game in a development window; saving src\*.js reloads it
engine dev iterate -Capture shot.png    reload and save a picture
engine dev stop                         close the development window
engine build [-Runtime NativeAOT]       build the game into a folder
engine check -Gpu                       build and run the game's self-check
engine release                          native product in deliverables\ (needs the Visual Studio C++ tools)
engine sdk                              print the SDK folder
engine doctor                           check this PC again (PowerShell, .NET, Vulkan)
engine uninstall                        remove the SDK
Run these in the game folder. Guide: <sdk>\QUICKSTART.md
'@ | Write-Host
}
if (-not (Test-Path -LiteralPath $recordPath)) { Write-Host "ENGINE_NOT_INSTALLED: $recordPath is missing. Next: run install.bat from the downloaded package." -ForegroundColor Red; exit 1 }
$record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json
$sdk = $record.sdk
if (-not (Test-Path -LiteralPath (Join-Path $sdk 'binary-sdk.json'))) { Write-Host "ENGINE_SDK_MISSING: $sdk is gone. Next: run install.bat again." -ForegroundColor Red; exit 1 }
if ($record.dotnet -and (Test-Path -LiteralPath $record.dotnet)) {
    $env:DOTNET_ROOT = Split-Path -Parent $record.dotnet
    if (-not (($env:PATH -split ';') -contains $env:DOTNET_ROOT)) { $env:PATH = $env:DOTNET_ROOT + ';' + $env:PATH }
}
if (-not $env:DOTNET_CLI_TELEMETRY_OPTOUT) { $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1' }

if ($args.Count -eq 0) { Write-Usage; exit 0 }
$verb = ([string]$args[0]).ToLowerInvariant()
$rest = @($args | Select-Object -Skip 1)
# Split the remaining words into positional values and -Name [value] pairs for splatting.
$named = @{}
$positional = @()
for ($i = 0; $i -lt $rest.Count; $i++) {
    $word = [string]$rest[$i]
    if ($word -match '^-([A-Za-z]\w*)(:(.*))?$') {
        $name = $Matches[1]
        if ($Matches[2]) { $named[$name] = $Matches[3] }
        elseif ($i + 1 -lt $rest.Count -and -not ([string]$rest[$i + 1] -match '^-[A-Za-z]')) { $named[$name] = [string]$rest[$i + 1]; $i++ }
        else { $named[$name] = $true }
    } else { $positional += $word }
}
function Set-Default([string]$Name, $Value) { if (-not $named.ContainsKey($Name)) { $named[$Name] = $Value } }
function Invoke-Sdk([string]$Script) {
    if ($record.dotnet -and (Test-Path -LiteralPath $record.dotnet)) { Set-Default 'Dotnet' $record.dotnet }
    & (Join-Path $sdk $Script) @positional @named
    exit $LASTEXITCODE
}

switch ($verb) {
    'new' {
        if ($positional.Count -ge 1 -and $positional[0] -eq 'list') {
            $templates = Get-ChildItem -LiteralPath (Join-Path $sdk 'templates') -Directory | ForEach-Object { $_.Name } | Sort-Object
            Write-Host 'Main: js-three (three.js in JavaScript). Also: js-ecs-fast (many objects), game-three (C#).'
            Write-Host ('All: ' + ($templates -join ', '))
            exit 0
        }
        if ($positional.Count -lt 2) { Write-Host 'Usage: engine new <template> <Name> [folder]   e.g. engine new js-three MyGame C:\games\MyGame' -ForegroundColor Red; exit 2 }
        $template = $positional[0]; $gameName = $positional[1]
        $folder = $(if ($positional.Count -ge 3) { $positional[2] } else { Join-Path (Get-Location) $gameName })
        $folder = [IO.Path]::GetFullPath($folder)
        if ($folder.Length -gt 80) { Write-Host "ENGINE_GAME_PATH_LONG: $folder is $($folder.Length) characters; builds pass Windows' 260-character limit under long folders. Next: use a short folder such as C:\games\$gameName." -ForegroundColor Red; exit 2 }
        $positional = @()
        $named['Template'] = $template; $named['Name'] = $gameName; $named['OutputDirectory'] = $folder
        Invoke-Sdk 'new-game.ps1'
    }
    'dev' {
        if ($positional.Count -eq 0 -or $positional[0] -like '-*') { $positional = @('start') + $positional }
        Set-Default 'Project' '.'
        Invoke-Sdk 'dev-game.ps1'
    }
    'build' { Set-Default 'Project' '.'; Invoke-Sdk 'build-game.ps1' }
    'check' { Set-Default 'Project' '.'; Invoke-Sdk 'check-game.ps1' }
    'release' {
        Set-Default 'Project' '.'
        if (-not $named.ContainsKey('OutputDirectory')) { Set-Default 'Deliver' 'deliverables' }
        Invoke-Sdk 'release-game.ps1'
    }
    'sdk' { Write-Output $sdk; exit 0 }
    'doctor' { & (Join-Path $PSScriptRoot 'install.ps1') -Check -InstallDir $root; exit $LASTEXITCODE }
    'uninstall' { & (Join-Path $PSScriptRoot 'install.ps1') -Uninstall -InstallDir $root @named; exit $LASTEXITCODE }
    { $_ -in 'help', '-h', '--help', '/?' } { Write-Usage; exit 0 }
    default { Write-Host "Unknown command '$verb'." -ForegroundColor Red; Write-Usage; exit 2 }
}
