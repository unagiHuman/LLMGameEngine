#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$SlangRoot,
    [string]$OutputDirectory = 'artifacts/webgpu-shaders/native-bridge',
    [string]$VisualStudioPath,
    [string]$NuGetPackageRoot
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Bridge output must remain under this checkout.' }
for ($taskAncestor = $taskRoot; $taskAncestor; $taskAncestor = Split-Path $taskAncestor -Parent) {
    if (-not $SlangRoot -and (Test-Path -LiteralPath (Join-Path $taskAncestor '.tools/slang-2026.19/include/slang.h'))) { $SlangRoot = Join-Path $taskAncestor '.tools/slang-2026.19' }
    if (-not $NuGetPackageRoot -and (Test-Path -LiteralPath (Join-Path $taskAncestor '.cache/nuget/packages/microsoft.windows.sdk.cpp/10.0.26100.9169'))) { $NuGetPackageRoot = Join-Path $taskAncestor '.cache/nuget/packages' }
}
if (-not $SlangRoot) { throw 'Provide -SlangRoot for the fixed Slang 2026.19 distribution (include/lib/bin).' }
if (-not $NuGetPackageRoot) { $NuGetPackageRoot = Join-Path $env:USERPROFILE '.nuget/packages' }
if (-not $VisualStudioPath) {
    $taskVsWhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $VisualStudioPath = & $taskVsWhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
}
if (-not $VisualStudioPath) { throw 'Install Visual Studio C++ x64 build tools to build the optional native Slang bridge.' }
$taskMsvc = Get-ChildItem -LiteralPath (Join-Path $VisualStudioPath 'VC/Tools/MSVC') -Directory | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$taskCl = Join-Path $taskMsvc.FullName 'bin/Hostx64/x64/cl.exe'
$taskSdk = Join-Path $NuGetPackageRoot 'microsoft.windows.sdk.cpp/10.0.26100.9169/c/Include/10.0.26100.0'
$taskSdkLibraries = Join-Path $NuGetPackageRoot 'microsoft.windows.sdk.cpp.x64/10.0.26100.9169/c'
foreach ($taskRequired in @($taskCl,(Join-Path $taskSdk 'um/Windows.h'),(Join-Path $SlangRoot 'include/slang.h'),(Join-Path $taskSdkLibraries 'um/x64/kernel32.lib'))) {
    if (-not (Test-Path -LiteralPath $taskRequired -PathType Leaf)) { throw "Required fixed bridge tool or SDK file missing: $taskRequired" }
}
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskCandidate = Join-Path $taskOutput ('build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskCandidate | Out-Null
$taskSource = Join-Path $taskRoot 'src/Engine.Rendering.WebGpu.Cook/native/slang-webgpu-bridge.cpp'
$taskHeaderHash = (Get-FileHash -LiteralPath (Join-Path $SlangRoot 'include/slang.h') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskArguments = @('/nologo','/std:c++17','/O2','/EHsc','/MD','/LD','/W4','/WX',
    ('/DEG_SLANG_HEADER_SHA256=' + $taskHeaderHash),
    ('/I' + (Join-Path $SlangRoot 'include')),('/I' + (Join-Path $taskMsvc.FullName 'include')),
    ('/I' + (Join-Path $taskSdk 'ucrt')),('/I' + (Join-Path $taskSdk 'um')),('/I' + (Join-Path $taskSdk 'shared')),
    ('/Fo' + (Join-Path $taskCandidate 'slang-webgpu-bridge.obj')), $taskSource, '/link',
    ('/OUT:' + (Join-Path $taskCandidate 'slang-webgpu-bridge.dll')),('/IMPLIB:' + (Join-Path $taskCandidate 'slang-webgpu-bridge.lib')),
    ('/LIBPATH:' + (Join-Path $taskMsvc.FullName 'lib/x64')),
    ('/LIBPATH:' + (Join-Path $taskSdkLibraries 'ucrt/x64')),('/LIBPATH:' + (Join-Path $taskSdkLibraries 'um/x64')))
$taskOriginalPath = $env:PATH
try { $env:PATH = (Split-Path $taskCl -Parent) + ';' + $taskOriginalPath; & $taskCl @taskArguments }
finally { $env:PATH = $taskOriginalPath }
if ($LASTEXITCODE -ne 0) { throw 'Native Slang bridge compilation failed.' }
$taskCandidateDll = Join-Path $taskCandidate 'slang-webgpu-bridge.dll'
# Publish only a successful DLL. A locked in-use accepted DLL causes a clear failure and stays intact.
[IO.File]::Move($taskCandidateDll,(Join-Path $taskOutput 'slang-webgpu-bridge.dll'),$true)
$taskReceipt = [ordered]@{ schemaVersion=1; bridgeAbi=3; bridgeSha256=(Get-FileHash -LiteralPath (Join-Path $taskOutput 'slang-webgpu-bridge.dll') -Algorithm SHA256).Hash.ToLowerInvariant(); sourceSha256=(Get-FileHash -LiteralPath $taskSource -Algorithm SHA256).Hash.ToLowerInvariant(); headerSha256=$taskHeaderHash; msvcVersion=$taskMsvc.Name; sdkVersion='10.0.26100.9169'; options='wgsl;O2;column-major;module-lru8;global-recycle64;bridge-abi3' }
$taskReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'build-receipt.json') -Encoding utf8NoBOM
if (-not ([IO.Path]::GetFullPath($taskCandidate)).StartsWith($taskOutput + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Candidate cleanup escaped the bridge output directory.' }
Remove-Item -LiteralPath $taskCandidate -Recurse -Force
Write-Output (Join-Path $taskOutput 'slang-webgpu-bridge.dll')
