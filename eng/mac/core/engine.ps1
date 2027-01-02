$ErrorActionPreference = 'Stop'
trap { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
if (!$IsMacOS -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'Arm64') { throw 'SDK_HOST: use a native Apple Silicon terminal.' }
. "$PSScriptRoot/verify.ps1"
$store = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
$game = (Get-Location).Path
$verb = $args[0]
. "$PSScriptRoot/release-options.ps1"
if ($verb -eq 'release') {
    $options = Get-ReleaseOptions $args $game
    $game = $options.Project
}
$moduleWords = @($args)
if ($verb -eq 'modules') { $moduleWords = @($args | Select-Object -Skip 1) }
elseif ($verb -in 'add','remove','restore','list') { $verb = 'modules' }
if (!$verb -or $verb -in 'help','--help') {
    'engine new js-three Name | sdk | doctor | explain CODE | check | build | uninstall [--yes]'
    'engine [modules] list | add <id> [--source <folder-or-zip>] | remove <id> | restore --locked [--source <folder-or-zip>]'
    'engine release [-Project folder] [-Deliver deliverables] [-Include src/path] [--source folder-or-zip] (local ad hoc .app)'
    'engine release -Target ios-arm64 [-Run] [-Device name] [-Team id] [-CheckOnly] (app for your own iPhone, needs Xcode)'
    'engine dev [start|status|update|iterate|stop] [-Capture new.png]'
    exit 0
}
if ($verb -eq 'new' -and $args[1] -eq 'list') { 'js-three'; exit 0 }
if ($verb -notin 'new','sdk','doctor','explain','check','build','dev','modules','release','uninstall' -or
    ($verb -eq 'new' -and $args[1] -cne 'js-three')) {
    throw "SDK_UNAVAILABLE: $verb $($args[1]). This Apple Silicon core supports js-three development and local ad hoc release. Conversion tools and C# games are unavailable."
}
$guard = [IO.File]::Open("$store/guard",'OpenOrCreate','ReadWrite','None')
try {
    $current = Read-Record "$store/current.json"
    $id = $current.id
    $manifest = if ($verb -notin 'new','explain' -and [IO.File]::Exists("$game/game-sdk-manifest.json")) {
        Read-Record "$game/game-sdk-manifest.json"
    }
    if ($manifest) { $id = $manifest.binarySdk.id }
    Assert-Name $id
    $dir = "$store/versions/$id"
    $sdk = "$dir/EngineSdk"
    if ($current.host -cne 'osx-arm64' -or !$current.versions.Contains($id) -or
        (Get-Sha "$dir/distribution.json") -cne $current.versions[$id]) { throw "SDK_VERSION: reinstall $id for macos-arm64." }
    $d = Read-Record "$dir/distribution.json"
    Assert-Distribution $d $id
    Assert-Plain "$store/versions"
    Assert-Plain $dir
    Assert-Core $sdk $d
    if ($manifest -and ($manifest.binarySdk.binarySdkJsonSha256 -cne $d.binarySdkJsonSha256 -or
        $manifest.binarySdk.sdkRoot -cne [IO.Path]::GetRelativePath($game,$sdk).Replace('\','/'))) { throw 'SDK_GAME_BINDING' }
    . "$sdk/game-modules.ps1"
    . "$sdk/game.ps1"
    . "$sdk/dev.ps1"
    $dotnet = $current.dotnet
    if ($verb -in 'new','build','check','dev','doctor','release' -and !($verb -eq 'dev' -and $args[1] -in 'stop','status','iterate')) {
        Push-Location -LiteralPath $sdk
        try {
            $version = & $dotnet --version
            if ($LASTEXITCODE -or $version -cne '10.0.403') { throw 'SDK_DOTNET: reinstall .NET 10.0.403 arm64.' }
        } finally { Pop-Location }
    }
    if ($verb -in 'check','build','dev','release' -and !$manifest) { throw 'SDK_GAME: run inside a js-three game.' }
    switch ($verb) {
        sdk { $sdk }
        modules {
            if (!$d.packs.addons) { throw 'SDK_MODULE_UNAVAILABLE: this game pins a core-only SDK.' }
            . "$sdk/modules.ps1"
            Invoke-MacModules $moduleWords $sdk $game $manifest $d $current.sources[$id]
        }
        explain {
            if (!$args[1]) { throw 'engine explain CODE' }
            if ($args[1] -cmatch '^(IOS_|JS_SHADER_MISSING)') {
                'The message of an IOS_ or JS_SHADER_MISSING stop names what to do. The game README has the steps (iPhone app) and the ios.json fields.'
                'The app of the last successful release stays in deliverables/ios-arm64. Only -Run changes the iPhone.'
                break
            }
            if ($args[1] -match '^(SDK_(APP|PRODUCT|RELEASE)_|ENGINE_RELEASE_)') {
                'For a local ad hoc .app use engine doctor, engine list and engine release --source <folder-or-zip>.'
                'Check macos.json, keep secrets and local paths out of src, and install Xcode Command Line Tools (xcode-select --install). See the game README.'
                break
            }
            & "$sdk/explain-error.ps1" ($args[1..($args.Count-1)] -join ' ')
            exit $LASTEXITCODE
        }
        release {
            if ($options.Target -ceq 'ios-arm64') {
                Install-ProductPack $dir $d $current.sources[$id] $options.Source ios-arm64
                $tools = Get-ProductRoot $dir $d ios-arm64
                . "$tools/ios.ps1"
                Invoke-IosRelease $game $sdk $manifest $dotnet $tools $options
                break
            }
            Assert-AppleTools
            Install-ProductPack $dir $d $current.sources[$id] $options.Source
            $tools = Get-ProductRoot $dir $d
            . "$tools/release.ps1"
            Invoke-MacRelease $game $sdk $manifest $dotnet $tools $options
        }
        doctor {
            Get-ProductStatus $dir $d
            try { Assert-AppleTools; 'NativeAOT: clang and macOS SDK found. Developer ID and notarization unavailable.' }
            catch { "Optional for release: $_" }
            $tools = Get-ProductRoot $dir $d ios-arm64
            if ([IO.File]::Exists("$tools/ios.ps1")) { . "$tools/ios.ps1"; Get-IosStatus $tools }
            "SDK $id osx-arm64 verified; pwsh $($PSVersionTable.PSVersion); .NET $version; local feed verified"
            & "$sdk/devices" "$sdk/libMoltenVK.dylib"
            if ($LASTEXITCODE) { throw "SDK_GPU: MoltenVK enumeration failed ($LASTEXITCODE). Rendering untested." }
        }
        new {
            if ($args.Count -ne 3) { throw 'engine new js-three Name' }
            $path = Join-Path $game $args[2]
            New-CoreGame $sdk $args[2] $path
            $path
        }
        check {
            Assert-CoreGame $game $sdk $manifest
            $plugins = @(Get-GamePlugins $game)
            if ($plugins.Count -or (Test-TypeScript $game)) {
                $run = "$game/.cache/runs/$([guid]::NewGuid().ToString('N'))"
                try {
                    Build-CoreGame $game $sdk $manifest $dotnet $run -Types
                    if ($plugins.Count) {
                        Test-GamePlugins $plugins @($dotnet,"$run/$($manifest.gameName).dll")
                    }
                }
                finally { if ([IO.Directory]::Exists($run)) { [IO.Directory]::Delete($run,$true) } }
            }
            'SDK_GAME_OK'
        }
        build {
            if ($args.Count -gt 1) { throw 'SDK_UNAVAILABLE: CoreCLR development build only' }
            $run = "$game/.cache/runs/$([guid]::NewGuid().ToString('N'))"
            Build-CoreGame $game $sdk $manifest $dotnet $run
            $run
        }
        dev {
            $action = 'start'
            $n = 1
            if ($args[1] -in 'start','status','iterate','update','stop') { $action = $args[1]; $n++ }
            if ($args.Count -gt $n -and ($args.Count -ne $n+2 -or $args[$n] -ne '-Capture' -or $action -in 'stop','status')) { throw 'engine dev [start|update|iterate] [-Capture new.png]' }
            Invoke-Window $action $args[($n+1)]
        }
        uninstall {
            "Remove SDK $id from $dir. Games pinned to it will need reinstallation. Games, saves and tools remain."
            if ($args.Count -ne 2 -or $args[1] -cne '--yes') { 'Confirm with engine uninstall --yes'; break }
            Remove-CoreVersion $store $current $id $d
        }
    }
} finally { $guard.Dispose() }
