# The `engine` command of an installed SDK (J26). engine.cmd beside it runs this in PowerShell 7.
# It finds the SDK through ..\current.json (written by install.ps1) and forwards to the SDK's scripts:
#   engine new <template> <Name> [folder]   new-game.ps1 (template js-three, js-ecs-fast, game-three, ...)
#   engine dev [start|iterate|stop|...] ...  dev-game.ps1 in the current game folder
#   engine build [...]                       build-game.ps1
#   engine check [...]                       check-game.ps1
#   engine web <folder>                      publish-js-web.ps1: a JS game as a static folder for a browser
#   engine split <file.glb> <folder>         split-world.ps1: one large glTF file into squares that load as the player goes
#   engine bake <kind> <out.json> [...]     bake-effect.ps1: a fire, a smoke or an explosion computed as a fluid, as a film for js/engine/film.js
#   engine effect <file> [...]               view-effect.ps1: one effect of a js-three game alone, as a picture with numbers
#   engine languages [...]                   view-languages.ps1: a js-three game in each of its languages, with the texts that do not fit
#   engine release [...]                     release-game.ps1 -Deliver deliverables (NativeAOT product + 30 s run)
#   engine parts [part] [-Base main]          check-parts.ps1: the borders between the parts of a js-three-parts game
#   engine explain <code or message>        explain-error.ps1: what an error code means and what to do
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
engine web <new folder>                 a js-three game as a folder for a browser (itch.io, any web server)
engine split <file.glb> <new folder>    one large world into squares that load as the player goes (-Size 64)
engine bake <kind> <src\fire.json>     fire, smoke or explosion computed as a fluid into a film (-Wide 1.2 -Tall 1 -Wind .3 -Wild 1 -Seed 2 -Draft)
engine effect <src\effects\fire.js>     one effect alone: a picture at some moments, night and day, with numbers
engine languages                        the game in each of its languages: a picture, and the texts that do not fit (-Click '#options')
engine release                          native product in deliverables\ (needs the Visual Studio C++ tools)
engine dev -Part enemies                one part of a js-three-parts game alone in the window (also: engine dev update -Part hud)
engine parts [enemies -Base main]       js-three-parts: the borders between the parts; with a part, that only it was changed
engine explain JS_FORM_INVALID          what an error code means and what to do (or the whole message in quotes)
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
    try { & (Join-Path $sdk $Script) @positional @named }
    catch {
        [Console]::Error.WriteLine(($_ | Out-String).TrimEnd())
        if ("$_" -cmatch '(?<![A-Z0-9_])[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+(?![A-Za-z0-9_])') { [Console]::Error.WriteLine("What to do: engine explain $($Matches[0])") }
        exit 1
    }
    exit $LASTEXITCODE
}

