param([string]$Dotnet, [string]$OutputDirectory, [switch]$Benchmark)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$Dotnet) { $Dotnet = Join-Path $repoRoot '.tools/dotnet/dotnet.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repoRoot 'artifacts/physics-island-jobs' }
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'artifacts'))
if (!$outputRoot.StartsWith($artifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Physics Island Jobs reports must be written inside this checkout artifacts directory.'
}
[IO.Directory]::CreateDirectory($outputRoot) | Out-Null
$workRoot = Join-Path $outputRoot ('.work-' + [Guid]::NewGuid().ToString('N'))
$buildRoot = Join-Path $workRoot 'build'
$priorEnvironment = @{}
foreach ($name in @('DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'DOTNET_NOLOGO', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH')) {
    $priorEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
try {
    $env:DOTNET_CLI_HOME = Join-Path $workRoot 'cli'
    $env:NUGET_PACKAGES = Join-Path $repoRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    & $Dotnet build (Join-Path $repoRoot 'src/Engine.Physics.JobsProbe/Engine.Physics.JobsProbe.csproj') --configuration Release --artifacts-path $buildRoot `
        -p:UseSharedCompilation=false -m:1 -nodeReuse:false -p:RestorePackagesWithLockFile=false `
        "-p:NuGetLockFilePath=$(Join-Path $workRoot 'unused.lock.json')" -p:RestoreLockedMode=false -p:NuGetAudit=false --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Physics Island Jobs focused build failed.' }
    $probe = Join-Path $buildRoot 'bin/Engine.Physics.JobsProbe/release/Engine.Physics.JobsProbe.dll'
    $report = (& $Dotnet $probe) -join [Environment]::NewLine
    $probeExitCode = $LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $outputRoot 'report.json'), $report, [Text.UTF8Encoding]::new($false))
    $result = $report | ConvertFrom-Json
    if ($probeExitCode -ne 0 -or !$result.passed) { throw 'Physics Island Jobs focused probe failed; see report.json.' }
    $products = Get-ChildItem -LiteralPath (Split-Path $probe) -File -Filter '*.dll' | Sort-Object Name | ForEach-Object {
        [ordered]@{ file = $_.Name; bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    [IO.File]::WriteAllText((Join-Path $outputRoot 'products.json'), (ConvertTo-Json -InputObject @($products) -Depth 4), [Text.UTF8Encoding]::new($false))
    $serial = (& $Dotnet $probe --serial-only) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0) { throw 'Serial physics dump failed.' }
    [IO.File]::WriteAllText((Join-Path $outputRoot 'serial.json'), $serial, [Text.UTF8Encoding]::new($false))
    if ($Benchmark) {
        $priorTiering = [Environment]::GetEnvironmentVariable('DOTNET_TieredCompilation', 'Process')
        try {
            $env:DOTNET_TieredCompilation = '0'
            $timing = (& $Dotnet $probe --benchmark) -join [Environment]::NewLine
            if ($LASTEXITCODE -ne 0) { throw 'Physics benchmark failed.' }
            [IO.File]::WriteAllText((Join-Path $outputRoot 'benchmark.json'), $timing, [Text.UTF8Encoding]::new($false))
        }
        finally { [Environment]::SetEnvironmentVariable('DOTNET_TieredCompilation', $priorTiering, 'Process') }
    }
    Write-Output "Physics Island Jobs passed: $($result.checkCount) checks; report: $(Join-Path $outputRoot 'report.json')"
}
finally {
    foreach ($name in $priorEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $priorEnvironment[$name], 'Process') }
    # Only the fresh, exact helper-owned directory is removed; shared tools/packages remain.
    $resolvedWorkRoot = [IO.Path]::GetFullPath($workRoot)
    if (!$resolvedWorkRoot.StartsWith($outputRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid cleanup path.' }
    if (Test-Path -LiteralPath $resolvedWorkRoot) { Remove-Item -LiteralPath $resolvedWorkRoot -Recurse -Force }
}
