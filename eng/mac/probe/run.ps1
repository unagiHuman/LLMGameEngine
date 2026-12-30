[CmdletBinding()]
param([string]$WindowsDotnet,[string]$Material)
$ErrorActionPreference = 'Stop'
$out = (Get-Location).Path
$repo = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
if (!$IsMacOS -and !($IsWindows -and $WindowsDotnet)) { throw 'Use probe-js-app.sh on an Apple Silicon Mac' }
if (!(Test-Path -LiteralPath "$out/started") -or (Test-Path -LiteralPath "$out/feed")) { throw 'Requires fresh bootstrap output' }
$dotnet = if ($IsWindows) { $WindowsDotnet } else { "$out/dotnet/dotnet" }
$result = [ordered]@{schema=1; start=[long](Get-Content "$out/started"); host=[Environment]::OSVersion.VersionString
    arch=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    pwsh=$PSVersionTable.PSVersion.ToString(); stages=[ordered]@{}}
$libraries = @('molten','node','shaderc')
$files = @('libMoltenVK.dylib','libnode.dylib','libshaderc_shared.dylib')
. "$PSScriptRoot/common.ps1"
. "$PSScriptRoot/build.ps1"
. "$PSScriptRoot/app.ps1"
. "$PSScriptRoot/dev.ps1"
$result.scope = if ($IsMacOS) { 'Apple Silicon local probe' } else { 'Windows cross-restore and compile only' }
$result.stages.distribution = @{status='skipped'; reason='Developer ID, notarization and external distribution excluded'}
foreach ($d in 'logs','feed','native','locks') { New-Folder "$out/$d" }
Invoke-Stage downloads @() { Test-Downloads }
Invoke-Stage molten @() { Expand-Library $files[0] 'MoltenVK-macos.tar' }
Invoke-Stage node @() { Expand-Library $files[1] 'microsoft.javascript.libnode.osx-arm64.26.3.27.nupkg' }
Invoke-Stage shaderc @() { Expand-Library $files[2] 'silk.net.shaderc.native.2.23.0.nupkg' }
if ($IsMacOS) { Invoke-NativeChecks }
Invoke-Stage dotnet @() {
    [IO.File]::Copy("$repo/global.json","$out/global.json",$true)
    if ($IsMacOS) {
        Invoke-Logged tar @('-xzf',(Get-Verified 'dotnet-sdk-10.0.403-osx-arm64.tar.gz'),'-C',"$out/dotnet") 'sdk'
    }
    Invoke-Logged $dotnet @('--version') 'version'
    $stage.version = (Get-Content "$out/logs/version.log" -Raw).Trim()
    if ($stage.version -ne '10.0.403') { throw 'Requires .NET SDK 10.0.403' }
    Invoke-Logged $dotnet @('--info') 'dotnet'
}
Invoke-Factory
if ($IsMacOS) { Invoke-Development }
# Restore a clean copy even after a failed edit or a crashed dev process.
$test = "$out/native-test"
Invoke-Stage aotRestore @('candidate') {
    if ((Get-Digest "$out/candidate.zip") -ne $result.stages.candidate.sha256) { throw 'Candidate changed' }
    [IO.Compression.ZipFile]::ExtractToDirectory("$out/candidate.zip",$test)
    Restore-Lake aot
}
if ($IsMacOS) { Invoke-Products }
Invoke-Stage capacity @() {
    $stage.downloadBytes = [long]($result.downloads.Values.bytes | Measure-Object -Sum).Sum
    $stage.expandedBytes = Get-Bytes $out
    if ($IsMacOS) {
        Invoke-Logged df @('-k','.') disk-after
        $stage.before = Get-Content "$out/logs/disk-before.log"
        $stage.after = Get-Content "$out/logs/disk-after.log"
    }
}
$result.complete = $true
$result.failed = @($result.stages.Keys | Where-Object { $result.stages[$_].status -eq 'failed' })
Write-Result
Write-Host "$out/result.json"
if ($result.failed.Count) { exit 1 }
