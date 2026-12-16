#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$SlangRoot,
    [string]$OutputDirectory = 'artifacts/shader-reload-native-worker',
    [string]$VisualStudioPath,
    [string]$NuGetPackageRoot,
    [switch]$SdkCache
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
$taskSource = Join-Path $taskRoot 'src/Engine.Rendering.Live.Native/slang-worker.cpp'
$taskHeaderLocks = [Collections.Generic.List[IO.FileStream]]::new()
$taskArchivePath = Join-Path (Split-Path (Split-Path $SlangRoot -Parent) -Parent) '.tools/downloads/slang-2026.19-windows-x86_64.zip'
$taskArchive = [IO.File]::Open($taskArchivePath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
try {
    if ([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskArchive)) -cne 'fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33') { throw 'SHADER_COMPILER_ARCHIVE' }
    $taskArchive.Position = 0
    $taskZip = [IO.Compression.ZipArchive]::new($taskArchive, [IO.Compression.ZipArchiveMode]::Read, $true)
    try {
        foreach ($taskEntry in $taskZip.Entries | Where-Object { $_.FullName -match '^include/[^/]+\.h$' }) {
            $taskEntryStream = $taskEntry.Open()
            try { $taskExpected = [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskEntryStream)) } finally { $taskEntryStream.Dispose() }
            $taskHeader = [IO.File]::Open((Join-Path $SlangRoot $taskEntry.FullName), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
            $taskHeaderLocks.Add($taskHeader)
            if ([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskHeader)) -cne $taskExpected) { throw "SHADER_COMPILER_BYTES $($taskEntry.FullName)" }
        }
    } finally { $taskZip.Dispose() }
} catch { foreach ($taskHeader in $taskHeaderLocks) { $taskHeader.Dispose() }; throw } finally { $taskArchive.Dispose() }
$taskHeaderHash = (Get-FileHash -LiteralPath (Join-Path $SlangRoot 'include/slang.h') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskArguments = @('/nologo','/std:c++17','/O2','/EHsc','/MD','/W4','/WX','/wd4996',
    ('/DEG_SLANG_HEADER_SHA256=' + $taskHeaderHash),
    ('/I' + (Join-Path $SlangRoot 'include')),('/I' + (Join-Path $taskMsvc.FullName 'include')),
    ('/I' + (Join-Path $taskSdk 'ucrt')),('/I' + (Join-Path $taskSdk 'um')),('/I' + (Join-Path $taskSdk 'shared')),
    ('/Fo' + (Join-Path $taskCandidate 'slang-worker.obj')), $taskSource, '/link',
    ('/OUT:' + (Join-Path $taskCandidate 'slang-worker.exe')),('/IMPLIB:' + (Join-Path $taskCandidate 'slang-worker.lib')),
    ('/LIBPATH:' + (Join-Path $taskMsvc.FullName 'lib/x64')),
    ('/LIBPATH:' + (Join-Path $taskSdkLibraries 'ucrt/x64')),('/LIBPATH:' + (Join-Path $taskSdkLibraries 'um/x64')))
$taskCompilerRoot=Split-Path $taskCl -Parent
Push-Location -LiteralPath $taskCompilerRoot
try {
    if ($SdkCache) {
        . (Join-Path $PSScriptRoot 'private/build-product-cache.ps1')
        . (Join-Path $PSScriptRoot 'private/sdk-products.ps1')
        # Hash the actual transitive includes with the same defines and search
        # order as cl. A newly shadowing header must also invalidate the hit.
        $preprocessed=Join-Path $taskCandidate 'worker.i'
        $preprocess=$taskArguments[0..($taskArguments.IndexOf('/link')-1)]
        & $taskCl @preprocess /P "/Fi$preprocessed"
        if ($LASTEXITCODE -ne 0) { throw 'Native Slang bridge preprocessing failed.' }
        $inputs=@($PSCommandPath,$taskSource,$preprocessed)
        foreach ($name in 'cl.exe','link.exe','c1xx.dll','c2.dll','mspdbcore.dll') { $inputs+=Join-Path $taskCompilerRoot $name }
        foreach ($name in 'msvcrt.lib','msvcprt.lib','vcruntime.lib','oldnames.lib') { $inputs+=Join-Path $taskMsvc.FullName "lib/x64/$name" }
        $inputs+=Join-Path $taskSdkLibraries 'ucrt/x64/ucrt.lib'
        $inputs+=Join-Path $taskSdkLibraries 'um/x64/kernel32.lib'
        $options=($taskArguments -join '|').Replace($taskCandidate,'<output>')
        $digests=Get-EngineBuildParallelDigests $inputs
        $key=Get-EngineBuildHash (@($options,$env:CL,$env:_CL_,$env:LINK,$env:_LINK_,$env:LIB)+@($digests | ForEach-Object {$_.Sha256}))
        $product=Get-SdkCachedProduct 'slang-worker' $key {
            param($destination)
            & $taskCl @taskArguments
            if ($LASTEXITCODE -ne 0) { throw 'Native Slang bridge compilation failed.' }
            $null=[IO.Directory]::CreateDirectory($destination)
            [IO.File]::Move((Join-Path $taskCandidate 'slang-worker.exe'),(Join-Path $destination 'slang-worker.exe'))
        }
        [IO.File]::Copy((Join-Path $product.Path 'slang-worker.exe'),(Join-Path $taskCandidate 'slang-worker.exe'))
        Write-Output "SDK slang-worker cache hit: $($product.CacheHit)"
    } else {
        & $taskCl @taskArguments
        if ($LASTEXITCODE -ne 0) { throw 'Native Slang bridge compilation failed.' }
    }
} finally { Pop-Location; foreach ($taskHeader in $taskHeaderLocks) { $taskHeader.Dispose() } }
$taskCandidateDll = Join-Path $taskCandidate 'slang-worker.exe'
# Publish only a successful executable. A locked in-use accepted DLL causes a clear failure and stays intact.
[IO.File]::Move($taskCandidateDll,(Join-Path $taskOutput 'slang-worker.exe'),$false)
$taskReceipt = [ordered]@{ schemaVersion=1; workerAbi=1; bridgeSha256=(Get-FileHash -LiteralPath (Join-Path $taskOutput 'slang-worker.exe') -Algorithm SHA256).Hash.ToLowerInvariant(); sourceSha256=(Get-FileHash -LiteralPath $taskSource -Algorithm SHA256).Hash.ToLowerInvariant(); headerSha256=$taskHeaderHash; msvcVersion=$taskMsvc.Name; sdkVersion='10.0.26100.9169'; options='spirv;spirv_1_3;O0;column-major;global-recycle64;worker-v1' }
$taskReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'build-receipt.json') -Encoding utf8NoBOM
if (-not ([IO.Path]::GetFullPath($taskCandidate)).StartsWith($taskOutput + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Candidate cleanup escaped the bridge output directory.' }
Remove-Item -LiteralPath $taskCandidate -Recurse -Force
Write-Output (Join-Path $taskOutput 'slang-worker.exe')
