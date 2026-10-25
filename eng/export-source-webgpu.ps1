#Requires -Version 7.0
# CoreCLR exports original public declarations; Shader Cook and NativeAOT remain explicit subsequent steps.
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
try{
    if($args.Count-eq1-and$args[0]-ceq'--help'){Write-Output 'render export-source --manifest <live.json> [--configuration <owned-values.json>] [--execution-policy legacy-eager|webgpu-scoped-v1|webgpu-scoped-v2|webgpu-scoped-v4] [--volume-downsample 0|1|2|3] [--volume-space-skip true|false] [--volume-transmittance-cutoff 0..0.01] [--geometry-grid-downsample 0|1|2] [--geometry-distance-lod true|false] --output <new-directory>. WebGPU defaults: volume-space-skip=true, volume-transmittance-cutoff=0.';exit 0}
    $taskOptions=@{};for($taskI=0;$taskI-lt$args.Count;$taskI+=2){if($taskI+1-ge$args.Count-or$args[$taskI]-cnotin@('--manifest','--configuration','--execution-policy','--volume-downsample','--volume-space-skip','--volume-transmittance-cutoff','--geometry-grid-downsample','--geometry-distance-lod','--output')-or$taskOptions.ContainsKey($args[$taskI])){throw 'Use unique source export option/value pairs.'};$taskOptions[$args[$taskI]]=$args[$taskI+1]}
    if(-not$taskOptions['--manifest']-or-not$taskOptions['--output']){throw 'render export-source --manifest <live.json> [--configuration <owned-values.json>] --output <new-directory>'}
    $taskCaller=(Get-Location).ProviderPath;$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output'],$taskCaller)
    if(Test-Path -LiteralPath $taskOutput){throw 'Use a new source export directory.'}
    $taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
    $taskDotnet=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe';Set-WebGpuBuildHostEnvironment $taskRoot
    $taskProject=Join-Path $taskRoot 'src/Engine.Rendering.WebGpu.Source/Engine.Rendering.WebGpu.Source.csproj';$taskArtifacts=Join-Path $taskRoot '.cache/webgpu-source-build'
    $taskBuild=@('build',$taskProject,'-c','Release','--artifacts-path',$taskArtifacts,'-p:PublishAot=false','-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false','-v','minimal')+@(Get-WebGpuPortableBuildArguments $taskRoot $taskProject)+@('-p:RestoreLockedMode=false')
    Push-Location -LiteralPath $taskRoot
    try{& $taskDotnet @taskBuild *> (Join-Path $taskStage 'build.log');$taskExit=$LASTEXITCODE}finally{Pop-Location}
    if($taskExit-ne0){throw ('Source exporter build failed; logs: '+$taskStage)}
    $taskToolArgs=@('--manifest',[IO.Path]::GetFullPath($taskOptions['--manifest'],$taskCaller),'--output',(Join-Path $taskStage 'declarations'))
    if($taskOptions['--configuration']){$taskToolArgs+=@('--configuration',[IO.Path]::GetFullPath($taskOptions['--configuration'],$taskCaller))}
    if($taskOptions['--execution-policy']){$taskToolArgs+=@('--execution-policy',$taskOptions['--execution-policy'])}
    if($taskOptions['--volume-downsample']){$taskToolArgs+=@('--volume-downsample',$taskOptions['--volume-downsample'])}
    if($taskOptions.ContainsKey('--volume-space-skip')){$taskToolArgs+=@('--volume-space-skip',$taskOptions['--volume-space-skip'])}
    if($taskOptions.ContainsKey('--volume-transmittance-cutoff')){$taskToolArgs+=@('--volume-transmittance-cutoff',$taskOptions['--volume-transmittance-cutoff'])}
    if($taskOptions.ContainsKey('--geometry-grid-downsample')){$taskToolArgs+=@('--geometry-grid-downsample',$taskOptions['--geometry-grid-downsample'])}
    if($taskOptions.ContainsKey('--geometry-distance-lod')){$taskToolArgs+=@('--geometry-distance-lod',$taskOptions['--geometry-distance-lod'])}
    & $taskDotnet (Join-Path $taskArtifacts 'bin/Engine.Rendering.WebGpu.Source/release/Engine.Rendering.WebGpu.Source.dll') @taskToolArgs *> (Join-Path $taskStage 'export.log')
    if($LASTEXITCODE-ne0){throw ('Source capture failed; logs and candidate: '+$taskStage)}
    Move-Item -LiteralPath (Join-Path $taskStage 'declarations') -Destination $taskOutput
    foreach($taskLog in @('build.log','export.log')){Move-Item -LiteralPath (Join-Path $taskStage $taskLog) -Destination (Join-Path $taskOutput $taskLog)}
    Remove-Item -LiteralPath $taskStage
    Write-Output ('Source declarations: '+$taskOutput)
    exit 0
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
