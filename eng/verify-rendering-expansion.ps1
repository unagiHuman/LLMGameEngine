#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[string]$ShaderDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new workspace directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskSurfaceKey=$null;$taskWarmKey=$null
function Invoke-Expansion([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskText=$taskStdout.GetAwaiter().GetResult();[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskText+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;expectedExit=$ExpectedExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne$ExpectedExit){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
    $taskText
}
try{
    $null=Invoke-Expansion 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskRaw=Join-Path $taskOutput 'checker.rgba';$taskPixels=[byte[]]::new(4*4*4);for($taskPixel=0;$taskPixel-lt16;$taskPixel++){$taskAt=$taskPixel*4;$taskPixels[$taskAt]=[byte]$(if($taskPixel%2-eq0){32}else{224});$taskPixels[$taskAt+1]=80;$taskPixels[$taskAt+2]=160;$taskPixels[$taskAt+3]=255};[IO.File]::WriteAllBytes($taskRaw,$taskPixels)
    $taskShaders=$null
    if($Gpu){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($ShaderDirectory)){$ShaderDirectory}else{Join-Path $taskRoot $ShaderDirectory}));if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'forward.vert.spv'))){throw 'Fixed shader directory is missing.'}}
        else{$taskShaderOutput=Join-Path $taskOutput 'shaders';$null=Invoke-Expansion 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaderOutput);$taskShaders=Join-Path $taskShaderOutput 'a'}
    }
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        $null=Invoke-Expansion ('build-'+$taskMode) $taskDotnet @($(if($taskMode-ceq'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'})
        $taskPrefix=@();if($taskMode-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
        $taskSurface=Join-Path $taskOutput ($taskMode+'-surface');$taskWarm=Join-Path $taskOutput ($taskMode+'-warm')
        foreach($taskPreset in @('surface','warm')){
            $taskPackageOutput=$(if($taskPreset-ceq'surface'){$taskSurface}else{$taskWarm})
            $taskCook=Invoke-Expansion ($taskMode+'-cook-'+$taskPreset) $taskHost ($taskPrefix+@('--shader','material','build','--preset',$taskPreset,'--vertex',$(if($taskPreset-ceq'surface'){'identity'}else{'stretch'}),'--output',$taskPackageOutput,'--engine-root',$taskRoot))|ConvertFrom-Json
            if($taskCook.status-cne'passed'){throw 'Material Cook rejected.'}
            if($taskPreset-ceq'surface'){if($null-ne$taskSurfaceKey-and$taskSurfaceKey-cne$taskCook.cacheKey){throw 'Surface package differs across Runtime.'};$taskSurfaceKey=$taskCook.cacheKey}
            else{if($null-ne$taskWarmKey-and$taskWarmKey-cne$taskCook.cacheKey){throw 'Warm package differs across Runtime.'};$taskWarmKey=$taskCook.cacheKey}
        }
        foreach($taskStage in @('fragment','vertex')){
            $taskInspection=Invoke-Expansion ($taskMode+'-inspect-'+$taskStage) $taskHost ($taskPrefix+@('--shader','material','inspect','--package',(Join-Path $taskSurface 'package.json'),'--stage',$taskStage,'--node','1'))|ConvertFrom-Json
            if($taskInspection.status-cne'passed'-or$taskInspection.inspection.stage.ToLowerInvariant()-cne$taskStage-or$taskInspection.inspection.nodes.Count-gt17){throw 'Material node inspection rejected.'}
        }
        $taskInvalid=Join-Path $taskOutput ($taskMode+'-invalid-vertex');$taskCompileFailure=Invoke-Expansion ($taskMode+'-compiler-rejection') $taskHost ($taskPrefix+@('--shader','material','build','--vertex-graph',(Join-Path $taskRoot 'tests/rendering/material-invalid-vertex.ir.json'),'--output',$taskInvalid,'--engine-root',$taskRoot)) 1|ConvertFrom-Json
        if($taskCompileFailure.failure-cne'MATERIAL_COMPILER'-or$taskCompileFailure.diagnostics[0].nodeId-ne2-or$taskCompileFailure.diagnostics[0].source.symbol-cne'engineVertex/node/2'-or$taskCompileFailure.diagnostics[0].hint-cnotmatch'stage=Vertex; generatedLine=12'-or(Test-Path -LiteralPath (Join-Path $taskInvalid 'package.json'))){throw 'Actual compiler error did not map to the authored Vertex node.'}
        $taskTexture=Join-Path $taskOutput ($taskMode+'-texture');$taskTextureCook=Invoke-Expansion ($taskMode+'-texture-build') $taskHost ($taskPrefix+@('--shader','texture','build','--rgba',$taskRaw,'--width','4','--height','4','--filter','linear','--address','repeat','--mips','true','--output',$taskTexture))|ConvertFrom-Json
        $taskTextureInfo=Invoke-Expansion ($taskMode+'-texture-inspect') $taskHost ($taskPrefix+@('--shader','texture','inspect','--texture',(Join-Path $taskTexture 'texture.ftx2')))|ConvertFrom-Json
        if($taskTextureCook.contentSha256-cne$taskTextureInfo.contentSha256-or$taskTextureInfo.mips.Count-ne3-or$taskTextureInfo.logicalBytes-ne84){throw 'Texture CLI cook/inspect differs.'}
        $taskRun=Join-Path $taskOutput $taskMode;$taskRunArgs=$taskPrefix+@('--verify-expansion','--output',$taskRun)
        if($Gpu){$taskRunArgs+=@('--gpu','--shaders',$taskShaders,'--material',(Join-Path $taskSurface 'package.json'),'--warm-material',(Join-Path $taskWarm 'package.json'))}
        $null=Invoke-Expansion ('run-'+$taskMode) $taskHost $taskRunArgs
        $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if($taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId){throw 'Process identity differs.'}
        foreach($taskFile in $taskReport.buildFiles){if((Get-FileHash -LiteralPath (Join-Path $taskProduct $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Build identity differs.'}}
        if($Gpu-and@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU resources remain live.'}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;teardowns=@($taskReport.teardowns).Count;report=([IO.Path]::GetRelativePath($taskOutput,$taskReportPath));sha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant()})
        if($Gpu){
            $null=Invoke-Expansion ($taskMode+'-texture-capture') $taskHost ($taskPrefix+@('--gpu','--shaders',$taskShaders,'--material',(Join-Path $taskSurface 'package.json'),'--texture',(Join-Path $taskTexture 'texture.ftx2'),'--output',(Join-Path $taskOutput ($taskMode+'-texture-capture'))))
            $taskQuery=Invoke-Expansion ($taskMode+'-material-frame') $taskHost ($taskPrefix+@('--shader','frame','--report',$taskReportPath,'--pass','forward-pass','--material-package',(Join-Path $taskSurface 'package.json')))|ConvertFrom-Json
            if($taskQuery.status-cne'passed'-or$taskQuery.shader.cacheKey-cne$taskSurfaceKey-or$taskQuery.shader.stage-cne'fragment'){throw 'Frame material provenance query rejected.'}
            $taskBadQuery=Invoke-Expansion ($taskMode+'-material-frame-mismatch') $taskHost ($taskPrefix+@('--shader','frame','--report',$taskReportPath,'--pass','forward-pass','--material-package',(Join-Path $taskWarm 'package.json'))) 1|ConvertFrom-Json
            if($taskBadQuery.code-cne'RENDER_SHADER_PROVENANCE'){throw 'Unrelated material package accepted.'}
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});surfaceCacheKey=$taskSurfaceKey;warmCacheKey=$taskWarmKey;fixedShaderDirectory=$taskShaders;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Windows x64 Texture2D, graphics Shader IR/Cook, opaque material candidate session and bounded inspection. Console/SDK texture checks use their dedicated helper. No fresh clone, CI, Present or other Target acceptance.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Rendering expansion verification passed: '+$taskOutput)