switch ($verb) {
    'new' {
        if ($positional.Count -ge 1 -and $positional[0] -eq 'list') {
            $templates = Get-ChildItem -LiteralPath (Join-Path $sdk 'templates') -Directory | ForEach-Object { $_.Name } | Sort-Object
            Write-Host 'Main: js-three (three.js in JavaScript). Also: js-three-parts (the same, for several agents at once), js-ecs-fast (many objects), game-three (C#).'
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
    'web' {
        if ($positional.Count -gt 0) { $named['OutputDirectory'] = [IO.Path]::GetFullPath($positional[0]); $positional = @() }
        Set-Default 'Project' '.'
        Invoke-Sdk 'publish-js-web.ps1'
    }
    'split' { Invoke-Sdk 'split-world.ps1' }
    'bake' { Invoke-Sdk 'bake-effect.ps1' }
    'effect' {
        if ($positional.Count -gt 0) { $named['File'] = $positional[0]; $positional = @() }
        Invoke-Sdk 'view-effect.ps1'
    }
    'languages' { Invoke-Sdk 'view-languages.ps1' }
    'parts' { Set-Default 'Project' '.'; Invoke-Sdk 'check-parts.ps1' }
    'check' { Set-Default 'Project' '.'; Invoke-Sdk 'check-game.ps1' }
    'release' {
        Set-Default 'Project' '.'
        $project = [IO.Path]::GetFullPath([string]$named['Project'])
        $manifestPath = Join-Path $project 'game-sdk-manifest.json'
        $gameManifest = if (Test-Path -LiteralPath $manifestPath) { Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json } else { $null }
        if ($gameManifest -and $gameManifest.templateId -like 'js-*' -and -not $named.ContainsKey('OutputDirectory')) {
            # release-game.ps1 delivers C# products (--view, --stats). A JS game's product is its NativeAOT build, checked
            # with --self-test and a short --stats run; deliverables\product is replaced only when both pass.
            $deliver = [IO.Path]::GetFullPath($(if ($named.ContainsKey('Deliver')) { [string]$named['Deliver'] } else { 'deliverables' }), $project)
            # Products may not sit inside the game folder: build beside it (.build\<folder>\release-*), check, then copy.
            $stage = Join-Path (Split-Path -Parent $project) ('.build\' + (Split-Path -Leaf $project) + '\release-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss'))
            # The build hashes the game folder: the log stays beside the product, outside it.
            $log = $stage + '.log'
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $stage)
            $buildArgs = @{ Project = $project; Runtime = 'NativeAOT'; OutputDirectory = $stage }
            if ($record.dotnet -and (Test-Path -LiteralPath $record.dotnet)) { $buildArgs.Dotnet = $record.dotnet }
            Write-Host "Building the native product (NativeAOT)..."
            & (Join-Path $sdk 'build-game.ps1') @buildArgs *> $log
            if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $log -Tail 6 | Write-Host; Write-Host "ENGINE_RELEASE_BUILD_FAILED: see $log. A missing 'Platform linker' means the Visual Studio C++ tools: install.bat -NativeAot." -ForegroundColor Red; exit 1 }
            $exe = Join-Path $stage ($gameManifest.gameName + '.exe')
            Write-Host 'Checking it (--self-test, then 10 seconds of --stats; a window opens)...'
            $test = & $exe --self-test 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0 -or $test -notmatch 'JS_GAME_SELF_TEST PASS') { Write-Host $test; Write-Host "ENGINE_RELEASE_SELF_TEST_FAILED: the product in $stage did not pass --self-test; deliverables\product is unchanged." -ForegroundColor Red; exit 1 }
            $null = New-Item -ItemType Directory -Force -Path $deliver
            $statsPath = Join-Path $deliver 'stats.json'
            $statsText = & $exe --stats $statsPath --seconds 10 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0) { Write-Host $statsText; Write-Host "ENGINE_RELEASE_STATS_FAILED: the product in $stage stopped during --stats; deliverables\product is unchanged." -ForegroundColor Red; exit 1 }
            $product = Join-Path $deliver 'product'
            if (Test-Path -LiteralPath $product) { Remove-Item -LiteralPath $product -Recurse -Force }
            Copy-Item -LiteralPath $stage -Destination $product -Recurse
            Remove-Item -LiteralPath $stage -Recurse -Force
            $pass = @($test -split '\r?\n' | Where-Object { $_ -match 'JS_GAME_SELF_TEST PASS' })[0]
            $stats = Get-Content -LiteralPath $statsPath -Raw | ConvertFrom-Json
            $summary = @($pass.Trim(), "stats: $($stats.frames) frames in 10 s ($($stats.runtime), $($stats.output), $($stats.presentPath)): $statsPath", "product: $product")
            Set-Content -LiteralPath (Join-Path $deliver 'summary.txt') -Value $summary
            # The SDK's delivery receipt: builds then leave deliverables\ out of the game's sources.
            [ordered]@{ receiptKind = 'sdk-delivery-v1'; status = 'passed'; game = $gameManifest.gameName; kind = 'js-nativeaot'; createdUtc = [DateTime]::UtcNow.ToString('o') } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $deliver 'delivery.json')
            Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue
            $summary | Write-Host
            Write-Host "Share the whole product folder; THIRD-PARTY-NOTICES.txt in it lists the parts and their licenses."
            exit 0
        }
        if (-not $named.ContainsKey('OutputDirectory')) { Set-Default 'Deliver' 'deliverables' }
        Invoke-Sdk 'release-game.ps1'
    }
    'explain' {
        if (-not $rest.Count) { Write-Host 'Usage: engine explain <code or message>   e.g. engine explain JS_FORM_INVALID' -ForegroundColor Red; exit 2 }
        & (Join-Path $sdk 'explain-error.ps1') ($rest -join ' ')
        exit $LASTEXITCODE
    }
    'sdk' { Write-Output $sdk; exit 0 }
    'doctor' { & (Join-Path $PSScriptRoot 'install.ps1') -Check -InstallDir $root; exit $LASTEXITCODE }
    'uninstall' { & (Join-Path $PSScriptRoot 'install.ps1') -Uninstall -InstallDir $root @named; exit $LASTEXITCODE }
    { $_ -in 'help', '-h', '--help', '/?' } { Write-Usage; exit 0 }
    default { Write-Host "Unknown command '$verb'." -ForegroundColor Red; Write-Usage; exit 2 }
}
