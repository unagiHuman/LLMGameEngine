param([Parameter(Mandatory)][string]$Material,[Parameter(Mandatory)][string]$Revision,[string]$IosParts)
$ErrorActionPreference = 'Stop'
$out = (Get-Location).Path
$repo = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
if (!$IsMacOS -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'Arm64' -or
    $Revision -cnotmatch '^[0-9a-f]{40}$' -or ![IO.File]::Exists("$out/started") -or [IO.Directory]::Exists("$out/feed")) {
    throw 'Run eng/mac/verify-core.sh from the checkout on an Apple Silicon Mac.'
}
$id = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+$Revision.Substring(0,7)
$dotnet = "$out/dotnet/dotnet"
$result = [ordered]@{schema=1;start=[long](Get-Content "$out/started");id=$id;revision=$Revision
    scope='local macos-arm64 development and ad hoc product';pwsh=$PSVersionTable.PSVersion.ToString();stages=[ordered]@{}}
$libraries = @('molten','node','shaderc')
$files = @('libMoltenVK.dylib','libnode.dylib','libshaderc_shared.dylib')
foreach ($part in 'common','build','app','dev') { . "$PSScriptRoot/../probe/$part.ps1" }
foreach ($part in 'factory','verify','package','exercise','test-modules','product-pack','test-product','test-ios') { . "$PSScriptRoot/$part.ps1" }
foreach ($d in 'logs','feed','native','locks') { New-Folder "$out/$d" }
Invoke-CoreFactory
$inner = "$out/payload"
$outer = "$out/box"
$zipPath = "$out/engine-sdk-$id-macos-arm64.zip"
Invoke-Stage material @() {
    $stage.compiler = (Read-Record "$Material/package.json").compilerSha256
    if ($stage.compiler -cne 'd1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc') { throw 'Requires Mac Slang 2026.19' }
}
Invoke-Stage payload @('js','material','molten','downloads','tools') {
    if (![IO.File]::Exists("$out/devices")) { Invoke-Logged xcrun @('clang',"$PSScriptRoot/../probe/devices.c",'-o',"$out/devices") doctorBuild }
    New-CorePayload "$inner/EngineSdk" $id $Material
    Assert-NoMakerPath $inner,"$out/pack" $HOME,$out,$repo
    $stage.bytes = Get-Bytes $inner
}
# Validate the lock and the full material contract (including the cache key)
# before producing a ZIP. A successful GPU enumeration is not a prerequisite.
Invoke-Stage validation @('payload') {
    $sdk = "$inner/EngineSdk"
    . "$sdk/game-modules.ps1"
    . "$sdk/game.ps1"
    New-CoreGame $sdk Verify "$out/Verify"
    Build-CoreGame "$out/Verify" $sdk (Read-Record "$out/Verify/game-sdk-manifest.json") $dotnet "$out/validation" *> "$out/logs/validation.log"
    $stage.lockSha256 = Get-Sha "$out/Verify/packages.binary-coreclr.osx-arm64.lock.json"
}
Invoke-Stage productInputs @() { New-ProductInputs }
if ($IosParts) { Invoke-Stage iosInputs @() { New-IosInputs $IosParts } }
Invoke-Stage package @('validation') {
    New-CoreArchive $inner $outer $id $zipPath
    $stage.addons = (Read-Record "$outer/distribution.json").packs.addons | Select-Object package,packageBytes,packageSha256,unpackedBytes
    $stage.product = (Read-Record "$outer/distribution.json").packs['macos-arm64'] | Select-Object package,packageBytes,packageSha256,unpackedBytes
    $stage.ios = (Read-Record "$outer/distribution.json").packs['ios-arm64'] | Select-Object package,packageBytes,packageSha256,unpackedBytes
    $stage.archive = [IO.Path]::GetFileName($zipPath)
    $stage.bytes = [IO.FileInfo]::new($zipPath).Length
    $stage.expandedBytes = Get-Bytes $inner
    $stage.sha256 = Get-Sha $zipPath
    $stage.manifest = Get-Sha "$inner/EngineSdk/binary-sdk.json"
}
Invoke-Stage extract @('package') {
    if ((Get-Sha $zipPath) -cne $result.stages.package.sha256) { throw 'SDK_OUTER_HASH' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath,"$out/unpacked")
    Assert-Inventory @(Get-Payload $outer) @(Get-Payload "$out/unpacked")
}
Invoke-Stage previousBox @('payload') { New-PreviousBox }
Invoke-CoreExercise
Invoke-Stage capacity @() {
    $stage.downloadBytes = [long]($result.downloads.Values.bytes | Measure-Object -Sum).Sum
    $stage.expandedBytes = Get-Bytes $out
    Invoke-Logged df @('-k','.') disk-after
    $stage.before = Get-Content "$out/logs/disk-before.log"
    $stage.after = Get-Content "$out/logs/disk-after.log"
}
$result.complete = $true
$result.failed = @($result.stages.Keys | Where-Object { $result.stages[$_].status -eq 'failed' })
Write-Result
Write-Host "$out/result.json"
if ($result.failed.Count) { exit 1 }
