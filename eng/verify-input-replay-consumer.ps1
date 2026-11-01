[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EngineProductRoot,
    [string]$OutputDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime = 'CoreCLR'
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot = [IO.Path]::GetFullPath($EngineProductRoot)
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskRoot ('artifacts/input-replay-consumer/' + [Guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
$null = New-Item -ItemType Directory -Path $OutputDirectory
$taskProject = Join-Path $taskRoot 'examples/InputReplayStarter/InputReplayStarter.csproj'
$taskAot = if ($Runtime -eq 'NativeAOT') { 'true' } else { 'false' }
$taskProperties = @('-p:EnableGameDevelopment=true', "-p:PublishAot=$taskAot", "-p:EngineProductRoot=$EngineProductRoot")
& $taskDotnet restore $taskProject -r win-x64 @taskProperties -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1 | Tee-Object (Join-Path $OutputDirectory 'restore.log')
if ($LASTEXITCODE -ne 0) { throw 'Input replay consumer restore failed.' }
$taskItems = & $taskDotnet msbuild $taskProject @taskProperties -getItem:Compile,ProjectReference
if ($LASTEXITCODE -ne 0) { throw 'Compile item query failed.' }
$taskItems | Set-Content -LiteralPath (Join-Path $OutputDirectory 'items.json') -Encoding utf8
$taskParsed = ($taskItems -join [Environment]::NewLine) | ConvertFrom-Json
if (@($taskParsed.Items.ProjectReference).Count -ne 0 -or @($taskParsed.Items.Compile).Count -ne 2) { throw 'Consumer engine source boundary changed.' }
$taskProduct = Join-Path $OutputDirectory 'product'
if ($Runtime -eq 'NativeAOT') {
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskResult = Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments (
        @('publish', $taskProject, '--no-restore', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true') + $taskProperties + @('-m:1', '-o', $taskProduct))
    $taskResult.StandardOutput + $taskResult.StandardError | Tee-Object (Join-Path $OutputDirectory 'build.log')
    if ($taskResult.ExitCode -ne 0) { throw 'Input replay consumer NativeAOT publish failed.' }
    & (Join-Path $taskProduct 'InputReplayStarter.exe') record (Join-Path $OutputDirectory 'record') 2>&1 | Tee-Object (Join-Path $OutputDirectory 'record.log')
    if ($LASTEXITCODE -ne 0) { throw 'Input recording consumer failed.' }
    & (Join-Path $taskProduct 'InputReplayStarter.exe') replay (Join-Path $OutputDirectory 'record/input.json') (Join-Path $OutputDirectory 'replay') 2>&1 | Tee-Object (Join-Path $OutputDirectory 'replay.log')
} else {
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false @taskProperties -m:1 -o $taskProduct 2>&1 | Tee-Object (Join-Path $OutputDirectory 'build.log')
    if ($LASTEXITCODE -ne 0) { throw 'Input replay consumer build failed.' }
    & $taskDotnet (Join-Path $taskProduct 'InputReplayStarter.dll') record (Join-Path $OutputDirectory 'record') 2>&1 | Tee-Object (Join-Path $OutputDirectory 'record.log')
    if ($LASTEXITCODE -ne 0) { throw 'Input recording consumer failed.' }
    & $taskDotnet (Join-Path $taskProduct 'InputReplayStarter.dll') replay (Join-Path $OutputDirectory 'record/input.json') (Join-Path $OutputDirectory 'replay') 2>&1 | Tee-Object (Join-Path $OutputDirectory 'replay.log')
}
if ($LASTEXITCODE -ne 0) { throw 'Input playback consumer failed.' }
$taskFiles = foreach ($taskName in @('input.json', 'logic.bin')) {
    $taskRecorded = Join-Path $OutputDirectory "record/$taskName"
    $taskReplayed = Join-Path $OutputDirectory "replay/$taskName"
    $taskHash = (Get-FileHash -LiteralPath $taskRecorded -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($taskHash -ne (Get-FileHash -LiteralPath $taskReplayed -Algorithm SHA256).Hash.ToLowerInvariant()) { throw "Replayed content differs: $taskName" }
    [ordered]@{ name = $taskName; bytes = (Get-Item -LiteralPath $taskRecorded).Length; sha256 = $taskHash; recordReplayEqual = $true }
}
[ordered]@{ status = 'passed'; runtime = $Runtime; engineProjectReferences = 0; gameCompileItems = 2;
    separateProcesses = $true; gpuExecuted = $false; files = @($taskFiles);
    inputProducts = @(Get-ChildItem -LiteralPath $EngineProductRoot -Filter 'Engine.*.dll' | ForEach-Object {
        [ordered]@{ path = $_.FullName; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
