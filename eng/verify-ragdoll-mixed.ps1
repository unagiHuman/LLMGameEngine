#Requires -Version 7.0
param([string]$Dotnet, [string]$OutputDirectory, [string]$ShaderDirectory, [switch]$VisibleSmoke)
$ErrorActionPreference = 'Stop'
$taskRepoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$Dotnet) { $Dotnet = Join-Path $taskRepoRoot '.tools/dotnet/dotnet.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $taskRepoRoot 'artifacts/ragdoll-mixed' }
$taskOutputRoot = [IO.Path]::GetFullPath($OutputDirectory, $taskRepoRoot)
$taskArtifactRoot = [IO.Path]::GetFullPath((Join-Path $taskRepoRoot 'artifacts'))
if (!$taskOutputRoot.StartsWith($taskArtifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use an artifact directory inside this checkout.' }
if ($VisibleSmoke -and !$ShaderDirectory) { throw 'Visible smoke requires fixed --ShaderDirectory.' }
if ($VisibleSmoke) {
    $taskShaders = [IO.Path]::GetFullPath($ShaderDirectory, $taskRepoRoot)
    foreach ($taskShaderName in @('forward.vert.spv', 'forward.frag.spv', 'shadow.vert.spv', 'ui.vert.spv', 'ui.frag.spv', 'forward.frag.spv.reflection.json')) {
        $taskShaderFile = Join-Path $taskShaders $taskShaderName
        if (!(Test-Path -LiteralPath $taskShaderFile -PathType Leaf)) { throw "Missing fixed shader: $taskShaderFile" }
        $taskShaderInfo = Get-Item -LiteralPath $taskShaderFile
        if ($taskShaderName.EndsWith('.spv') -and ($taskShaderInfo.Length -lt 20 -or $taskShaderInfo.Length -gt 1MB -or $taskShaderInfo.Length % 4 -ne 0)) { throw "Invalid fixed shader size: $taskShaderFile" }
    }
}
[IO.Directory]::CreateDirectory($taskOutputRoot) | Out-Null
$taskWorkRoot = Join-Path $taskOutputRoot ('.work-' + [Guid]::NewGuid().ToString('N'))
$taskBuildRoot = Join-Path $taskWorkRoot 'build'
$taskRunRoot = Join-Path $taskOutputRoot ('run-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($taskWorkRoot) | Out-Null
[IO.Directory]::CreateDirectory($taskRunRoot) | Out-Null
$taskEnvironment = @{}
foreach ($name in @('DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'DOTNET_NOLOGO', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH', 'DOTNET_TieredCompilation')) {
    $taskEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
try {
    $env:DOTNET_CLI_HOME = Join-Path $taskWorkRoot 'cli'
    $env:NUGET_PACKAGES = Join-Path $taskRepoRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $taskProjectLines = @('Samples.PhysicsController', 'Engine.Physics.Lab', 'Engine.DebugConsole') | ForEach-Object {
        '<ProjectReference Include="' + [Security.SecurityElement]::Escape((Join-Path $taskRepoRoot "src/$_/$_.csproj")) + '" ReferenceOutputAssembly="false" />'
    }
    $taskSolution = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>' + [Environment]::NewLine + ($taskProjectLines -join [Environment]::NewLine) + [Environment]::NewLine + '</ItemGroup></Project>'
    $taskSolutionPath = Join-Path $taskWorkRoot 'Mixed.csproj'
    [IO.File]::WriteAllText($taskSolutionPath, $taskSolution, [Text.UTF8Encoding]::new($false))
    & $Dotnet build $taskSolutionPath --configuration Release --artifacts-path $taskBuildRoot -p:EnableGameDevelopment=true `
        -p:UseSharedCompilation=false -m:1 -nodeReuse:false -p:RestorePackagesWithLockFile=false `
        "-p:NuGetLockFilePath=$(Join-Path $taskWorkRoot 'unused.lock.json')" -p:RestoreLockedMode=false -p:NuGetAudit=false --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Mixed ragdoll focused build failed.' }
    $taskSample = Join-Path $taskBuildRoot 'bin/Samples.PhysicsController/release/Samples.PhysicsController.dll'
    $taskLab = Join-Path $taskBuildRoot 'bin/Engine.Physics.Lab/release/Engine.Physics.Lab.dll'
    $taskConsole = Join-Path $taskBuildRoot 'bin/Engine.DebugConsole/release/Engine.DebugConsole.dll'
    # Fixed tiering only in this short CPU comparison process, never as a production default.
    $env:DOTNET_TieredCompilation = '0'
    & $Dotnet $taskSample --verify-ragdoll-mixed --output (Join-Path $taskRunRoot 'focused')
    if ($LASTEXITCODE -ne 0) { throw 'Mixed ragdoll focused verification failed.' }
    [Environment]::SetEnvironmentVariable('DOTNET_TieredCompilation', $taskEnvironment['DOTNET_TieredCompilation'], 'Process')
    & $Dotnet $taskLab --ragdoll-mixed-only --output (Join-Path $taskRunRoot 'lab-cpu')
    if ($LASTEXITCODE -ne 0) { throw 'Mixed ragdoll Lab CPU verification failed.' }
    if ($VisibleSmoke) {
        & $Dotnet $taskLab --ragdoll-mixed-gpu-smoke --shaders $taskShaders --log-level test --output (Join-Path $taskRunRoot 'lab-visible')
        if ($LASTEXITCODE -ne 0) { throw 'Mixed ragdoll Lab visible smoke failed.' }
        & $Dotnet $taskConsole --physics-development --profile ragdoll-mixed --root $taskRepoRoot `
            --project (Join-Path $taskRepoRoot 'src/Samples.PhysicsController/Samples.PhysicsController.csproj') `
            --program $taskSample --shaders $taskShaders --runtime CoreCLR --log-level test --verify --output (Join-Path $taskRunRoot 'console-visible')
        if ($LASTEXITCODE -ne 0) { throw 'Mixed ragdoll Console visible smoke failed.' }
    }
    $taskProducts = @('Samples.PhysicsController', 'Engine.Physics.Lab', 'Engine.DebugConsole') | ForEach-Object {
        $productName = $_
        Get-ChildItem -LiteralPath (Join-Path $taskBuildRoot "bin/$productName/release") -Filter '*.dll' -File | Sort-Object Name | ForEach-Object {
            [ordered]@{ product=$productName; file=$_.Name; bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
        }
    }
    [IO.File]::WriteAllText((Join-Path $taskRunRoot 'products.json'), (ConvertTo-Json -InputObject @($taskProducts) -Depth 4), [Text.UTF8Encoding]::new($false))
    Write-Output "Mixed ragdoll checks passed: $taskRunRoot"
}
finally {
    foreach ($name in $taskEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $taskEnvironment[$name], 'Process') }
    $taskResolvedWork = [IO.Path]::GetFullPath($taskWorkRoot)
    if (!$taskResolvedWork.StartsWith($taskOutputRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid task cleanup path.' }
    if (Test-Path -LiteralPath $taskResolvedWork) {
        $taskCleanupItems = @(Get-ChildItem -LiteralPath $taskResolvedWork -Recurse -Force)
        if ((Get-Item -LiteralPath $taskResolvedWork).Attributes -band [IO.FileAttributes]::ReparsePoint -or @($taskCleanupItems | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Task cleanup contains an unexpected reparse point.' }
        $taskCleanupFiles = @($taskCleanupItems | Where-Object { !$_.PSIsContainer })
        $taskCleanupRecord = [ordered]@{ scope='task-only build, obj and CLI home'; files=$taskCleanupFiles.Count; bytes=($taskCleanupFiles | Measure-Object -Property Length -Sum).Sum; path=$taskResolvedWork }
        Remove-Item -LiteralPath $taskResolvedWork -Recurse -Force
        $taskCleanupRecord['deleted'] = !(Test-Path -LiteralPath $taskResolvedWork)
        [IO.File]::WriteAllText((Join-Path $taskRunRoot 'build-cleanup.json'), (ConvertTo-Json -InputObject $taskCleanupRecord -Depth 3), [Text.UTF8Encoding]::new($false))
    }
}
