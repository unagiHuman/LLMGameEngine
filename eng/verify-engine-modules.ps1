#Requires -Version 7.5
# Small offline fixture. No PATH change, real user installation, VS or GPU required.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$out = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Path $out
. (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1')
$store = Join-Path $out 'components'
$install = Join-Path $out 'installed'
$bin = Join-Path $install 'bin'
$null = New-Item -ItemType Directory -Path $bin
$source = Join-Path $store 'fixture'
$null = New-Item -ItemType Directory -Path (Join-Path $source 'packages')
Set-Content -LiteralPath (Join-Path $source 'packages/test.nupkg') -Value 'fixture'
$digest = Get-SdkComponentDigest $source
$pin = @{name='windows-native';sha256=$digest.sha256;bytes=$digest.bytes}
$name = 'windows-native-' + $pin.sha256.Substring(0,16)
[IO.Directory]::Move($source,(Join-Path $store $name))

function Invoke-ModuleCase([string]$Name, [string]$Pattern, [int]$ExitCode, [string[]]$Words) {
    $log = Join-Path $out "$Name.log"
    & pwsh -NoProfile -File (Join-Path $bin 'engine.ps1') @Words *> $log
    if ($LASTEXITCODE -ne $ExitCode -or !(Select-String -LiteralPath $log -Pattern $Pattern -Quiet)) {
        throw "Unexpected $Name result. See $log"
    }
    Write-Output "PASS $Name"
}

# Give two releases identical component pins. Still reject a ZIP for the other release.
$packages = @()
foreach ($id in '20261230-000001-aaaaaaa','20261230-000002-bbbbbbb') {
    $sdk = Join-Path $out "builds/$id/EngineSdk"
    $null = New-Item -ItemType Directory -Path $sdk
    $scriptPath = Join-Path $sdk 'sdk-components.ps1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1') -Destination $scriptPath
    $entry = @{path='sdk-components.ps1';bytes=(Get-Item $scriptPath).Length;sha256=(Get-FileHash $scriptPath).Hash.ToLowerInvariant()}
    @{browser=$false;components=@($pin);files=@($entry);profiles=@();sourceRevision=$id} |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $sdk 'binary-sdk.json')
    $dir = Join-Path $out $id
    $package = & (Join-Path $PSScriptRoot 'package-engine-sdk.ps1') -Sdk $sdk -OutputDirectory $dir | ConvertFrom-Json
    $packages += Join-Path $dir $package.windowsNative.package
}
$build = Join-Path $install "builds/$id"
$info = Join-Path $package.folder 'distribution.json'
$catalog = Get-Content -LiteralPath $info -Raw | ConvertFrom-Json
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $package.folder $catalog.package),$build)
Copy-Item -LiteralPath $info -Destination $build
foreach ($file in 'engine.ps1','modules.ps1') { Copy-Item -LiteralPath (Join-Path $package.folder $file) -Destination $bin }
$record = Join-Path $install 'current.json'
@{sdk=(Join-Path $build 'EngineSdk');binarySdkJsonSha256=$catalog.binarySdkJsonSha256} | ConvertTo-Json | Set-Content -LiteralPath $record
$before = (Get-FileHash $record).Hash
$add = @('modules','add','windows-native','--source')
$bad = Join-Path $out 'broken.zip'
Set-Content -LiteralPath $bad -Value 'interrupted'
Invoke-ModuleCase 'missing' 'SDK_COMPONENT_MISSING' 1 @('release','-Project',$out)
Invoke-ModuleCase 'broken' 'SDK_MODULE_ARCHIVE_HASH' 1 ($add + $bad)
Invoke-ModuleCase 'wrong-version' 'SDK_MODULE_ARCHIVE_HASH' 1 ($add + $packages[0])
Invoke-ModuleCase 'still-absent' 'windows-native.*missing' 0 @('modules','list')
Invoke-ModuleCase 'add-folder' 'installed and verified' 0 ($add + $dir)
Invoke-ModuleCase 'add-zip' 'already installed' 0 ($add + $packages[1])
Invoke-ModuleCase 'list' 'windows-native.*installed' 0 @('modules','list')
$existing = Join-Path $install "components/$name/packages/test.nupkg"
Set-Content -LiteralPath $existing -Value 'corrupted'
Invoke-ModuleCase 'damaged-store' 'SDK_COMPONENT_HASH' 1 ($add + $dir)
if ((Get-FileHash $record).Hash -cne $before -or (Get-Content $existing) -cne 'corrupted') { throw 'Replaced existing state' }

