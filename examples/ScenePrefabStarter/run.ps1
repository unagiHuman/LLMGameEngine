[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineProductRoot, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot = [IO.Path]::GetFullPath($EngineProductRoot)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
foreach ($taskName in @('Core','Contracts','Gameplay','Simulation','Rendering')) {
    if (-not (Test-Path -LiteralPath (Join-Path $EngineProductRoot "Engine.$taskName.dll"))) { throw "Missing Engine.$taskName.dll" }
}
$null = New-Item -ItemType Directory -Path $OutputDirectory
$taskProject = Join-Path $PSScriptRoot 'ScenePrefabStarter.csproj'
& $taskDotnet restore $taskProject -r win-x64 --locked-mode --disable-parallel -m:1 -p:EnableGameDevelopment=true -p:NuGetAudit=false 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'restore.log')
if ($LASTEXITCODE -ne 0) { throw 'Starter restore failed.' }
& $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false -m:1 -p:EnableGameDevelopment=true "-p:EngineProductRoot=$EngineProductRoot" -o (Join-Path $OutputDirectory 'product') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
if ($LASTEXITCODE -ne 0) { throw 'Starter build failed.' }
& $taskDotnet (Join-Path $OutputDirectory 'product/ScenePrefabStarter.dll') (Join-Path $OutputDirectory 'state') 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'run.log')
if ($LASTEXITCODE -ne 0) { throw 'Starter run failed.' }
