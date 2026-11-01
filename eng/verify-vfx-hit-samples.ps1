param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $taskOutput){throw 'Use a fresh output directory; previous evidence is retained.'}
foreach($taskFile in @('Engine.Core.dll','Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Silk.NET.Core.dll','Silk.NET.Vulkan.dll')){
    if(!(Test-Path -LiteralPath (Join-Path $taskProduct $taskFile))){throw "Missing accepted engine product: $taskFile"}
}
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject=Join-Path $taskRoot 'tests/Engine.Rendering.VfxHitSamples.Probe/Engine.Rendering.VfxHitSamples.Probe.csproj'
$taskProbe=Join-Path $taskOutput 'product'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$taskRuntimeArgument='-p:HitSamplesEngineRuntime='+$taskProduct
& $taskDotnet restore $taskProject --ignore-failed-sources -p:NuGetAudit=false $taskRuntimeArgument *> (Join-Path $taskOutput 'restore.log')
if($LASTEXITCODE -ne 0){throw 'Sample Probe restore failed; see restore.log.'}
& $taskDotnet build $taskProject --no-restore -p:NuGetAudit=false -p:UseSharedCompilation=false $taskRuntimeArgument -o $taskProbe *> (Join-Path $taskOutput 'build.log')
if($LASTEXITCODE -ne 0){throw 'Sample Probe build failed; see build.log.'}
& $taskDotnet (Join-Path $taskProbe 'HitSamplesProbe.dll') $taskRoot (Join-Path $taskOutput 'focused') *> (Join-Path $taskOutput 'focused.log')
$taskExit=$LASTEXITCODE
Get-Content -LiteralPath (Join-Path $taskOutput 'focused.log') -Tail 10
exit $taskExit

