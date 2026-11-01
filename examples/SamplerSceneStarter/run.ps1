[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineProductRoot, [Parameter(Mandatory)][string]$VulkanProductRoot,
    [Parameter(Mandatory)][string]$LegacyMaterial, [Parameter(Mandatory)][string]$Shaders, [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$MaterialPackage, [string]$Model)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not $MaterialPackage) { $MaterialPackage = $taskRoot }
$EngineProductRoot = [IO.Path]::GetFullPath($EngineProductRoot); $VulkanProductRoot = [IO.Path]::GetFullPath($VulkanProductRoot)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
$null = New-Item -ItemType Directory -Path $OutputDirectory
$taskProject = Join-Path $PSScriptRoot 'SamplerSceneStarter.csproj'
& $taskDotnet restore $taskProject -r win-x64 -p:EnableGameDevelopment=true -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'restore.log')
if ($LASTEXITCODE -ne 0) { throw 'Sampler starter restore failed.' }
$taskProduct = Join-Path $OutputDirectory 'product'
& $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false -p:EnableGameDevelopment=true "-p:EngineProductRoot=$EngineProductRoot" "-p:VulkanProductRoot=$VulkanProductRoot" -m:1 -o $taskProduct 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
if ($LASTEXITCODE -ne 0) { throw 'Sampler starter build failed.' }
Get-ChildItem -LiteralPath $VulkanProductRoot -Filter 'Silk.NET*.dll' | Copy-Item -Destination $taskProduct
$taskArguments=@((Join-Path $taskProduct 'SamplerSceneStarter.dll'),([IO.Path]::GetFullPath($MaterialPackage)),([IO.Path]::GetFullPath($Shaders)),(Join-Path $OutputDirectory 'capture'),([IO.Path]::GetFullPath($LegacyMaterial)))
if($Model){$taskArguments+=([IO.Path]::GetFullPath($Model))}
& $taskDotnet @taskArguments 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'run.log')
if ($LASTEXITCODE -ne 0) { throw 'Sampler starter execution failed.' }

