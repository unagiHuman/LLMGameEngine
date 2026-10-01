#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Shader build output must be inside the workspace.'
}
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) {
    throw 'Use an empty output directory for each shader build.'
}
$taskLockPath = Join-Path $PSScriptRoot 'shader-toolchain.json'
$taskLock = Get-Content -LiteralPath $taskLockPath -Raw | ConvertFrom-Json
$taskArchive = Join-Path $taskRoot ('.tools/downloads/' + $taskLock.archive)
$taskInstall = Join-Path $taskRoot ('.tools/slang-' + $taskLock.version)
$taskCompiler = Join-Path $taskInstall 'bin/slangc.exe'
if (-not (Test-Path -LiteralPath $taskCompiler)) { throw 'Run eng/bootstrap-shaders.ps1 first.' }
if ((Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash -ine $taskLock.sha256) {
    throw 'Shader compiler archive differs from the lock.'
}
# Prove that every executable/DLL in the installed bin directory has the bytes
# from the locked archive, rather than trusting only its printed version.
$taskZip = [IO.Compression.ZipFile]::OpenRead($taskArchive)
$taskCompilerFiles = [Collections.Generic.List[object]]::new()
try {
    foreach ($taskEntry in $taskZip.Entries | Where-Object { $_.FullName -match '^bin/[^/]+\.(exe|dll)$' }) {
        $taskInstalled = Join-Path $taskInstall $taskEntry.FullName
        $taskStream = $taskEntry.Open()
        try { $taskExpectedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream)).ToLowerInvariant() }
        finally { $taskStream.Dispose() }
        $taskActualHash = (Get-FileHash -LiteralPath $taskInstalled -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($taskActualHash -cne $taskExpectedHash) { throw ('Installed compiler file differs from archive: ' + $taskEntry.FullName) }
        $taskCompilerFiles.Add([ordered]@{ path = $taskEntry.FullName; sha256 = $taskActualHash })
    }
} finally { $taskZip.Dispose() }
if ($taskCompilerFiles.Count -eq 0) { throw 'No compiler binaries were verified.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskCommands = [Collections.Generic.List[object]]::new()
$taskProducts = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'
$taskFailure = $null
$taskVersion = $null
function Invoke-ShaderCommand {
    param([string]$Name, [string[]]$Arguments, [switch]$ExpectFailure)
    $taskLines = @(& $taskCompiler @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $taskExit = $LASTEXITCODE
    $taskPassed = $(if ($ExpectFailure) { $taskExit -ne 0 } else { $taskExit -eq 0 })
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name + '.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{ name = $Name; executable = $taskCompiler; arguments = $Arguments; exitCode = $taskExit; expected = $(if ($ExpectFailure) { 'nonzero' } else { 'zero' }); passed = $taskPassed })
    if (-not $taskPassed) { throw ('Unexpected compiler result: ' + $Name) }
    return ($taskLines -join "`n")
}
try {
    $taskVersion = Invoke-ShaderCommand 'version' @('-version')
    if ($taskVersion -notmatch [regex]::Escape($taskLock.version)) { throw 'Wrong compiler version.' }
    foreach ($taskPass in @('a', 'b')) {
        New-Item -ItemType Directory -Path (Join-Path $taskOutput $taskPass) | Out-Null
        foreach ($taskShader in @(
            @{ name='triangle.vert.spv'; source='assets/shaders/w3/triangle.slang'; entry='vertexMain'; stage='vertex' },
            @{ name='triangle.frag.spv'; source='assets/shaders/w3/triangle.slang'; entry='fragmentMain'; stage='fragment' },
            @{ name='replacement.frag.spv'; source='assets/shaders/w3/replacement.slang'; entry='fragmentMain'; stage='fragment' },
            @{ name='linear.comp.spv'; source='assets/shaders/w4/linear.slang'; entry='computeMain'; stage='compute' }
    @{ name='scene.vert.spv'; source='assets/shaders/w8/scene.slang'; entry='vertexMain'; stage='vertex' }
    @{ name='scene.frag.spv'; source='assets/shaders/w8/scene.slang'; entry='fragmentMain'; stage='fragment' }
    @{ name='course.vert.spv'; source='assets/shaders/w11/boxes.slang'; entry='vertexMain'; stage='vertex' }
    @{ name='course.frag.spv'; source='assets/shaders/w11/boxes.slang'; entry='fragmentMain'; stage='fragment' }
    @{ name='hotassets.vert.spv'; source='assets/shaders/w22/assets.slang'; entry='vertexMain'; stage='vertex' }
    @{ name='hotassets-a.frag.spv'; source='assets/shaders/w22/assets.slang'; entry='fragmentMain'; stage='fragment' }
    @{ name='hotassets-b.frag.spv'; source='assets/shaders/w22/replacement.slang'; entry='fragmentMain'; stage='fragment' }
        )) {
            $taskSource = Join-Path $taskRoot $taskShader.source
            $taskProduct = Join-Path (Join-Path $taskOutput $taskPass) $taskShader.name
            $null = Invoke-ShaderCommand ($taskPass + '-' + $taskShader.name) @(
                $taskSource, '-target', $taskLock.target, '-profile', $taskLock.profile,
                '-entry', $taskShader.entry, '-stage', $taskShader.stage, '-o', $taskProduct)
            $taskBytes = [IO.File]::ReadAllBytes($taskProduct)
            if ($taskBytes.Length -lt 20 -or $taskBytes.Length % 4 -ne 0 -or [BitConverter]::ToUInt32($taskBytes, 0) -ne 0x07230203) {
                throw ('Invalid generated SPIR-V: ' + $taskShader.name)
            }
            $taskProducts.Add([ordered]@{
                pass=$taskPass; path=($taskPass + '/' + $taskShader.name); source=$taskShader.source
                sourceSha256=(Get-FileHash -LiteralPath $taskSource -Algorithm SHA256).Hash.ToLowerInvariant()
                sha256=(Get-FileHash -LiteralPath $taskProduct -Algorithm SHA256).Hash.ToLowerInvariant(); length=$taskBytes.Length
                entryPoint=$taskShader.entry; emittedEntryPoint='main'; stage=$taskShader.stage
            })
        }
    }
    foreach ($taskProduct in $taskProducts | Where-Object pass -eq 'a') {
        $taskOther = $taskProducts | Where-Object { $_.pass -eq 'b' -and $_.source -eq $taskProduct.source -and $_.stage -eq $taskProduct.stage }
        if ($taskProduct.sha256 -cne $taskOther.sha256 -or
            -not [Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes((Join-Path $taskOutput $taskProduct.path)), [IO.File]::ReadAllBytes((Join-Path $taskOutput $taskOther.path)))) {
            throw 'Independent shader builds differ.'
        }
    }
    $taskInvalidSource = Join-Path $taskRoot 'tests/rendering/invalid.slang'
    $taskInvalidProduct = Join-Path $taskOutput 'invalid-source.spv'
    $taskDiagnostic = Invoke-ShaderCommand 'reject-invalid-source' @(
        $taskInvalidSource, '-target', $taskLock.target, '-profile', $taskLock.profile,
        '-entry', 'fragmentMain', '-stage', 'fragment', '-o', $taskInvalidProduct) -ExpectFailure
    if (Test-Path -LiteralPath $taskInvalidProduct) { throw 'Failed compiler left a shader output.' }
    if ($taskDiagnostic -notmatch 'symbolThatDoesNotExist') { throw 'Compile failure has no expected source diagnostic.' }
    # Deliberately invalid magic. The GPU probe must reject before driver use.
    [IO.File]::WriteAllBytes((Join-Path $taskOutput 'invalid.spv'), [byte[]](0,0,0,0,0,0,1,0,0,0,0,0,1,0,0,0,0,0,0,0))
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    [ordered]@{
        schemaVersion=4; suiteVersion='windows-foundation-shader-build-v2'; status=$taskStatus; failure=$taskFailure
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o'); compilerVersion=$taskVersion
        toolchainLockSha256=(Get-FileHash -LiteralPath $taskLockPath -Algorithm SHA256).Hash.ToLowerInvariant()
        archiveSha256=$taskLock.sha256; compilerFiles=@($taskCompilerFiles.ToArray())
        target=$taskLock.target; profile=$taskLock.profile; commands=@($taskCommands.ToArray()); products=@($taskProducts.ToArray())
        repeatedBuildBytesEqual=($taskStatus -eq 'passed'); invalidSourceRejected=($taskStatus -eq 'passed')
        scope='W3 graphics, W4 compute, W8 one-axis proxies, W11 3D box shaders; existing shader assets have not been provided.'
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Shader verification passed: ' + $taskOutput)