# Two small v2 releases with byte-identical helpers. The archive still binds
# the release, and an installation shared by two games cannot grant selection.
$archives=@()
foreach ($id in '20261230-000003-ccccccc','20261230-000004-ddddddd') {
    $sdk=Join-Path $out "builds/$id/EngineSdk"
    $null=New-Item -ItemType Directory -Path "$sdk/js/engine","$sdk/lib/js/coreclr"
    foreach ($script in 'sdk-components.ps1','game-modules.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "binary-sdk/$script") -Destination $sdk
    }
    foreach ($helper in 'ocean','distort','haze','fir','outdoor','cloth','ragdoll','ragdoll-solve','cloth-solve') {
        Copy-Item -LiteralPath "$PSScriptRoot/../src/Engine.Js.Game/js/$helper.js" -Destination "$sdk/js/engine"
    }
    Set-Content "$sdk/js/engine/ecs.js" '// fixture'
    Set-Content "$sdk/lib/js/coreclr/Engine.Js.Offload.dll" 'fixture'
    Set-Content "$sdk/lib/js/coreclr/Engine.Js.Ecs.Fast.dll" 'fixture'
    $entries=@(foreach($file in Get-ChildItem -LiteralPath $sdk -File -Recurse) {
        @{path=[IO.Path]::GetRelativePath($sdk,$file.FullName).Replace('\','/');bytes=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()}
    })
    @{browser=$false;components=@($pin);files=$entries;profiles=@(@{templateId='js-three-v1';propsPath='build/js.props'});sourceRevision=$id} |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$sdk/binary-sdk.json"
    $dir=Join-Path $out $id
    $pkg=& "$PSScriptRoot/package-engine-sdk.ps1" -Sdk $sdk -OutputDirectory $dir | ConvertFrom-Json
    $archives+=Join-Path $dir $pkg.packs.addons.package
}
$info=Join-Path $pkg.folder 'distribution.json'
$build=Join-Path $out "v2/builds/$id"
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $pkg.folder (Get-Content $info -Raw|ConvertFrom-Json).package),$build)
Copy-Item -LiteralPath $info -Destination $build
$sdk=Join-Path $build 'EngineSdk'
. "$sdk/game-modules.ps1"
$index=Get-ModuleCatalog $sdk
$game=Join-Path $out 'Lake'
$other=Join-Path $out 'Hill'
$null=Get-GameModules $game $index -Create
$null=Get-GameModules $other $index -Create
$null=New-Item -ItemType Directory -Path "$game/src/sub"
$invoke=@{Sdk=$sdk;DistributionPath="$build/distribution.json";Store="$out/v2/components";Game=$game}
function Assert-Rejected([string]$Pattern,[scriptblock]$Try) {
    try { & $Try } catch { if ("$_" -match $Pattern) { return }; throw }
    throw "Expected $Pattern"
}
foreach ($name in 'engine/ocean','../../js/engine/ocean.js') {
    Set-Content "$game/src/sub/index.js" @('// import "engine/cloth"', "export {Ocean} from '$name'")
    Assert-Rejected 'src/sub/index.js:2 .*requires ocean .* B.*engine modules add ocean' {
        Assert-GameModules $game $index (Get-GameModules $game $index) 'win-x64-dev'
    }
}
$script=Join-Path $pkg.folder 'modules.ps1'
foreach($wrong in $bad,$archives[0]){
    Assert-Rejected 'SDK_MODULE_ARCHIVE_HASH' { & $script @invoke -Action Add -Module ocean -Source $wrong }
}
if ((Test-Path "$sdk/js/engine/ocean.js") -or (Get-GameModules $game $index).resolved.Count){throw 'Added a rejected pack'}
& $script @invoke -Action Add -Module ocean -Source $archives[1]
$selected=Get-GameModules $game $index
if (($selected.resolved.Keys -join ',') -cne 'distort,haze,ocean' -or (Get-GameModules $other $index).resolved.Count){throw 'Incorrect closure or leaked selection'}
Assert-GameModules $game $index $selected 'web-js'
Remove-Item -LiteralPath "$sdk/js/engine/ocean.js"
& $script @invoke -Action Restore -Source $archives[1]
Assert-GameModules $game $index $selected 'web-js'
# Exercise the packaged launcher against a pinned modular project.
$bin="$out/v2/bin"
$null=New-Item -ItemType Directory -Path $bin
Copy-Item "$($pkg.folder)/engine.ps1","$($pkg.folder)/modules.ps1" $bin
@{sdk=$sdk;binarySdkJsonSha256=$index.manifest} | ConvertTo-Json | Set-Content "$out/v2/current.json"
$relative=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/')
@{gameName='Lake';templateId='js-three-v1';binarySdk=@{sdkRoot=$relative;manifestSha256=$index.manifest;profileId='js-three-v1';propsPath='build/js.props'}} |
    ConvertTo-Json | Set-Content "$game/game-sdk-manifest.json"
