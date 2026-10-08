#Requires -Version 7.0
# Launch the native Windows/Vulkan physics view; simulation remains Engine.Physics fixed-point.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
if('-h'-in$taskArguments-or'--help'-in$taskArguments){Write-Host 'physics lab --output <new-directory> [--scenario Ragdoll|RestingIslands|CapsuleCcd|CompoundCcd|JointCcd|Terrain|MeshCcd|QueryTriggers|KinematicPlatforms|CapsuleController|EntitySession|MutableBodies|MutableController|ControllerProduction|ConvexHull|LargeMutable1000|LargeMutable4000] [--controller-profile Dynamic16|Joint18|Yaw17|Locomotion23|Integrated24|Route25|Coupled26|Material27|Joint28] [--stabilized true|false] [--scene-editing true|false (Dynamic16/Joint18; Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 always true)] [--history 1s|5s|10s|full (ControllerProduction; default 1s)] [--log-level play|test|detailed (ControllerProduction/LargeMutable; default test)]';Write-Host 'LargeMutable only: [--large-recipe Burst|NaturalSleep] [--large-initial-count <1..1024|4000>] [--workers <1..32> (default4)] [--snapshot <LMUTGM01>]. Restored recipe/seed/count come from the saved Game. Clear keeps one protected body; spawn-batch is synchronous and spawn-split drains256/Tick.';exit 0}
$taskValid=$taskArguments.Count-ge2-and'--output'-cin$taskArguments
for($taskIndex=0;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){if($taskArguments[$taskIndex]-cnotin@('--output','--scenario','--controller-profile','--stabilized','--log-level','--history','--scene-editing','--large-recipe','--large-initial-count','--workers','--snapshot')-or$taskIndex+1-ge$taskArguments.Count){$taskValid=$false;break}}
if(-not$taskValid){throw 'Usage: physics lab --output <new-directory> [--scenario Ragdoll|RestingIslands|CapsuleCcd|CompoundCcd|JointCcd|Terrain|MeshCcd|QueryTriggers|KinematicPlatforms|CapsuleController|EntitySession|MutableBodies|MutableController|ControllerProduction|ConvexHull] [--controller-profile Dynamic16|Joint18|Yaw17|Locomotion23|Integrated24|Route25|Coupled26|Material27|Joint28] [--stabilized true|false] [--scene-editing true|false (Dynamic16/Joint18; Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 always true)] [--history 1s|5s|10s|full] [--log-level play|test|detailed]'}
$taskScenarioIndex=[Array]::IndexOf($taskArguments,'--scenario')
$taskIsLarge=$taskScenarioIndex-ge0-and$taskArguments[$taskScenarioIndex+1]-cin@('LargeMutable1000','LargeMutable4000')
if($taskIsLarge){
 foreach($taskLegacyOption in @('--controller-profile','--stabilized','--history','--scene-editing')){if($taskLegacyOption-cin$taskArguments){throw 'LargeMutable scenarios use their own recipe and worker options.'}}
 $taskRecipeIndex=[Array]::IndexOf($taskArguments,'--large-recipe')
 if($taskRecipeIndex-ge0-and$taskArguments[$taskRecipeIndex+1]-cnotin@('Burst','NaturalSleep')){throw '--large-recipe requires Burst|NaturalSleep.'}
 $taskWorkerIndex=[Array]::IndexOf($taskArguments,'--workers')
 if($taskWorkerIndex-ge0-and($taskArguments[$taskWorkerIndex+1]-notmatch'^[0-9]+$'-or[long]$taskArguments[$taskWorkerIndex+1]-lt1-or[long]$taskArguments[$taskWorkerIndex+1]-gt32)){throw '--workers requires 1..32.'}
 $taskCountIndex=[Array]::IndexOf($taskArguments,'--large-initial-count')
 $taskBodyCapacity=if($taskArguments[$taskScenarioIndex+1]-ceq'LargeMutable1000'){1024}else{4000}
 if($taskCountIndex-ge0-and($taskArguments[$taskCountIndex+1]-notmatch'^[0-9]+$'-or[long]$taskArguments[$taskCountIndex+1]-lt1-or[long]$taskArguments[$taskCountIndex+1]-gt$taskBodyCapacity)){throw '--large-initial-count exceeds the selected Body capacity.'}
}else{foreach($taskLargeOption in @('--large-recipe','--large-initial-count','--workers','--snapshot')){if($taskLargeOption-cin$taskArguments){throw 'Large options require --scenario LargeMutable1000|LargeMutable4000.'}}}
$taskLogIndex=[Array]::IndexOf($taskArguments,'--log-level')
if($taskLogIndex-ge0){
 $taskScenarioIndex=[Array]::IndexOf($taskArguments,'--scenario')
 if($taskArguments[$taskLogIndex+1]-cnotin@('play','test','detailed')-or(-not$taskIsLarge-and($taskScenarioIndex-lt0-or$taskArguments[$taskScenarioIndex+1]-ine'ControllerProduction'))){throw '--log-level requires ControllerProduction/LargeMutable and exact play|test|detailed.'}
}
$taskHistoryIndex=[Array]::IndexOf($taskArguments,'--history')
if($taskHistoryIndex-ge0){
 $taskScenarioIndex=[Array]::IndexOf($taskArguments,'--scenario')
 if($taskArguments[$taskHistoryIndex+1]-cnotin@('1s','5s','10s','full')-or$taskScenarioIndex-lt0-or$taskArguments[$taskScenarioIndex+1]-ine'ControllerProduction'){throw '--history requires ControllerProduction and exact 1s|5s|10s|full.'}
}
$taskControllerIndex=[Array]::IndexOf($taskArguments,'--controller-profile')
if($taskControllerIndex-ge0-and$taskArguments[$taskControllerIndex+1]-iin@('Locomotion23','Integrated24','Route25','Coupled26','Material27','Joint28')){
 $taskStabilizedIndex=[Array]::IndexOf($taskArguments,'--stabilized');$taskSceneIndex=[Array]::IndexOf($taskArguments,'--scene-editing')
 if($taskStabilizedIndex-ge0-and$taskArguments[$taskStabilizedIndex+1]-ceq'true'){throw 'Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 do not support Stabilization19.'}
 if($taskSceneIndex-ge0-and$taskArguments[$taskSceneIndex+1]-ceq'false'){throw 'Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require Scene editing.'}
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
function Invoke-LabPreparation([string]$Executable,[string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[Console]::Error.Write($taskStdout.GetAwaiter().GetResult());[Console]::Error.Write($taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw 'Physics Lab preparation failed.'}}finally{$taskProcess.Dispose()}
}
try{
    $taskSources=@('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang')
    $taskKey=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskSources|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash})-join"`n")))
    $taskShaders=Join-Path $taskRoot ('.cache/physics-lab/shaders-'+$taskKey.Substring(0,16))
    if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'report.json'))){Invoke-LabPreparation 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    $taskProject=Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj'
    $taskPreparation=Join-Path $taskRoot ('.cache/physics-lab/preparation-'+[Guid]::NewGuid().ToString('N'))
    $taskProduct=Join-Path $taskPreparation 'products';$taskBuild=Join-Path $taskPreparation 'build'
    $taskPrivate=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused-private.lock.json')))
    Invoke-LabPreparation $taskDotnet (@('restore',$taskProject,'-r','win-x64','-p:PublishAot=false','-p:NuGetAudit=false','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskBuild)+$taskPrivate)
    Invoke-LabPreparation $taskDotnet (@('build',$taskProject,'-c','Release','-r','win-x64','-p:PublishAot=false','--no-restore','--artifacts-path',$taskBuild,'-o',$taskProduct)+$taskPrivate)
    # Rendering path is deliberately visible; preparation helpers remain hidden.
    & $taskDotnet (Join-Path $taskProduct 'Engine.Physics.Lab.dll') --show --shaders (Join-Path $taskShaders 'a') @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
