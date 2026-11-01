[CmdletBinding()]
param([string]$OutputDirectory, [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime = 'CoreCLR')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskRoot ('artifacts/state-checkpoint/' + [Guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
$null = New-Item -ItemType Directory -Path $OutputDirectory
$taskAot = if ($Runtime -eq 'NativeAOT') { 'true' } else { 'false' }
$taskProject = Join-Path $taskRoot 'tests/StateCheckpoint/StateCheckpoint.Tests.csproj'
& $taskDotnet restore $taskProject -r win-x64 -p:EnableGameDevelopment=true "-p:PublishAot=$taskAot" -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'restore.log')
if ($LASTEXITCODE -ne 0) { throw 'State checkpoint restore failed.' }
$taskProduct = Join-Path $OutputDirectory 'product'
if ($Runtime -eq 'NativeAOT') {
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskResult = Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments @(
        'publish', $taskProject, '--no-restore', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:EnableGameDevelopment=true', '-p:PublishAot=true', '-m:1', '-o', $taskProduct)
    $taskResult.StandardOutput + $taskResult.StandardError | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
    if ($taskResult.ExitCode -ne 0) { throw 'State checkpoint NativeAOT publish failed.' }
    & (Join-Path $taskProduct 'StateCheckpoint.Tests.exe') (Join-Path $OutputDirectory 'state') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'tests.log')
} else {
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false -p:EnableGameDevelopment=true -p:PublishAot=false -m:1 -o $taskProduct 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
    if ($LASTEXITCODE -ne 0) { throw 'State checkpoint build failed.' }
    & $taskDotnet (Join-Path $taskProduct 'StateCheckpoint.Tests.dll') (Join-Path $OutputDirectory 'state') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'tests.log')
}
if ($LASTEXITCODE -ne 0) { throw 'State checkpoint checks failed.' }
[ordered]@{ status = 'passed'; scope = 'state-checkpoint-preflight-diagnostics-cpu'; runtime = $Runtime; gpuExecuted = $false; sdkRegenerated = $false } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
