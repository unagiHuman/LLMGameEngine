# The `engine` command of an installed SDK (J26). engine.cmd beside it runs this in PowerShell 7.
# New games use current.json. Existing games pin a build in this installation.
#   engine new <template> <Name> [folder]   new-game.ps1 (template js-three, js-ecs-fast, game-three, ...)
#   engine dev [start|iterate|stop|...] ...  dev-game.ps1 in the current game folder
#   engine build [...]                       build-game.ps1
#   engine check [...]                       check-game.ps1
#   engine web <folder>                      publish-js-web.ps1: a JS game as a static folder for a browser
#   engine split <file.glb> <folder>         split-world.ps1: one large glTF file into squares that load as the player goes
#   engine bake <kind> <out.json> [...]     bake-effect.ps1: a fire, a smoke or an explosion computed as a fluid, as a film for js/engine/film.js
#   engine effect <file> [...]               view-effect.ps1: one effect of a js-three game alone, as a picture with numbers
#   engine model <file> [...]                view-model.ps1: turn a model or save a sheet of poses
#   engine languages [...]                   view-languages.ps1: a js-three game in each of its languages, with the texts that do not fit
#   engine release [...]                     release-game.ps1 -Deliver deliverables (NativeAOT product + 30 s run)
#   engine parts [part] [-Base main]          check-parts.ps1: the borders between the parts of a js-three-parts game
#   engine explain <code or message>        explain-error.ps1: what an error code means and what to do
#   engine sdk | doctor | uninstall | help
# Options after the verb go to the script unchanged (-Capture shot.png, -Runtime NativeAOT, ...).
$ErrorActionPreference = 'Stop'
trap { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
$root = Split-Path -Parent $PSScriptRoot
$recordPath = Join-Path $root 'current.json'
function Write-Usage {
    @'
engine new <template> <Name> [folder]   make a game (templates: js-three, js-ecs-fast, game-three; engine new list)
engine dev                              open the game in a development window; saving src\*.js reloads it
engine dev iterate -Capture shot.png    reload and save a picture
engine dev stop                         close the development window
engine build [-Runtime NativeAOT]       build the game into a folder
engine build -Target android-arm64      build a signed debug APK for a js-three game
engine check -Gpu                       build and run the game's self-check
engine web <new folder>                 a js-three game as a folder for a browser (itch.io, any web server)
engine split <file.glb> <new folder>    one large world into squares that load as the player goes (-Size 64)
engine bake <kind> <src\fire.json>     fire, smoke or explosion computed as a fluid into a film (-Wide 1.2 -Tall 1 -Wind .3 -Wild 1 -Seed 2 -Draft)
engine effect <src\effects\fire.js>     one effect alone: a picture at some moments, night and day, with numbers
engine model <view\items.js|src\a.glb>  turn a model in a window, or -Out sheet.png for pictures and numbers
engine languages                        the game in each of its languages: a picture, and the texts that do not fit (-Click '#options')
engine release                          native product in deliverables\ (windows-native, Visual Studio C++ tools, GPU)
engine dev -Part enemies                one part of a js-three-parts game alone in the window (also: engine dev update -Part hud)
engine parts [enemies -Base main]       js-three-parts: the borders between the parts; with a part, that only it was changed
engine explain JS_FORM_INVALID          what an error code means and what to do (or the whole message in quotes)
engine sdk                              print the game's SDK folder (otherwise the current SDK)
engine modules list                     show packs, add-ons, dependencies and game selection
engine modules add ocean|csharp|csharp-web|addons [--source <folder-or-zip>]
engine modules add windows-native [--source <folder-or-zip>]
engine modules add android-arm64 [--source <folder-or-zip>]
engine modules remove <id>              drop a game selection, keep downloaded files
engine modules restore --locked [--source <folder-or-zip>]
engine doctor                           check this PC again (PowerShell, .NET, Vulkan)
engine uninstall                        remove the SDK
Run these in the game folder. Guide: <sdk>\QUICKSTART.md
'@ | Write-Host
}
if (-not (Test-Path -LiteralPath $recordPath)) { Write-Host "ENGINE_NOT_INSTALLED: $recordPath is missing. Next: run install.bat from the downloaded package." -ForegroundColor Red; exit 1 }
$record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json
$sdk = $record.sdk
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
    if ($verb -eq 'modules' -and $word -eq '--source') { $word = '-Source' }
    if ($word -match '^-([A-Za-z]\w*)(:(.*))?$') {
        $name = $Matches[1]
        if ($Matches[2]) { $named[$name] = $Matches[3] }
        elseif ($i + 1 -lt $rest.Count -and -not ([string]$rest[$i + 1] -match '^-[A-Za-z]')) { $named[$name] = [string]$rest[$i + 1]; $i++ }
        else { $named[$name] = $true }
    } else { $positional += $word }
}
# Stage on the destination volume. Older releases have both receipts but no transaction metadata.
function Publish-JsDelivery([string]$Destination,[string]$Stage,[string]$Measurements,[string]$Name,[string]$Pass) {
    $null=[IO.Directory]::CreateDirectory($Destination)
    $names='product','stats.json','summary.txt','delivery.json'
    $ticket=Join-Path $Destination ('.release-'+[Guid]::NewGuid().ToString('N'))
    $lock=[IO.FileStream]::new((Join-Path $Destination '.release.lock'),'CreateNew','Write','None',1,[IO.FileOptions]::DeleteOnClose)
    try {
        $product=Join-Path $Destination 'product'
        $statsPath=Join-Path $Destination 'stats.json'
        $existing=@(foreach($item in $names){
            $path=Join-Path $Destination $item
            if(Test-Path -LiteralPath $path){
                $entry=Get-Item -Force -LiteralPath $path
                if(($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $entry.PSIsContainer -ne ($item -eq 'product')){throw "ENGINE_RELEASE_UNKNOWN: $path"}
                $item
            }
        })
        if($existing.Count){
            $receipt=Get-Content -Raw -LiteralPath (Join-Path $Destination 'delivery.json') | ConvertFrom-Json
            if($receipt.receiptKind -cne 'sdk-delivery-v1' -or $receipt.game -cne $Name -or $receipt.status -cne 'passed' -or $receipt.kind -cne 'js-nativeaot'){throw "ENGINE_RELEASE_UNKNOWN: $Destination"}
        }
        foreach($dir in @($Stage,$product)){
            if($dir -eq $product -and 'product' -notin $existing){continue}
            $build=Get-Content -Raw -LiteralPath (Join-Path $dir 'game-product.json') | ConvertFrom-Json
            if($build.receiptKind -cne 'build-product' -or $build.gameName -cne $Name -or $build.runtime -cne 'NativeAOT' -or $build.profile -cnotlike 'js-*' -or ![IO.File]::Exists((Join-Path $dir "$Name.exe"))){throw "ENGINE_RELEASE_UNKNOWN: $dir"}
        }
        $null=[IO.Directory]::CreateDirectory($ticket)
        Copy-Item -LiteralPath $Measurements -Destination "$ticket/stats.json" -ErrorAction Stop
        $stats=Get-Content -Raw -LiteralPath "$ticket/stats.json" | ConvertFrom-Json
        if(!($stats.frames -gt 0 -and $stats.runtime -and $stats.output -and $stats.presentPath)){throw 'ENGINE_RELEASE_STATS_FAILED: incomplete statistics'}
        Copy-Item -LiteralPath $Stage -Destination "$ticket/product" -Recurse -Force -ErrorAction Stop
        $summary=@($Pass.Trim(), "stats: $($stats.frames) frames in 10 s ($($stats.runtime), $($stats.output), $($stats.presentPath)): $statsPath", "product: $product")
        Set-Content -LiteralPath "$ticket/summary.txt" -Value $summary
        [ordered]@{receiptKind='sdk-delivery-v1';status='passed';game=$Name;kind='js-nativeaot';createdUtc=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json | Set-Content -LiteralPath "$ticket/delivery.json"
        $backup=$ticket+'.previous'
        $null=[IO.Directory]::CreateDirectory($backup)
        function Move-DeliveryItem($from,$to,$item){
            if($item -eq 'product'){[IO.Directory]::Move("$from/$item","$to/$item")}
            else{[IO.File]::Move("$from/$item","$to/$item")}
        }
        $installed=@()
        try {
            foreach($item in $existing){Move-DeliveryItem $Destination $backup $item}
            foreach($item in $names){Move-DeliveryItem $ticket $Destination $item;$installed+=$item}
        } catch {
            foreach($item in $installed){Move-DeliveryItem $Destination $ticket $item}
            foreach($item in $existing){if(Test-Path -LiteralPath "$backup/$item"){Move-DeliveryItem $backup $Destination $item}}
            throw
        }
        Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction Continue
        $summary
    } finally {
        $lock.Dispose()
        if(Test-Path -LiteralPath $ticket){Remove-Item -LiteralPath $ticket -Recurse -Force -ErrorAction SilentlyContinue}
    }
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

# Never run a script from an arbitrary game-controlled path. Older all-in-one
# installations have no per-build distribution.json or module lock.
$gameManifest = $null
if ($verb -in 'dev','build','release','web','check','parts','effect','model','languages','sdk','modules','explain') {
    $location = if ($verb -in 'effect','model','languages') { $named.Game } else { $named.Project }
    $project = if ($location) { [IO.Path]::GetFullPath($location) } else { (Get-Location).Path }
    $manifestPath = Join-Path $project 'game-sdk-manifest.json'
    if (Test-Path -LiteralPath $manifestPath) {
        $gameManifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        $binding = $gameManifest.binarySdk
        if (!$binding.sdkRoot -or [IO.Path]::IsPathRooted($binding.sdkRoot)) { throw "ENGINE_SDK_BINDING: expected a relative SDK path in $manifestPath" }
        $sdk = [IO.Path]::GetFullPath($binding.sdkRoot, $project)
        $build = Split-Path -Parent $sdk
        $builds = Join-Path $root 'builds'
        if ((Split-Path -Parent $build) -ine $builds -or (Split-Path -Leaf $sdk) -ine 'EngineSdk' -or
            (Split-Path -Leaf $build) -cnotmatch '^(?:local-\d{8}-\d{6}|\d{8}-\d{6}-[0-9a-f]{7})$') {
            throw "ENGINE_SDK_UNTRUSTED: $sdk is outside this installation. Use the launcher that installed this game SDK."
        }
        foreach ($dir in $builds,$build,$sdk) {
            if (![IO.Directory]::Exists($dir)) { throw "ENGINE_SDK_MISSING: reinstall the pinned SDK at $sdk." }
            if ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint) { throw "ENGINE_SDK_UNTRUSTED: $dir" }
        }
    } elseif ($location -and $verb -in 'sdk','modules') { throw "ENGINE_SDK_BINDING: missing $manifestPath" }
}
$binary = Join-Path $sdk 'binary-sdk.json'
if (![IO.File]::Exists($binary)) { throw "ENGINE_SDK_MISSING: reinstall the pinned SDK at $sdk." }
$catalog = Join-Path (Split-Path -Parent $sdk) 'distribution.json'
$hash = (Get-FileHash -LiteralPath $binary).Hash.ToLowerInvariant()
if (($sdk -ieq $record.sdk -and $hash -cne $record.binarySdkJsonSha256) -or
    ((Test-Path -LiteralPath $catalog) -and $hash -cne (Get-Content -LiteralPath $catalog -Raw | ConvertFrom-Json).binarySdkJsonSha256)) {
    throw "ENGINE_SDK_HASH: reinstall the original SDK at $sdk."
}
if ($gameManifest) {
    $locator = Join-Path $project 'sdk-path.txt'
    if ($hash -cne $binding.manifestSha256 -or
        ((Test-Path -LiteralPath $locator) -and [IO.File]::ReadAllText($locator).Trim() -cne $binding.sdkRoot)) {
        throw "ENGINE_SDK_BINDING: restore the matching SDK and sdk-path.txt for $manifestPath"
    }
    $profile = @((Get-Content -LiteralPath $binary -Raw | ConvertFrom-Json).profiles | Where-Object templateId -CEQ $binding.profileId)
    $csproj = Join-Path $project ($gameManifest.gameName + '.csproj')
    [xml]$xml = [IO.File]::ReadAllText($csproj)
    $props = $xml.SelectNodes('/Project/PropertyGroup[EngineBinarySdkRoot]')
    if ($profile.Count -ne 1 -or $profile[0].propsPath -cne $binding.propsPath -or $gameManifest.templateId -cne $binding.profileId -or
        $props.Count -ne 1 -or $props[0].EngineBinarySdkManifestSha256 -cne $hash -or $props[0].EngineBinarySdkProfile -cne $binding.profileId -or
        $props[0].EngineBinarySdkRoot -cne ('$(MSBuildProjectDirectory)/' + $binding.sdkRoot + '/') -or
        $xml.Project.Import.Project -cnotcontains ($binding.sdkRoot + '/' + $binding.propsPath)) {
        throw "ENGINE_SDK_BINDING: restore the matching profile and SDK references in $csproj"
    }
}
$moduleArgs = @{ Sdk=$sdk; Store=(Join-Path $root 'components'); DistributionPath=$catalog }
if ($gameManifest) { $moduleArgs.Game=$project }
if ($verb -eq 'build' -and $named.ContainsKey('Target')) {
    if ($named.Target -isnot [string] -or $named.Target -cne 'android-arm64' -or $positional.Count -or
        @($named.Keys | Where-Object { $_ -notin 'Target','Project','Dotnet' }).Count) {
        throw 'SDK_MODULE_TARGET: use engine build -Target android-arm64 [-Project <game>] [-Dotnet <path>] without -Runtime or output options.'
    }
    & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action Require -Module android-arm64
} elseif ($verb -eq 'release' -or ($verb -eq 'build' -and $named.Runtime -eq 'NativeAOT')) {
    & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action Require
}
switch ($verb) {
    'modules' {
        if ($named.ContainsKey('Source') -and ($named.Source -isnot [string] -or !$named.Source)) {
            throw 'SDK_MODULE_SOURCE: expected --source <folder-or-zip>'
        }
        if ($positional.Count -eq 1 -and $positional[0] -eq 'list') {
            & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action List
        } elseif ($positional.Count -eq 2 -and $positional[0] -eq 'restore' -and $positional[1] -eq '--locked') {
            if (!$gameManifest -or !(Test-Path -LiteralPath (Join-Path $sdk 'modules.json'))) { throw 'SDK_MODULE_GAME: restore from a modular game.' }
            $source=if ($named.Source -is [string]) { [IO.Path]::GetFullPath($named.Source) }
            & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action Restore -Source $source
        } elseif ($positional.Count -eq 2 -and $positional[0] -eq 'add') {
            $source=if ($named.Source -is [string]) { [IO.Path]::GetFullPath($named.Source) }
            if ($positional[1] -cne 'windows-native' -and !(Test-Path -LiteralPath (Join-Path $sdk 'modules.json'))) { throw 'SDK_MODULE_UNAVAILABLE: this SDK has no add-on catalog.' }
            & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action Add -Module $positional[1] -Source $source
        } elseif ($positional.Count -eq 2 -and $positional[0] -eq 'remove' -and $positional[1] -and !$named.ContainsKey('Source')) {
            & (Join-Path $PSScriptRoot 'modules.ps1') @moduleArgs -Action Remove -Module $positional[1]
        } else { throw 'Usage: engine modules list | add <id> [--source <folder-or-zip>] | remove <id> | restore --locked' }
        exit 0
    }
    'new' {
        if ($positional.Count -ge 1 -and $positional[0] -eq 'list') {
            $templates = Get-ChildItem -LiteralPath (Join-Path $sdk 'templates') -Directory | ForEach-Object { $_.Name } | Sort-Object
            Write-Host 'Main: js-three (three.js in JavaScript).'
            Write-Host ('Installed: ' + ($templates -join ', '))
            if (Test-Path -LiteralPath (Join-Path $sdk 'modules.json')) {
                Write-Host 'Optional templates: addons for js-three-parts and js-ecs-fast, csharp for game-three. See engine modules list.'
            }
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
        # An explicit dev after selecting a pack rebuilds the changed game.
        # Check the candidate first, so a rejected lock keeps the window open.
        if ($gameManifest -and $positional[0] -eq 'start' -and (Test-Path -LiteralPath (Join-Path $sdk 'modules.json'))) {
            $session=Join-Path $project '.cache/js-dev-session.json'
            $lock=Join-Path $project 'engine.modules.lock.json'
            if ([IO.File]::Exists($session) -and [IO.File]::Exists($lock)) {
                $product=Join-Path (Split-Path -Parent $project) ('.build/'+(Split-Path -Leaf $project)+'/js-dev')
                $selection=Join-Path $product 'js/engine/selection.json'
                if ([IO.File]::Exists($selection) -and (Get-Content -Raw -LiteralPath $selection | ConvertFrom-Json).hashes.'engine.modules.lock.json' -ne (Get-FileHash -LiteralPath $lock).Hash) {
                    . (Join-Path $sdk 'game-modules.ps1')
                    $index=Get-ModuleCatalog $sdk
                    $resolved=Get-GameModules $project $index
                    Assert-GameModules $project $index $resolved 'win-x64-dev'
                    $positional[0]='update'
                }
            }
        }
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
    'model' {
        if ($positional.Count -gt 0) { $named['File'] = $positional[0]; $positional = @() }
        Invoke-Sdk 'view-model.ps1'
    }
    'effect' {
        if ($positional.Count -gt 0) { $named['File'] = $positional[0]; $positional = @() }
        Invoke-Sdk 'view-effect.ps1'
    }
    'languages' { Invoke-Sdk 'view-languages.ps1' }
    'parts' { Set-Default 'Project' '.'; Invoke-Sdk 'check-parts.ps1' }
    'check' { Set-Default 'Project' '.'; Invoke-Sdk 'check-game.ps1' }
    'release' {
        Set-Default 'Project' '.'
        if ($gameManifest -and $gameManifest.templateId -like 'js-*' -and -not $named.ContainsKey('OutputDirectory')) {
            # release-game.ps1 delivers C# products (--view, --stats). A JS game's product is its NativeAOT build, checked
            # with --self-test and a short --stats run; deliverables\product is replaced only when both pass.
            $deliver = [IO.Path]::GetFullPath($(if ($named.ContainsKey('Deliver')) { [string]$named['Deliver'] } else { 'deliverables' }), $project)
            # Products may not sit inside the game folder: build beside it (.build\<folder>\release-*), check, then copy.
            $stage = Join-Path (Split-Path -Parent $project) ('.build\' + (Split-Path -Leaf $project) + '\release-' + [Guid]::NewGuid().ToString('N'))
            # The build hashes the game folder: the log stays beside the product, outside it.
            $log = $stage + '.log'
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $stage)
            $buildArgs = @{ Project = $project; Runtime = 'NativeAOT'; OutputDirectory = $stage }
            if ($named.ContainsKey('Include')) { $buildArgs.Include = $named.Include }
            if ($record.dotnet -and (Test-Path -LiteralPath $record.dotnet)) { $buildArgs.Dotnet = $record.dotnet }
            Write-Host "Building the native product (NativeAOT). Compiling and linking can take several minutes. Log: $log"
            & (Join-Path $sdk 'build-game.ps1') @buildArgs *> $log
            if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $log -Tail 6 | Write-Host; Write-Host "ENGINE_RELEASE_BUILD_FAILED: see $log. A missing 'Platform linker' means the Visual Studio C++ tools: install.bat -NativeAot." -ForegroundColor Red; exit 1 }
            Get-Content -LiteralPath $log | Where-Object { $_.StartsWith('JS_PRODUCT_LEFT_OUT ') } | ForEach-Object { Write-Host $_ }
            $exe = Join-Path $stage ($gameManifest.gameName + '.exe')
            Write-Host 'Checking it (--self-test, then 10 seconds of --stats; a window opens)...'
            $test = & $exe --self-test 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0 -or $test -notmatch 'JS_GAME_SELF_TEST PASS') { Write-Host $test; Write-Host "ENGINE_RELEASE_SELF_TEST_FAILED: the product in $stage did not pass --self-test; deliverables\product is unchanged." -ForegroundColor Red; exit 1 }
            $statsPath = $stage + '.stats.json'
            $statsText = & $exe --stats $statsPath --seconds 10 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0) { Write-Host $statsText; Write-Host "ENGINE_RELEASE_STATS_FAILED: the product in $stage stopped during --stats; deliverables\product is unchanged." -ForegroundColor Red; exit 1 }
            $pass = @($test -split '\r?\n' | Where-Object { $_ -match 'JS_GAME_SELF_TEST PASS' })[0]
            $summary = Publish-JsDelivery $deliver $stage $statsPath $gameManifest.gameName $pass
            Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $statsPath -Force -ErrorAction SilentlyContinue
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
