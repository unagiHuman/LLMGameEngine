#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ColorPlan,
    [string]$AlternateColorPlan,[string]$FailureColorPlan,
    [string]$ShaderDirectory,[string]$DevelopmentShaderDirectory,[string]$MaterialPackage,[string]$FailureMaterialPackage,
    [string]$MaterialLibrary,[string]$AlternateMaterialLibrary,[string]$FailureMaterialLibrary,[Alias('Input')][string]$InputFile,
    [switch]$Gpu,[switch]$SdkV2
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-ColorPath([string]$Path){[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Path)){$Path}else{Join-Path $taskRoot $Path}))}
$taskOutput=Resolve-ColorPath $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
$taskVersion=$(if($MaterialLibrary){3}else{2});$taskMagic='DPV'+$taskVersion
$taskColor=Resolve-ColorPath $ColorPlan;$taskAlternate=$(if($AlternateColorPlan){Resolve-ColorPath $AlternateColorPlan}else{$taskColor});$taskFailurePlan=$(if($FailureColorPlan){Resolve-ColorPath $FailureColorPlan}else{$null})
foreach($taskFile in @($taskColor,$taskAlternate,$taskFailurePlan)|Where-Object{$_}){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('ColorPlan is missing: '+$taskFile)}}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskPwsh=(Get-Command pwsh).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskDetached=$false
function Confirm-Color([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('Color Pipeline check failed: '+$Name)}}
function Read-ColorJson([string]$Path){Confirm-Color ('evidence-'+[IO.Path]::GetRelativePath($taskOutput,$Path)) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json}
function Invoke-Color([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    $taskInfo.Environment.Remove('ENGINE_GPU_PROFILE_DIRECTORY')|Out-Null;$taskInfo.Environment.Remove('ENGINE_GPU_PROFILE_LOCAL_BUFFERS')|Out-Null;$taskInfo.Environment.Remove('ENGINE_GPU_PROFILE_LEGACY_BUFFERS')|Out-Null
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskTimeout=$false
    try{
        $taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(900000)){$taskTimeout=$true;$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;timedOut=$taskTimeout;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    Confirm-Color ($Name+'-exit') (-not$taskTimeout-and$taskExit-eq0);$taskPid
}
function Build-Color([string]$Name,[string]$Project,[switch]$Development){
    $taskProperties=@('-r','win-x64','-p:PublishAot=false');if($Development){$taskProperties+=@('-p:EnableGameDevelopment=true')}
    $taskRestoreProperties=$(if($Development){$taskProperties}else{@('-r','win-x64','-p:PublishAot=true')})
    $null=Invoke-Color ($Name+'-restore') $taskDotnet (@('restore',$Project)+$taskRestoreProperties+@('--locked-mode','-p:NuGetAudit=false'))
    $taskProduct=Join-Path $taskOutput ('build-'+$Name);$null=Invoke-Color ($Name+'-build') $taskDotnet (@('build',$Project,'-c','Release','--no-restore')+$taskProperties+@('-o',$taskProduct));$taskProduct
}
function Stage-ColorPlan([string]$Source,[string]$Name){
    $taskFolder=Join-Path $taskOutput ('authoring/'+$Name);New-Item -ItemType Directory -Path $taskFolder|Out-Null
    $taskManifest=Get-Content -LiteralPath $Source -Raw|ConvertFrom-Json -AsHashtable -Depth 30
    if($taskManifest.schemaVersion-cnotin@(1,2,3,4,5)){throw 'DPV2 Console requires a ColorPlan schema1/2/3/4/5.'}
    $taskBase=Split-Path $Source -Parent;$taskPackages=@{};$taskTextures=@{}
    foreach($taskPass in $taskManifest.passes){
        if($taskPass.kind-cnotin@('shader','compute')){continue}
        $taskPackage=[IO.Path]::GetFullPath([string]$taskPass.package,$taskBase)
        if(-not$taskPackages.ContainsKey($taskPackage)){
            $taskShaderFolder=Join-Path $taskFolder ('shader'+$taskPackages.Count.ToString('D2'));New-Item -ItemType Directory -Path $taskShaderFolder|Out-Null
            foreach($taskProduct in @('package.json','program.ir.json','post.slang','post.comp.spv','post.comp.spv.reflection.json')){Copy-Item -LiteralPath (Join-Path (Split-Path $taskPackage -Parent) $taskProduct) -Destination (Join-Path $taskShaderFolder $taskProduct)}
            $taskPackages[$taskPackage]=Join-Path $taskShaderFolder 'package.json'
        }
        $taskPass.package=$taskPackages[$taskPackage]
        if($taskPass.ContainsKey('samples')){foreach($taskSample in $taskPass.samples.Values){if($taskSample.kind-cne'texture2D'){continue}
            $taskTexture=[IO.Path]::GetFullPath([string]$taskSample.path,$taskBase)
            if(-not$taskTextures.ContainsKey($taskTexture)){$taskDestination=Join-Path $taskFolder ('texture'+$taskTextures.Count.ToString('D2')+'.ftx2');Copy-Item -LiteralPath $taskTexture -Destination $taskDestination;$taskTextures[$taskTexture]=$taskDestination}
            $taskSample.path=$taskTextures[$taskTexture]
        }}
    }
    $taskPath=Join-Path $taskFolder 'plan.json';$taskManifest|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $taskPath -Encoding utf8NoBOM;$taskPath
}
function Stage-MaterialLibrary([string]$Source,[string]$Name){
    $taskFolder=Join-Path $taskOutput ('authoring/library-'+$Name);New-Item -ItemType Directory -Path $taskFolder|Out-Null
    $taskManifest=Get-Content -LiteralPath $Source -Raw|ConvertFrom-Json -AsHashtable -Depth 15
    $taskBase=Split-Path $Source -Parent;$taskPackages=@{};$taskTextures=@{}
    foreach($taskProgramId in @($taskManifest.programs.Keys)){
        $taskPackage=[IO.Path]::GetFullPath([string]$taskManifest.programs[$taskProgramId],$taskBase)
        if(-not$taskPackages.ContainsKey($taskPackage)){
            $taskDestination=Join-Path $taskFolder ('program'+$taskPackages.Count.ToString('D2'));New-Item -ItemType Directory -Path $taskDestination|Out-Null
            Get-ChildItem -LiteralPath (Split-Path $taskPackage -Parent) -File|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskDestination $_.Name)}
            $taskPackages[$taskPackage]=Join-Path $taskDestination 'package.json'
        }
        $taskManifest.programs[$taskProgramId]=$taskPackages[$taskPackage]
    }
    foreach($taskBinding in $taskManifest.defaults.Values){foreach($taskTexture in $taskBinding.textures.Values){
        $taskPath=[IO.Path]::GetFullPath([string]$taskTexture.path,$taskBase)
        if(-not$taskTextures.ContainsKey($taskPath)){$taskDestination=Join-Path $taskFolder ('texture'+$taskTextures.Count.ToString('D2')+'.ftx2');Copy-Item -LiteralPath $taskPath -Destination $taskDestination;$taskTextures[$taskPath]=$taskDestination}
        $taskTexture.path=$taskTextures[$taskPath]
    }}
    $taskPath=Join-Path $taskFolder 'library.json';$taskManifest|ConvertTo-Json -Depth 15|Set-Content -LiteralPath $taskPath -Encoding utf8NoBOM;$taskPath
}
try{
    $taskHead=@(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    Confirm-Color 'actual-source-revision' ($LASTEXITCODE-eq0-and$taskHead.Count-eq1-and$taskHead[0]-match'^[0-9a-f]{40}$');$taskRevision=$taskHead[0].Trim()
    if($ShaderDirectory){$taskShaders=Resolve-ColorPath $ShaderDirectory}else{$taskCook=Join-Path $taskOutput 'shaders';$null=Invoke-Color 'fixed-pipeline-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskCook);$taskShaders=Join-Path $taskCook 'a'}
    if($DevelopmentShaderDirectory){$taskDevShaders=Resolve-ColorPath $DevelopmentShaderDirectory}else{$taskCook=Join-Path $taskOutput 'development-shaders';$null=Invoke-Color 'fixed-development-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-development-shaders.ps1'),'-OutputDirectory',$taskCook);$taskDevShaders=Join-Path $taskCook 'a'}
    Confirm-Color 'fixed-shader-inputs' ((Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))-and(Test-Path -LiteralPath (Join-Path $taskDevShaders 'forward-original.payload.json')))
    $taskRenderer=Build-Color 'renderer-probe-CoreCLR' (Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj');$taskRendererPrefix=@((Join-Path $taskRenderer 'Engine.Rendering.PipelineProbe.dll'))
    if($MaterialPackage){$taskOriginalMaterial=Resolve-ColorPath $MaterialPackage;Confirm-Color 'supplied-material-package' (Test-Path -LiteralPath $taskOriginalMaterial -PathType Leaf);$taskMaterialStage=Join-Path $taskOutput 'authoring/material';New-Item -ItemType Directory -Path $taskMaterialStage -Force|Out-Null;Get-ChildItem -LiteralPath (Split-Path $taskOriginalMaterial -Parent) -File|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskMaterialStage $_.Name)};$taskMaterialManifest=Join-Path $taskMaterialStage (Split-Path $taskOriginalMaterial -Leaf)}
    else{$taskMaterial=Join-Path $taskOutput 'material';$null=Invoke-Color 'material-cook' $taskDotnet ($taskRendererPrefix+@('--shader','material','build','--preset','surface','--vertex','identity','--engine-root',$taskRoot,'--output',$taskMaterial));$taskMaterialManifest=Join-Path $taskMaterial 'package.json'}
    $taskFailureMaterial=$null
    if($FailureMaterialPackage){$taskFailureMaterial=Resolve-ColorPath $FailureMaterialPackage;Confirm-Color 'supplied-failure-material-package' (Test-Path -LiteralPath $taskFailureMaterial -PathType Leaf)}
    $taskPlans=@{main=(Stage-ColorPlan $taskColor 'main');alternate=(Stage-ColorPlan $taskAlternate 'alternate')};if($taskFailurePlan){$taskPlans['failure']=Stage-ColorPlan $taskFailurePlan 'failure'}elseif($taskFailureMaterial-or$FailureMaterialLibrary){$taskPlans['failure']=Stage-ColorPlan $taskColor 'failure'}
    $taskLibraries=@{}
    if($MaterialLibrary){$taskLibraries['main']=Stage-MaterialLibrary (Resolve-ColorPath $MaterialLibrary) 'main';$taskLibraries['alternate']=Stage-MaterialLibrary (Resolve-ColorPath $(if($AlternateMaterialLibrary){$AlternateMaterialLibrary}else{$MaterialLibrary})) 'alternate';if($taskPlans.ContainsKey('failure')){$taskLibraries['failure']=Stage-MaterialLibrary (Resolve-ColorPath $(if($FailureMaterialLibrary){$FailureMaterialLibrary}else{$MaterialLibrary})) 'failure'}}
    $taskPayloads=@{}
    foreach($taskName in @('main','alternate','failure')|Where-Object{$taskPlans.ContainsKey($_)}){
        $taskSelectedMaterial=$(if($taskName-ceq'failure'-and$taskFailureMaterial){$taskFailureMaterial}else{$taskMaterialManifest});$taskDirectory=Join-Path $taskOutput ('payload-'+$taskName);$taskExposure=$(if($taskName-ceq'main'){'1'}else{'0.65'})
        $taskLibraryArguments=$(if($taskLibraries.ContainsKey($taskName)){@('--material-library',$taskLibraries[$taskName])}else{@()})
        $null=Invoke-Color ('payload-'+$taskName) $taskDotnet ($taskRendererPrefix+@('development-pipeline','build')+$taskLibraryArguments+@('--material',$taskSelectedMaterial,'--color-plan',$taskPlans[$taskName],'--effects',(Join-Path $taskShaders 'effects.comp.spv'),'--shader-directory',$taskShaders,'--width','192','--height','128','--exposure',$taskExposure,'--output',$taskDirectory))
        $taskPayloads[$taskName]=Join-Path $taskDirectory ('pipeline.dpv'+$taskVersion);$taskBytes=[IO.File]::ReadAllBytes($taskPayloads[$taskName])
        Confirm-Color ('payload-'+$taskName+'-bounded-dpv2') ($taskBytes.Length-le524288-and[Text.Encoding]::ASCII.GetString($taskBytes,0,4)-ceq$taskMagic)
    }
    # Only this run's fresh authoring copies move. Original user files and completed evidence remain intact.
    $taskAuthoring=[IO.Path]::GetFullPath((Join-Path $taskOutput 'authoring'));$taskDetachedPath=[IO.Path]::GetFullPath((Join-Path $taskOutput 'authoring.detached'))
    if(-not$taskAuthoring.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or-not$taskDetachedPath.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Authoring move escaped the new run.'}
    Move-Item -LiteralPath $taskAuthoring -Destination $taskDetachedPath;$taskDetached=$true
    Confirm-Color 'original-authoring-references-unavailable' (-not(Test-Path -LiteralPath $taskAuthoring)-and(Test-Path -LiteralPath $taskDetachedPath))
    $taskPackageOutput=Join-Path $taskOutput 'package-cpu';$taskPackagePid=Invoke-Color 'package-cpu' $taskDotnet ($taskRendererPrefix+@('development-pipeline','verify','--payload',$taskPayloads.main,'--output',$taskPackageOutput))
    $taskPackage=Read-ColorJson (Join-Path $taskPackageOutput 'report.json');Confirm-Color 'package-cpu-report' ($taskPackage.status-ceq'passed'-and$taskPackage.processId-eq$taskPackagePid-and$taskPackage.payloadVersion-eq$taskVersion-and$taskPackage.colorPassCount-ge1-and$taskPackage.checks-gt0-and$taskPackage.gpuStatus-ceq'unverified')
    $taskCases.Add([ordered]@{name='package-cpu';checks=$taskPackage.checks;report='package-cpu/report.json'})
    if($MaterialLibrary){$null=Invoke-Color 'owned-material-inspect' $taskDotnet ($taskRendererPrefix+@('development-pipeline','inspect','--payload',$taskPayloads.main));$taskInspect=Read-ColorJson (Join-Path $taskOutput 'owned-material-inspect.stdout.log');Confirm-Color 'owned-material-inspect-without-authoring' ($taskInspect.status-ceq'passed'-and$taskInspect.programs.Count-ge1-and$taskInspect.payloadVersion-eq3)}
    if($Gpu){
        $taskPackageOutput=Join-Path $taskOutput 'package-gpu';$taskPackagePid=Invoke-Color 'package-gpu' $taskDotnet ($taskRendererPrefix+@('development-pipeline','verify','--gpu','--payload',$taskPayloads.main,'--output',$taskPackageOutput))
        $taskPackage=Read-ColorJson (Join-Path $taskPackageOutput 'report.json');Confirm-Color 'package-gpu-report' ($taskPackage.status-ceq'passed'-and$taskPackage.processId-eq$taskPackagePid-and$taskPackage.payloadVersion-eq$taskVersion-and$taskPackage.gpuStatus-ceq'passed'-and$taskPackage.gpuChecks-gt0)
        $taskCases.Add([ordered]@{name='package-gpu';checks=$taskPackage.gpuChecks;report='package-gpu/report.json'})
        if($InputFile){$taskInput=Resolve-ColorPath $InputFile;Confirm-Color 'supplied-input' (Test-Path -LiteralPath $taskInput -PathType Leaf)}else{
            $taskGameplay=Build-Color 'gameplay-probe' (Join-Path $taskRoot 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj');$taskInputs=Join-Path $taskOutput 'input-fixtures'
            $null=Invoke-Color 'input-fixtures' $taskDotnet @((Join-Path $taskGameplay 'Engine.Gameplay.Probe.dll'),'--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',$taskInputs)
            $taskInput=Join-Path $taskInputs 'input-open.json'
        }
        $taskConsole=Build-Color 'console-CoreCLR' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') -Development
        $null=Invoke-Color 'locked-windows-sdk' $taskDotnet @('restore',(Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'),'--locked-mode','-p:NuGetAudit=false')
        $taskGames=[Collections.Generic.List[object]]::new();$taskSample=Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'
        $taskGames.Add(@{name='sample-CoreCLR';runtime='CoreCLR';project=$taskSample});$taskGames.Add(@{name='sample-NativeAOT';runtime='NativeAOT';project=$taskSample})
        if($SdkV2){
            $taskGenerator=Build-Color 'sdk-generator' (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj');$taskGenerated=Join-Path $taskOutput 'sdk-v2-project'
            $null=Invoke-Color 'generate-sdk-v2' $taskDotnet @((Join-Path $taskGenerator 'Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate-development'),'--engineRoot',$taskRoot,'--name','ColorPipelineGate','--output',$taskGenerated)
            $taskGeneratedProject=Join-Path $taskGenerated 'ColorPipelineGate.csproj';$taskProperties=@('-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false')
            $null=Invoke-Color 'sdk-first-lock' $taskDotnet (@('restore',$taskGeneratedProject)+$taskProperties+@('--force-evaluate'));$null=Invoke-Color 'sdk-locked-restore' $taskDotnet (@('restore',$taskGeneratedProject)+$taskProperties+@('--locked-mode'))
            Confirm-Color 'sdk-color-plan-provenance-propagated' ((Get-Content -LiteralPath (Join-Path $taskGenerated 'DevelopmentPresentation.cs') -Raw).Contains('WriteColorPlanObservation',[StringComparison]::Ordinal))
            $taskGames.Add(@{name='sdk-v2-CoreCLR';runtime='CoreCLR';project=$taskGeneratedProject})
        }
        foreach($taskGame in $taskGames){
            $taskRun=Join-Path $taskOutput ('gpu-'+$taskGame.name);$taskArguments=@((Join-Path $taskConsole 'Engine.DebugConsole.dll'),'--game-development','--pipeline-probe',$taskPayloads.main,'--pipeline-settings-probe',$taskPayloads.alternate,'--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskGame.project,'--runtime',$taskGame.runtime,'--input',$taskInput,'--shaders',$taskShaders,'--development-shaders',$taskDevShaders,'--output',$taskRun,'--source-revision',$taskRevision)
            if($taskPayloads.ContainsKey('failure')-and$taskGame.name-ceq'sample-CoreCLR'){$taskArguments+=@('--pipeline-failure-probe',$taskPayloads.failure)}
            $taskPid=Invoke-Color ('gpu-'+$taskGame.name) $taskDotnet $taskArguments;$taskReport=Read-ColorJson (Join-Path $taskRun 'report.json')
            Confirm-Color ($taskGame.name+'-console-report') ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$taskGame.runtime-and$taskReport.gpu-and@($taskReport.checks|Where-Object{$_.passed-ne$true}).Count-eq0)
            if($MaterialLibrary){Confirm-Color ($taskGame.name+'-material-program-provenance') (@($taskReport.checks|Where-Object{$_.name-ceq'pipeline-material-program-owned-provenance'-and$_.passed}).Count-eq1)}
            Confirm-Color ($taskGame.name+'-dpv2-provenance') (@($taskReport.checks|Where-Object{$_.name-ceq'pipeline-color-plan-owned-provenance'-and$_.passed}).Count-eq1)
            $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');Confirm-Color ($taskGame.name+'-separate-runner-restore') ($taskConnections.Count-eq$(if(@($taskReport.checks|Where-Object{$_.name-ceq'pipeline-restored-cold-image-reproducible'}).Count-eq1){3}else{2}));$taskRetired=0
            foreach($taskConnection in $taskConnections){
                $taskEvidence=Join-Path $taskConnection.FullName 'runner/renderer-evidence';$taskDispose=Read-ColorJson (Join-Path $taskEvidence 'renderer-dispose.json')
                Confirm-Color ($taskGame.name+'-'+$taskConnection.Name+'-normal-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-and$taskDispose.deviceWaitIdleResult-eq0)
                $taskRetirements=@(Read-ColorJson (Join-Path $taskEvidence 'renderer-retirements.json'));$taskRetired+=$taskRetirements.Count
                Confirm-Color ($taskGame.name+'-'+$taskConnection.Name+'-retirements') ($taskRetirements.Count-ge1-and@($taskRetirements|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or-not$_.deviceDestroyed-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
                $taskReadbacks=@(Read-ColorJson (Join-Path $taskEvidence 'renderer-readbacks.json'))
                $taskRequiresPreview=$taskConnection.Name-cne'connection-0003';Confirm-Color ($taskGame.name+'-'+$taskConnection.Name+'-preview-and-full') ((-not$taskRequiresPreview-or@($taskReadbacks|Where-Object{$_.mode-ceq'pipeline-preview-color'-and$_.readback.copies.Count-eq1-and$_.readback.copies[0].resourceId-ceq'output'-and$_.readback.submittedSerial-eq$_.readback.completedSerial}).Count-ge1)-and@($taskReadbacks|Where-Object{$_.mode-ceq'pipeline-full'-and$_.readback.copies.Count-eq4-and$_.readback.submittedSerial-eq$_.readback.completedSerial}).Count-ge1)
                $taskWires=@(Get-ChildItem -LiteralPath $taskConnection.FullName -File -Filter 'reply-*.wire.json');Confirm-Color ($taskGame.name+'-'+$taskConnection.Name+'-wire-budget') ($taskWires.Count-ge1-and@($taskWires|Where-Object{$_.Length-gt4194304}).Count-eq0)
            }
            $taskCases.Add([ordered]@{name=('gpu-'+$taskGame.name);runtime=$taskGame.runtime;checks=@($taskReport.checks).Count;retiredRenderers=$taskRetired;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});sdkV2=$SdkV2.IsPresent;nugetAudit='offline/unverified';authoringCopiesDetached=$taskDetached;commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();cases=$taskCases.ToArray();payloadVersion=$taskVersion;scope='Windows x64 DPV2/DPV3 owned ColorPlan/Shader/Texture/History declarations, Console full/preview/asset exchange/separate Runner restore/failure retention/normal disposal. Core Console controls CoreCLR and NativeAOT Runner; optional SDK v2 CoreCLR. <=512KiB payload, encoding1 and 4MiB wire preserved. New Renderer starts cold from initial RGBA; GPU History pixels are not saved. No neural, whole regression, CI, fresh clone, other Target or FPS certification.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Development Color Pipeline verification passed: '+$taskOutput)
