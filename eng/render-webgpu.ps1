#Requires -Version 7.0
# Common rendering publication uses the CoreCLR build host; no Emscripten or game runtime is required.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
try {
    $taskDotnet=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe'
    $taskOptions=@{}
    for($taskI=1;$taskI-lt$args.Count;$taskI+=2){if($taskI+1-ge$args.Count-or$taskOptions.ContainsKey($args[$taskI])){throw 'Use unique option/value pairs.'};$taskOptions[$args[$taskI]]=$args[$taskI+1]}
    $taskCommand=$args[0]
    if($taskCommand-ceq'example-webgpu'){
        if(-not$taskOptions['--output']-or@($taskOptions.Keys|Where-Object{$_-cnotin@('--output','--recipe')}).Count){throw 'render example-webgpu --output <new-directory> [--recipe scene|view-material|motion|motion-history|gbuffer|gbuffer-uv|geometry-motion|layer|lighting|cube|shadow|ibl]'}
        $taskToolArgs=@('example','--output',[IO.Path]::GetFullPath($taskOptions['--output'],$taskRoot))
        if($taskOptions['--recipe']){$taskToolArgs+=@('--recipe',$taskOptions['--recipe'])}
    } elseif($taskCommand-ceq'publish'){
        if($taskOptions['--target']-cne'webgpu'-or-not$taskOptions['--plan']-or-not$taskOptions['--scene']-or-not$taskOptions['--output']-or@($taskOptions.Keys|Where-Object{$_-cnotin@('--target','--plan','--scene','--output','--image-filter-tiling','--screen-tile-classification','--zero-interval-reuse','--sample-specialization','--fixed-field-downsample')}).Count){throw 'render publish --plan <json> --scene <json> --target webgpu --output <new-directory> [--image-filter-tiling true|false] [--screen-tile-classification true|false] [--zero-interval-reuse true|false] [--sample-specialization true|false] [--fixed-field-downsample 0|1|2]'}
        $taskCompiler=Find-WebGpuTool $taskRoot '.tools/slang-2026.19/bin/slangc.exe'
        $taskToolArgs=@('publish','--plan',[IO.Path]::GetFullPath($taskOptions['--plan'],$taskRoot),'--scene',[IO.Path]::GetFullPath($taskOptions['--scene'],$taskRoot),'--output',[IO.Path]::GetFullPath($taskOptions['--output'],$taskRoot),'--repository',$taskRoot,'--compiler',$taskCompiler,'--cache',(Join-Path $taskRoot '.cache/webgpu-shader-cook'))
        if($taskOptions.ContainsKey('--image-filter-tiling')){$taskToolArgs+=@('--image-filter-tiling',$taskOptions['--image-filter-tiling'])}
        foreach($taskCookFlag in @('--screen-tile-classification','--zero-interval-reuse','--sample-specialization','--fixed-field-downsample')){if($taskOptions.ContainsKey($taskCookFlag)){$taskToolArgs+=@($taskCookFlag,$taskOptions[$taskCookFlag])}}
    } else {throw 'Use render example-webgpu or render publish.'}
    Set-WebGpuBuildHostEnvironment $taskRoot
    $taskArtifacts=Join-Path $taskRoot '.cache/webgpu-authoring-build'
    $taskProject=Join-Path $taskRoot 'src/Engine.Rendering.WebGpu.Tool/Engine.Rendering.WebGpu.Tool.csproj'
    $taskBuild=@('build',$taskProject,'-c','Release','--artifacts-path',$taskArtifacts,'-p:PublishAot=false','-p:NuGetAudit=false','-m:1','-nr:false','-p:UseSharedCompilation=false','-v','minimal')
    if($IsLinux){$taskBuild+=@(Get-WebGpuPortableBuildArguments $taskRoot $taskProject)}
    else{$taskBuild+='-p:NuGetLockFilePath=packages.webgpu-cook.lock.json';if(Test-Path -LiteralPath (Join-Path (Split-Path $taskProject -Parent) 'packages.webgpu-cook.lock.json')){$taskBuild+='-p:RestoreLockedMode=true'}}
    & $taskDotnet @taskBuild;if($LASTEXITCODE-ne0){throw 'WebGPU common rendering tool build failed.'}
    & $taskDotnet (Join-Path $taskArtifacts 'bin/Engine.Rendering.WebGpu.Tool/release/Engine.Rendering.WebGpu.Tool.dll') @taskToolArgs
    if($LASTEXITCODE-ne0){exit $LASTEXITCODE}
    if($taskCommand-ceq'publish'){
        $taskSourceRoot=Split-Path ([IO.Path]::GetFullPath($taskOptions['--plan'],$taskRoot)) -Parent
        if(Test-Path -LiteralPath (Join-Path $taskSourceRoot 'source-game.json')){
            $taskPublished=[IO.Path]::GetFullPath($taskOptions['--output'],$taskRoot)
            foreach($taskSourceName in @('source-game.json','source-export-receipt.json','runtime-game.cs','runtime-sources')){Copy-Item -LiteralPath (Join-Path $taskSourceRoot $taskSourceName) -Destination (Join-Path $taskPublished $taskSourceName) -Recurse}
        }
        Write-Output ('Preview: node eng/webgpu-preview.cjs '+$taskOptions['--output'])
    }
    exit 0
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
