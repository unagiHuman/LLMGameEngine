#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$SdkV2)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskPwsh=(Get-Command pwsh).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-Pipeline([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not $Passed){throw ('Pipeline integration check failed: '+$Name)}}
function Invoke-Pipeline([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();if(-not $taskProcess.WaitForExit(900000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw ('Timeout: '+$Name)};$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds});Confirm-Pipeline ($Name+'-exit') ($taskExit-eq0);$taskPid
}
function Build-Pipeline([string]$Name,[string]$Project,[string]$Runtime,[switch]$Development){
    $taskAot=($Runtime-ceq'NativeAOT').ToString().ToLowerInvariant();$taskProperties=@('-r','win-x64',('-p:PublishAot='+$taskAot));if($Development){$taskProperties+=@('-p:EnableGameDevelopment=true')}
    # Standard project locks include the AOT toolchain even for CoreCLR builds; development has distinct Runtime locks.
    $taskRestoreProperties=$(if($Development){$taskProperties}else{@('-r','win-x64','-p:PublishAot=true')})
    $null=Invoke-Pipeline ($Name+'-restore') $taskDotnet (@('restore',$Project)+$taskRestoreProperties+@('--locked-mode','-p:NuGetAudit=false'))
    $taskProducts=Join-Path $taskOutput ('build-'+$Name)
    $null=Invoke-Pipeline ($Name+'-build') $taskDotnet (@($(if($Runtime-ceq'NativeAOT'){'publish'}else{'build'}),$Project,'-c','Release','--no-restore')+$taskProperties+@('-o',$taskProducts));$taskProducts
}
try{
    $taskSample=Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj';$taskConsole=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj'
    $taskShaders=Join-Path $taskOutput 'shaders';$taskDevShaders=Join-Path $taskOutput 'development-shaders'
    $null=Invoke-Pipeline 'fixed-pipeline-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)
    $null=Invoke-Pipeline 'fixed-development-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-development-shaders.ps1'),'-OutputDirectory',$taskDevShaders)
    $taskProbeProduct=Build-Pipeline 'gameplay-probe' (Join-Path $taskRoot 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj') 'CoreCLR'
    $taskInputs=Join-Path $taskOutput 'input-fixtures';$null=Invoke-Pipeline 'input-fixtures' $taskDotnet @((Join-Path $taskProbeProduct 'Engine.Gameplay.Probe.dll'),'--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',$taskInputs);$taskInput=Join-Path $taskInputs 'input-open.json'
    $taskRevision=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD).Trim();if($LASTEXITCODE-ne0-or$taskRevision-notmatch'^[0-9a-f]{40}$'){throw 'Actual Git source revision is required.'}
    $taskScopeFiles=[Collections.Generic.List[string]]::new()
    foreach($taskName in @('src','eng','assets','tests','spec','third_party')){$taskDirectory=Join-Path $taskRoot $taskName;if(Test-Path -LiteralPath $taskDirectory){foreach($taskFile in [IO.Directory]::EnumerateFiles($taskDirectory,'*',[IO.SearchOption]::AllDirectories)){if(-not([IO.Path]::GetRelativePath($taskRoot,$taskFile).Split([char[]]@([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar))|Where-Object{$_-cin@('bin','obj','.git','.cache','artifacts')})){$taskScopeFiles.Add($taskFile)}}}}
    foreach($taskName in @('Directory.Build.props','Directory.Build.targets','global.json','NuGet.Config','LLMGameEngine.slnx','.gitattributes','.github/workflows/windows-core.yml')){$taskFile=Join-Path $taskRoot $taskName;if(Test-Path -LiteralPath $taskFile){$taskScopeFiles.Add($taskFile)}}
    $taskScope=@($taskScopeFiles.ToArray()|Sort-Object -Unique -CaseSensitive|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$_).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $_).Length}})
    $taskCanonical=[string]::Join("`n",@($taskScope|ForEach-Object{$_.path+'='+$_.sha256}));$taskScopeHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskCanonical)))
    $taskScope|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-files.json') -Encoding utf8
    $taskConsoleProducts=@{};$taskPayloads=@{};$taskSettingsPayloads=@{};$taskPayloadHash=$null;$taskSettingsHash=$null;$taskFailurePayload=$null
    $taskSettingsFile=Join-Path $taskOutput 'alternate-settings.json';[ordered]@{renderWidth=192;renderHeight=128;outputWidth=192;outputHeight=128;bloom=$true;bloomThreshold=1;bloomIntensity=0.2;exposure=0.65;contrast=1;saturation=1;fxaa=$true}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $taskSettingsFile -Encoding utf8
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskRendererProbe=Build-Pipeline ('renderer-probe-'+$taskRuntime) (Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj') $taskRuntime
        $taskRendererHost=$(if($taskRuntime-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskRendererProbe 'Engine.Rendering.PipelineProbe.exe'});$taskRendererPrefix=@();if($taskRuntime-ceq'CoreCLR'){$taskRendererPrefix=@((Join-Path $taskRendererProbe 'Engine.Rendering.PipelineProbe.dll'))}
        $taskMaterial=Join-Path $taskOutput ('material-'+$taskRuntime);$taskPost=Join-Path $taskOutput ('post-'+$taskRuntime)
        $null=Invoke-Pipeline ('material-'+$taskRuntime) $taskRendererHost ($taskRendererPrefix+@('--shader','material','build','--preset','surface','--vertex','identity','--engine-root',$taskRoot,'--output',$taskMaterial))
        $null=Invoke-Pipeline ('post-'+$taskRuntime) $taskRendererHost ($taskRendererPrefix+@('--shader','build','--preset','tone','--engine-root',$taskRoot,'--output',$taskPost))
        foreach($taskAlternate in @($false,$true)){
            $taskPayloadName=$(if($taskAlternate){'settings-payload-'}else{'payload-'})+$taskRuntime;$taskPayloadDirectory=Join-Path $taskOutput $taskPayloadName
            $taskSettingArguments=$(if($taskAlternate){@('--settings',$taskSettingsFile)}else{@('--width','192','--height','128','--exposure','1','--bloom','true','--fxaa','true')})
            $null=Invoke-Pipeline $taskPayloadName $taskRendererHost ($taskRendererPrefix+@('development-pipeline','build','--material',(Join-Path $taskMaterial 'package.json'),'--post',(Join-Path $taskPost 'package.json'),'--effects',(Join-Path $taskShaders 'a/effects.comp.spv'),'--shader-directory',(Join-Path $taskShaders 'a'))+$taskSettingArguments+@('--output',$taskPayloadDirectory))
            $taskPayloadFile=Join-Path $taskPayloadDirectory 'pipeline.dpv1';$taskHash=(Get-FileHash -LiteralPath $taskPayloadFile).Hash.ToLowerInvariant();Confirm-Pipeline ($taskPayloadName+'-bounded') ((Get-Item -LiteralPath $taskPayloadFile).Length-le524288)
            if($taskAlternate){if($null-ne$taskSettingsHash){Confirm-Pipeline 'settings-payload-runtime-identity' ($taskSettingsHash-ceq$taskHash)};$taskSettingsHash=$taskHash;$taskSettingsPayloads[$taskRuntime]=$taskPayloadFile}else{if($null-ne$taskPayloadHash){Confirm-Pipeline 'payload-runtime-identity' ($taskPayloadHash-ceq$taskHash)};$taskPayloadHash=$taskHash;$taskPayloads[$taskRuntime]=$taskPayloadFile}
        }
        if($taskRuntime-ceq'CoreCLR'){
            $taskNonfinitePost=Join-Path $taskOutput 'nonfinite-post';$null=Invoke-Pipeline 'nonfinite-post-cook' $taskRendererHost ($taskRendererPrefix+@('--shader','build','--graph',(Join-Path $taskRoot 'tests/rendering/post-nonfinite.ir.json'),'--engine-root',$taskRoot,'--output',$taskNonfinitePost))
            $taskFailureDirectory=Join-Path $taskOutput 'nonfinite-payload';$null=Invoke-Pipeline 'nonfinite-payload' $taskRendererHost ($taskRendererPrefix+@('development-pipeline','build','--material',(Join-Path $taskMaterial 'package.json'),'--post',(Join-Path $taskNonfinitePost 'package.json'),'--effects',(Join-Path $taskShaders 'a/effects.comp.spv'),'--shader-directory',(Join-Path $taskShaders 'a'),'--settings',$taskSettingsFile,'--output',$taskFailureDirectory));$taskFailurePayload=Join-Path $taskFailureDirectory 'pipeline.dpv1'
        }
        $taskPackageCpu=Join-Path $taskOutput ('package-cpu-'+$taskRuntime)
        $taskPackagePid=Invoke-Pipeline ('package-cpu-'+$taskRuntime) $taskRendererHost ($taskRendererPrefix+@('development-pipeline','verify','--payload',$taskPayloads[$taskRuntime],'--output',$taskPackageCpu))
        $taskPackageReport=Get-Content -LiteralPath (Join-Path $taskPackageCpu 'report.json') -Raw|ConvertFrom-Json;Confirm-Pipeline ('package-cpu-'+$taskRuntime+'-report') ($taskPackageReport.status-ceq'passed'-and$taskPackageReport.runtime-ceq$taskRuntime-and$taskPackageReport.processId-eq$taskPackagePid-and$taskPackageReport.gpuStatus-ceq'unverified'-and$taskPackageReport.checks-gt0)
        $taskCases.Add([ordered]@{name=('package-cpu-'+$taskRuntime);runtime=$taskRuntime;gpu=$false;checks=$taskPackageReport.checks;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskPackageCpu 'report.json'))})
        $taskProduct=Build-Pipeline ('sample-'+$taskRuntime) $taskSample $taskRuntime -Development
        $taskHost=$(if($taskRuntime-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskProduct 'Samples.GravityGate.exe'});$taskPrefix=@();if($taskRuntime-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskProduct 'Samples.GravityGate.dll'))}
        $taskCpu=Join-Path $taskOutput ('cpu-'+$taskRuntime)
        $taskPid=Invoke-Pipeline ('cpu-'+$taskRuntime) $taskHost ($taskPrefix+@('--development-texture-suite','--input',$taskInput,'--shaders',(Join-Path $taskShaders 'a'),'--development-shaders',(Join-Path $taskDevShaders 'a'),'--output',$taskCpu,'--source-revision',$taskRevision,'--source-scope-sha',$taskScopeHash))
        $taskReport=Get-Content -LiteralPath (Join-Path $taskCpu 'report.json') -Raw|ConvertFrom-Json;Confirm-Pipeline ('cpu-'+$taskRuntime+'-report') ($taskReport.status-ceq'passed'-and$taskReport.processId-eq$taskPid-and@($taskReport.checks|Where-Object{-not $_.passed}).Count-eq0-and$taskReport.buildIdentity.runtime-ceq$taskRuntime)
        $taskCases.Add([ordered]@{name=('cpu-'+$taskRuntime);runtime=$taskRuntime;gpu=$false;checks=@($taskReport.checks).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskCpu 'report.json'))})
        $taskConsoleProducts[$taskRuntime]=Build-Pipeline ('console-'+$taskRuntime) $taskConsole $taskRuntime -Development
    }
    $taskGames=[Collections.Generic.List[object]]::new();$taskGames.Add(@{name='sample-CoreCLR';runtime='CoreCLR';project=$taskSample});$taskGames.Add(@{name='sample-NativeAOT';runtime='NativeAOT';project=$taskSample})
    if($SdkV2){
        $taskGenerator=Build-Pipeline 'sdk-generator' (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') 'CoreCLR';$taskGenerated=Join-Path $taskOutput 'sdk-v2-project'
        $null=Invoke-Pipeline 'generate-sdk-v2' $taskDotnet @((Join-Path $taskGenerator 'Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate-development'),'--engineRoot',$taskRoot,'--name','PipelineGate','--output',$taskGenerated)
        $taskGeneratedProject=Join-Path $taskGenerated 'PipelineGate.csproj';$null=Invoke-Pipeline 'sdk-first-lock' $taskDotnet @('restore',$taskGeneratedProject,'-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false','--force-evaluate')
        $taskGeneratedProducts=Build-Pipeline 'sdk-v2-core' $taskGeneratedProject 'CoreCLR' -Development
        Confirm-Pipeline 'sdk-v2-pipeline-template-propagated' ((Get-Content -LiteralPath (Join-Path $taskGenerated 'DevelopmentPresentation.cs') -Raw).Contains('CapturePipelineDevelopment',[StringComparison]::Ordinal))
        $taskGames.Add(@{name='sdk-v2-CoreCLR';runtime='CoreCLR';project=$taskGeneratedProject})
    }
    if($Gpu){
        foreach($taskGame in $taskGames){
            $taskDriver=$taskConsoleProducts[$taskGame.runtime];$taskHost=$(if($taskGame.runtime-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskDriver 'Engine.DebugConsole.exe'});$taskPrefix=@();if($taskGame.runtime-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskDriver 'Engine.DebugConsole.dll'))}
            $taskRun=Join-Path $taskOutput ('gpu-'+$taskGame.name)
            $taskFailureArguments=$(if($taskGame.name-ceq'sample-CoreCLR'){@('--pipeline-failure-probe',$taskFailurePayload)}else{@()})
            $taskPid=Invoke-Pipeline ('gpu-'+$taskGame.name) $taskHost ($taskPrefix+@('--game-development','--pipeline-probe',$taskPayloads[$taskGame.runtime],'--pipeline-settings-probe',$taskSettingsPayloads[$taskGame.runtime])+$taskFailureArguments+@('--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskGame.project,'--runtime',$taskGame.runtime,'--input',$taskInput,'--shaders',(Join-Path $taskShaders 'a'),'--development-shaders',(Join-Path $taskDevShaders 'a'),'--output',$taskRun,'--source-revision',$taskRevision))
            $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json;Confirm-Pipeline ('gpu-'+$taskGame.name+'-report') ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$taskGame.runtime-and$taskReport.gpu-and@($taskReport.checks|Where-Object{-not $_.passed}).Count-eq0)
            $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');Confirm-Pipeline ('gpu-'+$taskGame.name+'-two-runners') ($taskConnections.Count-eq2)
            $taskRendererCount=0
            foreach($taskConnection in $taskConnections){
                $taskDispose=Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'runner/renderer-evidence/renderer-dispose.json') -Raw|ConvertFrom-Json;Confirm-Pipeline ($taskGame.name+'-'+$taskConnection.Name+'-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-and$taskDispose.deviceWaitIdleResult-eq0)
                $taskRetirements=@(Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'runner/renderer-evidence/renderer-retirements.json') -Raw|ConvertFrom-Json);$taskRendererCount+=$taskRetirements.Count;Confirm-Pipeline ($taskGame.name+'-'+$taskConnection.Name+'-all-retirements') ($taskRetirements.Count-ge1-and@($taskRetirements|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or-not$_.deviceDestroyed-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
                $taskReadbacks=@(Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'runner/renderer-evidence/renderer-readbacks.json') -Raw|ConvertFrom-Json);Confirm-Pipeline ($taskGame.name+'-'+$taskConnection.Name+'-actual-preview') (@($taskReadbacks|Where-Object{$_.mode-ceq'pipeline-preview-color'-and$_.renderEpoch-eq5-and$_.readback.copies.Count-eq1-and$_.readback.copies[0].resourceId-ceq'output'-and$_.readback.submittedSerial-eq$_.readback.completedSerial}).Count-ge1)
                Confirm-Pipeline ($taskGame.name+'-'+$taskConnection.Name+'-actual-full') (@($taskReadbacks|Where-Object{$_.mode-ceq'pipeline-full'-and$_.readback.copies.Count-eq4-and$_.readback.submittedSerial-eq$_.readback.completedSerial}).Count-ge1)
                $taskWires=@(Get-ChildItem -LiteralPath $taskConnection.FullName -File -Filter 'reply-*.wire.json');Confirm-Pipeline ($taskGame.name+'-'+$taskConnection.Name+'-wire-budget') ($taskWires.Count-ge1-and@($taskWires|Where-Object{$_.Length-gt4194304}).Count-eq0)
            }
            Confirm-Pipeline ($taskGame.name+'-whole-renderer-count') ($taskRendererCount-eq$(if($taskGame.name-ceq'sample-CoreCLR'){7}else{6}))
            $taskCases.Add([ordered]@{name=('gpu-'+$taskGame.name);runtime=$taskGame.runtime;gpu=$true;checks=@($taskReport.checks).Count;renderers=$taskRendererCount;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});sdkV2=$SdkV2.IsPresent;nugetAudit='offline/unverified';commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();cases=$taskCases.ToArray();scope='Windows x64 portable Material/Post + same-extent Pipeline Console/Runner main paths, 16..256, <=524288 payload, unchanged 4MiB wire. No Neural, visible performance, full legacy regression, fresh clone, hosted CI, formal acceptance or other Target.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Development Pipeline verification passed: '+$taskOutput)
