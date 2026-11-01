[CmdletBinding()]
param([string]$OutputDirectory, [string]$Dotnet)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not $Dotnet) { $Dotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskRoot ('artifacts/scene-foundation/' + [Guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
$null = New-Item -ItemType Directory -Path $OutputDirectory
Push-Location -LiteralPath $taskRoot
try {
    $taskProject = 'tests/SceneFoundation/SceneFoundation.Tests.csproj'
    & $Dotnet restore $taskProject -r win-x64 --locked-mode --disable-parallel -m:1 -p:EnableGameDevelopment=true -p:NuGetAudit=false 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'restore.log')
    if ($LASTEXITCODE -ne 0) { throw 'Scene foundation restore failed.' }
    & $Dotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false -p:EnableGameDevelopment=true -m:1 -o (Join-Path $OutputDirectory 'product') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
    if ($LASTEXITCODE -ne 0) { throw 'Scene foundation build failed.' }
    & $Dotnet (Join-Path $OutputDirectory 'product/SceneFoundation.Tests.dll') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'tests.log')
    if ($LASTEXITCODE -ne 0) { throw 'Scene foundation checks failed.' }
    [ordered]@{ status = 'passed'; scope = 'scene-foundation-windows-coreclr-cpu'; gpuExecuted = $false; sdkRegenerated = $false; nativeAotExecuted = $false } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output $OutputDirectory
}
finally { Pop-Location }