@"
<Project><PropertyGroup>
  <EngineBinarySdkRoot>`$(MSBuildProjectDirectory)/$relative/</EngineBinarySdkRoot>
  <EngineBinarySdkManifestSha256>$($index.manifest)</EngineBinarySdkManifestSha256>
  <EngineBinarySdkProfile>js-three-v1</EngineBinarySdkProfile>
</PropertyGroup><Import Project="$relative/build/js.props" /></Project>
"@ | Set-Content "$game/Lake.csproj"
$remove=@('modules','remove')
# Removal uses the same guard, lock and source scanner as build.
Invoke-ModuleCase 'add-fir' 'outdoor, fir' 0 @('modules','add','fir','-Project',$game)
$records=@("$game/engine.modules.json","$game/engine.modules.lock.json")
$hashes=(Get-FileHash -LiteralPath $records).Hash
Invoke-ModuleCase 'required-by-fir' 'SDK_MODULE_DEPENDENCY: outdoor .*fir' 1 ($remove + @('outdoor','-Project',$game))
Set-Content "$game/src/sub/index.js" @('// a comment', "import 'engine/fir'")
Invoke-ModuleCase 'used-by-source' 'SDK_MODULE_IN_USE: src/sub/index.js:2 engine/fir' 1 ($remove + @('fir','-Project',$game))
foreach ($name in 'engine/fir','../../js/engine/fir.js','engine/outdoor') {
    Set-Content "$game/src/sub/index.js" @('// a comment', "import '$name'")
    Assert-Rejected "SDK_MODULE_IN_USE: src/sub/index.js:2 $name" { & $script @invoke -Action Remove -Module fir }
}
if(Compare-Object $hashes (Get-FileHash -LiteralPath $records).Hash){throw 'Rejected removal changed game'}
Set-Content "$game/src/sub/index.js" @('// import "engine/fir"', "import 'engine/ocean'")
Invoke-ModuleCase 'remove-fir' 'Removed fir' 0 ($remove + @('fir','-Project',$game))
$again=Get-GameModules $game $index
if($again.resolutionSha256 -cne $selected.resolutionSha256 -or !(Test-Path "$sdk/js/engine/fir.js")){throw 'Incorrect removal or deleted pack'}
Assert-Rejected 'SDK_MODULE_NOT_SELECTED' { & $script @invoke -Action Remove -Module fir }
& $script @invoke -Action Add -Module haze
Set-Content "$game/src/sub/index.js" "import 'engine/haze'"
& $script @invoke -Action Remove -Module ocean
if(((Get-GameModules $game $index).resolved.Keys -join ',') -cne 'haze'){throw 'Lost shared dependency'}
Set-Content "$game/src/sub/index.js" '// empty'
& $script @invoke -Action Remove -Module haze
if((Get-GameModules $game $index).resolved.Count){throw 'Expected core only'}
& $script @invoke -Action Add -Module ocean
Write-Output 'PASS removal, both refusals, orphan and shared dependencies, files retained'
# A receipt for a current game does not excuse a damaged JS helper.
foreach ($wrapper in 'sdk-path.ps1','game-product.ps1','publish-js-web.ps1') {
    Copy-Item "$PSScriptRoot/binary-sdk/$wrapper" $sdk
}
. "$sdk/game-product.ps1"
@{gameName='Lake';templateId='js-three-v1'} | ConvertTo-Json | Set-Content "$game/game-sdk-manifest.json"
$product=Join-Path $out 'product'
Copy-GameModules $game $sdk $product $index $selected
$null=New-Item -ItemType Directory "$product/src","$product/node_modules"
Set-Content "$product/src/index.html" '<script type="module">import "engine/ocean"</script>'
Copy-Item "$PSScriptRoot/modules/js.json" "$sdk/web-js.json"
@{gameName='Lake';sdkManifestSha256=$index.manifest;sourceFingerprint=(Get-GameSourceFingerprint $game)} |
    ConvertTo-Json | Set-Content "$product/game-product.json"
& "$sdk/publish-js-web.ps1" -Project $game -Product $product -OutputDirectory "$out/site"
if (!(Test-Path "$out/site/js/engine/ocean.js")) { throw 'Missing selected Web module' }
$subset=Get-Content "$sdk/web-js.json" -Raw | ConvertFrom-Json -AsHashtable
$subset.Remove('addons/ocean')
$subset | ConvertTo-Json -Depth 5 | Set-Content "$sdk/web-js.json"
Assert-Rejected 'JS_WEB_MODULE: ocean' {
    & "$sdk/publish-js-web.ps1" -Project $game -Product $product -OutputDirectory "$out/unsupported"
}
Set-Content "$product/js/engine/ocean.js" 'changed'
Assert-Rejected 'SDK_MODULE_HASH: ocean.js' {
    & "$sdk/publish-js-web.ps1" -Project $game -Product $product -OutputDirectory "$out/web"
}
$lockFile="$game/engine.modules.lock.json"
[IO.File]::WriteAllText($lockFile,[IO.File]::ReadAllText($lockFile).Replace('distort.js','other.js'))
Assert-Rejected 'SDK_MODULE_LOCK' { & $script @invoke -Action Restore }
Write-Output 'PASS v2 aliases, dependencies, release binding, independent games and locked restore'

# A tiny stand-in for the Android pack. Never load the fixture as executable code.
# Keep the preceding v2 build around as a release which predates Android.
Assert-Rejected 'SDK_MODULE_UNAVAILABLE' { & $script @invoke -Action Require -Module android-arm64 }
$id='20261230-000005-eeeeeee'
$build=Join-Path $out "v2/builds/$id"
$phone="$build/EngineSdk"
$prefix='platforms/android-arm64'
$tree=Join-Path $out 'android-fixture'
$payload="$tree/EngineSdk/$prefix"
$null=New-Item -ItemType Directory -Path "$payload/runtime",$phone
Copy-Item "$sdk/game-modules.ps1","$sdk/sdk-components.ps1" $phone
$spec=[ordered]@{node='26.15.0';registration='Engine.Js.Game.JsScreenGame'}
@{schemaVersion=1;id=$id;addons=@{};android=$spec} | ConvertTo-Json -Depth 6 | Set-Content "$phone/modules.json"
@{schemaVersion=1;target='android-arm64';template='js-three-v1';node=$spec.node;registration=$spec.registration} |
    ConvertTo-Json | Set-Content "$payload/runtime/runtime.json"
Set-Content "$payload/build.ps1" '# fixture'
foreach($part in 'libengine.so','libnode.so','classes.dex'){Set-Content "$payload/runtime/$part" "fixture-$part"}
$entries=@(foreach($root in $phone,"$tree/EngineSdk"){
    foreach($file in Get-ChildItem -LiteralPath $root -Recurse -File | Sort-Object Name) {
        $entry=[ordered]@{path=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/');sha256=Get-ModuleHash $file.FullName;bytes=$file.Length}
        if ($root -ne $phone) { $entry.pack='android-arm64' }
        $entry
    }
})
@{schemaVersion=2;contract='engine-binary-sdk-v2';runtimeIdentifier='win-x64';components=@($pin);files=$entries
    profiles=@(@{templateId='js-three-v1';propsPath='build/js.props'})} | ConvertTo-Json -Depth 6 | Set-Content "$phone/binary-sdk.json"
$hash=Get-ModuleHash "$phone/binary-sdk.json"
$source="$out/android-arm64-$id.zip"
$info="$build/distribution.json"
function Write-AndroidFixture([string]$Release) {
    @{id=$Release;pack='android-arm64';binarySdkJsonSha256=$hash}|ConvertTo-Json|Set-Content "$tree/module.json"
    if(Test-Path -LiteralPath $source){[IO.File]::Delete($source)}
    [IO.Compression.ZipFile]::CreateFromDirectory($tree,$source)
    $archive=@{package=[IO.Path]::GetFileName($source);packageSha256=Get-ModuleHash $source;packageBytes=(Get-Item $source).Length
        unpackedBytes=($entries | Where-Object {$_.pack} | ForEach-Object {$_.bytes} | Measure-Object -Sum).Sum}
    @{id=$id;binarySdkJsonSha256=$hash;packs=@{'android-arm64'=$archive}} | ConvertTo-Json -Depth 6 | Set-Content $info
}
Write-AndroidFixture 'old'
$index=Get-ModuleCatalog $phone
foreach($name in 'First','Second'){
    $project="$out/$name"
    $null=Get-GameModules $project $index -Create
    $relative=[IO.Path]::GetRelativePath($project,$phone).Replace('\','/')
    @{gameName=$name;templateId='js-three-v1';binarySdk=@{sdkRoot=$relative;manifestSha256=$hash;profileId='js-three-v1';propsPath='build/js.props'}} |
        ConvertTo-Json | Set-Content "$project/game-sdk-manifest.json"
    $null=New-Item -ItemType Directory "$project/src"
}
$project="$out/First"
$lock="$project/engine.modules.lock.json"
$empty=[IO.File]::ReadAllText($lock)
$android=@{Sdk=$phone;Store="$out/v2/components";DistributionPath=$info;Module='android-arm64';Game=$project}
Assert-Rejected 'SDK_MODULE_MISSING|SDK_MODULE_NOT_SELECTED' { & $script @android -Action Require }
Assert-Rejected 'SDK_MODULE_ARCHIVE_HASH' { & $script @android -Action Add -Source $bad }
Assert-Rejected 'SDK_MODULE_VERSION' { & $script @android -Action Add -Source $source }
Set-Content "$payload/extra.js" 'unexpected'
Write-AndroidFixture $id
Assert-Rejected 'SDK_MODULE_EXTRA|SDK_MODULE_ENTRY' { & $script @android -Action Add -Source $source }
Remove-Item -LiteralPath "$payload/extra.js"
if((Test-Path "$phone/$prefix") -or [IO.File]::ReadAllText($lock) -cne $empty){throw 'Rejected archive changed the installation or selection'}
Write-AndroidFixture $id
& $script @android -Action Add -Source $out
& $script @android -Action Require
$first=Get-GameModules $project $index
if(!$first.targets.'android-arm64' -or $first.targets.'android-arm64'.libnode.sha256 -cne (Get-ModuleHash "$payload/runtime/libnode.so") -or
    (Get-GameModules "$out/Second" $index).targets.'android-arm64'){throw 'Incorrect Android selection or runtime pin'}
$saved=[IO.File]::ReadAllText($lock)
[IO.File]::WriteAllText($lock,$empty)
Assert-Rejected 'SDK_MODULE_LOCK' { & $script @android -Action Restore -Source $source }
if([IO.File]::ReadAllText($lock) -cne $empty){throw 'Rewrote a stale lock'}
[IO.File]::WriteAllText($lock,$saved)
Remove-Item -LiteralPath "$phone/$prefix/runtime/classes.dex"
Assert-Rejected 'SDK_MODULE_INCOMPLETE' { & $script @android -Action Require }
& $script @android -Action Restore -Source $source
& $script @android -Action Require
if([IO.File]::ReadAllText($lock) -cne $saved){throw 'Restore changed the lock'}
& $script @android -Action Remove
if([IO.File]::ReadAllText($lock) -cne $empty -or !(Test-Path "$phone/$prefix/runtime/classes.dex")){throw 'Did not restore original targets'}
Write-Output 'PASS Android release binding, ZIP refusal, selection, stale lock, interrupted install, restore and removal'
