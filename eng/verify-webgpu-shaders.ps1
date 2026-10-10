#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/webgpu-shaders/verify-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [string]$CompilerPath,
    [string]$FrozenSourceRoot,
    [string]$DotnetPath,
    [string]$NativeBridgePath,
    [switch]$NoRestore,
    [switch]$OfflineRestore
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Verification output must remain under this checkout.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'Use an empty verification output directory.' }
$taskToolRoots = [Collections.Generic.List[string]]::new()
if ($FrozenSourceRoot) { $taskToolRoots.Add([IO.Path]::GetFullPath($FrozenSourceRoot)) }
for ($taskAncestor = $taskRoot; $taskAncestor; $taskAncestor = Split-Path $taskAncestor -Parent) { $taskToolRoots.Add($taskAncestor) }
foreach ($taskToolRoot in $taskToolRoots) {
    if (-not $CompilerPath -and (Test-Path -LiteralPath (Join-Path $taskToolRoot '.tools/slang-2026.19/bin/slangc.exe') -PathType Leaf)) { $CompilerPath = Join-Path $taskToolRoot '.tools/slang-2026.19/bin/slangc.exe' }
    if (-not $DotnetPath -and (Test-Path -LiteralPath (Join-Path $taskToolRoot '.tools/dotnet/dotnet.exe') -PathType Leaf)) { $DotnetPath = Join-Path $taskToolRoot '.tools/dotnet/dotnet.exe' }
}
if (-not $CompilerPath) { throw 'Provide -CompilerPath pointing to the fixed Slang 2026.19 distribution.' }
if (-not $DotnetPath) { $DotnetPath = (Get-Command dotnet -ErrorAction Stop).Source }
$taskProject = Join-Path $taskRoot 'src/Engine.Rendering.WebGpu.Cook/Engine.Rendering.WebGpu.Cook.csproj'
$taskBuild = Join-Path $taskRoot 'artifacts/webgpu-shaders/build'
$taskBuildArguments = @('build', $taskProject, '-c', 'Release', '--artifacts-path', $taskBuild, '--nologo', '-v', 'minimal', '-p:NuGetLockFilePath=packages.webgpu-cook.lock.json', '-p:RestoreLockedMode=true')
if ($NoRestore) { $taskBuildArguments += '--no-restore' }
if ($OfflineRestore) { $taskBuildArguments += '-p:NuGetAudit=false' }
& $DotnetPath @taskBuildArguments
if ($LASTEXITCODE -ne 0) { throw 'WebGPU shader tool build failed.' }
$taskDll = Join-Path $taskBuild 'bin/Engine.Rendering.WebGpu.Cook/release/Engine.Rendering.WebGpu.Cook.dll'
$taskVerifyArguments = @($taskDll,'verify','--repository',$taskRoot,'--compiler',$CompilerPath,'--output',$taskOutput)
if ($NativeBridgePath) { $taskVerifyArguments += @('--native-bridge',([IO.Path]::GetFullPath($NativeBridgePath))) }
& $DotnetPath @taskVerifyArguments
if ($LASTEXITCODE -ne 0) { throw 'WebGPU shader verification failed. Inspect report.json.' }
