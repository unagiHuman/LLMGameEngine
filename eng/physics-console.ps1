#Requires -Version 7.0
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if('--help' -in $args){Write-Output 'physics console --output <new> [--profile walk|mutable|large1000|large4000|controller|dynamic16|joint18|yaw17|locomotion23|integrated24|route25|coupled26|material27|joint28|ragdoll|ragdoll-mixed|ragdoll-mixed-converged|ragdoll-mixed-coupled (omission inherits save profile)] [--stabilized true|false (Dynamic16/Joint18)] [--scene-editing true|false (Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true)] [--log-level play|test|detailed (production/ragdoll/Large/SDK9/SDK10; default test)] [--history 1s|5s|10s|full (PHYCGM21/22/23/24/25/26/27/28; default 1s)] [--project <SDK-v4..v10.csproj>] [--game-profile bodies|joints|authoring (Sample/SDK7) or large1000|large4000 (Large/SDK10)] [--large-initial-count N --large-recipe Burst|NaturalSleep --workers 1..32 (large aliases)] [--large-smoke (separate focused check)] [--runtime CoreCLR|NativeAOT] [--save <DEVHOST1>] [--max-catch-up-steps 1..32 (default 8)] [--verify]';exit 0}
$taskOptions=@{};$taskVerify=$false;$taskLargeSmoke=$false
for($taskIndex=0;$taskIndex-lt$args.Count;$taskIndex++){
 if($args[$taskIndex]-ceq'--large-smoke'){if($taskLargeSmoke){throw 'Duplicate --large-smoke.'};$taskLargeSmoke=$true;continue}
 if($args[$taskIndex]-ceq'--verify'){if($taskVerify){throw 'Duplicate --verify.'};$taskVerify=$true;continue}
 $taskKey=$args[$taskIndex];if($taskKey-cnotin@('--output','--profile','--stabilized','--scene-editing','--log-level','--history','--game-profile','--project','--runtime','--save','--ready-file','--max-catch-up-steps','--large-initial-count','--large-recipe','--workers')-or$taskOptions.ContainsKey($taskKey)){throw 'Use supported exact option/value pairs.'}
 $taskIndex++;if($taskIndex-ge$args.Count){throw 'Missing option value.'};$taskOptions[$taskKey]=$args[$taskIndex]
}
if(-not$taskOptions.ContainsKey('--output')){throw '--output is required.'}
$taskProfile=if($taskOptions.ContainsKey('--profile')){$taskOptions['--profile']}else{'walk'}
if($taskProfile-cnotin@('walk','mutable','large1000','large4000','controller','dynamic16','joint18','yaw17','locomotion23','integrated24','route25','coupled26','material27','joint28','ragdoll','ragdoll-mixed','ragdoll-mixed-converged','ragdoll-mixed-coupled')){throw 'Unsupported physics profile.'}
$taskLegacyProduction=$false
$taskUnsupportedSceneEditing=$false
$taskUnsupportedLocomotion=$false
$taskUnsupportedIntegrated=$false
$taskUnsupportedRoute=$false
$taskUnsupportedCoupled=$false
$taskUnsupportedMaterials=$false
$taskUnsupportedJointTypes=$false
$taskLargeSdk=$false
$taskManifest=$null
if($taskOptions.ContainsKey('--project')){
 $taskProjectPath=[IO.Path]::GetFullPath($taskOptions['--project'])
 $taskManifestPath=Join-Path (Split-Path $taskProjectPath -Parent) 'game-sdk-manifest.json'
 if(Test-Path -LiteralPath $taskManifestPath){
  $taskManifest=Get-Content -LiteralPath $taskManifestPath -Raw|ConvertFrom-Json
  if($taskManifest.schemaVersion-eq10){
   $taskLargeSdk=$taskManifest.templateId-ceq'physics-large-mutable-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/LMUTGM01/RIGSES37'-and$taskManifest.saveMigration-ceq'current-only-version1-strict-no-profile-or-layout-migration'-and$taskManifest.factory-ceq('Generated.'+$taskManifest.gameName+'.PhysicsLargeMutableGame')
   if(-not$taskLargeSdk){throw 'Invalid SDK10 large Game factory contract.'}
  }
  $taskLegacyProduction=$taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM20'
  $taskJointTypes=$taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-strict-no-profile-or-layout-migration'
  $taskUnsupportedJointTypes=-not$taskJointTypes
  $taskMaterials=$taskJointTypes-or$taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-strict-no-profile-or-layout-migration'
  $taskUnsupportedMaterials=-not$taskMaterials
  $taskCoupled=$taskMaterials-or($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-strict-no-profile-or-layout-migration')
  $taskUnsupportedCoupled=-not$taskCoupled
  $taskRoute=$taskCoupled-or($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-strict-no-profile-or-layout-migration')
  $taskUnsupportedRoute=-not$taskRoute
  $taskIntegrated=$taskRoute-or($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-version24-integrated-strict-no-profile-or-layout-migration')
  $taskUnsupportedIntegrated=-not$taskIntegrated
  $taskLocomotion=$taskIntegrated-or($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-version23-locomotion-strict-no-profile-or-layout-migration')
  $taskUnsupportedLocomotion=-not$taskLocomotion
  $taskUnsupportedSceneEditing=-not($taskLocomotion-or($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-ceq'DEVHOST1/PHYCGM21+PHYCGM22'-and$taskManifest.saveMigration-ceq'version21-fixed-version22-editable-strict-no-profile-or-layout-migration'))
  if(-not$taskOptions.ContainsKey('--profile')){
   if($taskLargeSdk){$taskProfile=if($taskOptions.ContainsKey('--game-profile')){$taskOptions['--game-profile']}else{'large1000'}}
   if(($taskManifest.schemaVersion-eq5-and$taskManifest.templateId-ceq'physics-mutable-v1'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME1/RIGSES12')-or($taskManifest.schemaVersion-eq6-and$taskManifest.templateId-ceq'physics-mutable-v2'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME2/RIGSES13')-or($taskManifest.schemaVersion-eq7-and$taskManifest.templateId-ceq'physics-mutable-v3'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME3/RIGSES14')){$taskProfile='mutable'}
   if($taskManifest.schemaVersion-eq8-and$taskManifest.templateId-ceq'physics-mutable-controller-v1'-and$taskManifest.serializer-ceq'DEVHOST1/MUTCGM01'){$taskProfile='controller'}
   if($taskManifest.schemaVersion-eq9-and$taskManifest.templateId-ceq'physics-controller-development-v1'-and$taskManifest.serializer-cin@('DEVHOST1/PHYCGM20','DEVHOST1/PHYCGM21','DEVHOST1/PHYCGM21+PHYCGM22','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27','DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28')){$taskProfile='dynamic16'}
  }
 }
 if(-not$taskOptions.ContainsKey('--profile')){
  if($taskProjectPath-eq(Join-Path $taskRoot 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj')){$taskProfile='mutable'}
  if($taskProjectPath-eq(Join-Path $taskRoot 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj')){$taskProfile='controller'}
  if($taskProjectPath-eq(Join-Path $taskRoot 'src/Samples.PhysicsController/Samples.PhysicsController.csproj')){$taskProfile='dynamic16'}
 }
}
if($taskOptions.ContainsKey('--save')){
 $taskSavePath=[IO.Path]::GetFullPath($taskOptions['--save'])
 if(-not(Test-Path -LiteralPath $taskSavePath -PathType Leaf)-or(Get-Item -LiteralPath $taskSavePath).Length-gt64MB){throw 'Use a bounded DEVHOST1 save.'}
 $taskSaveBytes=[IO.File]::ReadAllBytes($taskSavePath)
 if($taskSaveBytes.Length-lt56-or$taskSaveBytes.Length-gt64MB-or[Text.Encoding]::ASCII.GetString($taskSaveBytes,0,8)-cne'DEVHOST1'-or[BitConverter]::ToInt32($taskSaveBytes,8)-ne1-or[BitConverter]::ToInt32($taskSaveBytes,20)-ne0){throw 'DEVELOPMENT_CHECKPOINT_HEADER'}
 $taskMetadataLength=[BitConverter]::ToInt32($taskSaveBytes,12);$taskGameLength=[BitConverter]::ToInt32($taskSaveBytes,16)
 if($taskMetadataLength-lt1-or$taskMetadataLength-gt48MB-or$taskGameLength-lt1-or$taskGameLength-gt16MB-or[long]$taskMetadataLength+$taskGameLength+56-ne$taskSaveBytes.Length){throw 'DEVELOPMENT_CHECKPOINT_LENGTH'}
 $taskSaveHash=[Security.Cryptography.SHA256]::Create();try{$taskExpectedHash=$taskSaveHash.ComputeHash($taskSaveBytes,0,$taskSaveBytes.Length-32)}finally{$taskSaveHash.Dispose()}
 if([Convert]::ToHexString($taskExpectedHash)-cne[Convert]::ToHexString([byte[]]$taskSaveBytes[($taskSaveBytes.Length-32)..($taskSaveBytes.Length-1)])){throw 'DEVELOPMENT_CHECKPOINT_HASH'}
 $taskControl=[Text.UTF8Encoding]::new($false,$true).GetString($taskSaveBytes,24,$taskMetadataLength)|ConvertFrom-Json
 $taskSavedProfile=switch -CaseSensitive($taskControl.profile){
  'physics-controller-dynamic16-v1'{'dynamic16'} 'physics-controller-joint18-v1'{'joint18'} 'physics-controller-yaw17-v1'{'yaw17'} 'physics-controller-locomotion23-v1'{'locomotion23'} 'physics-controller-integrated24-v1'{'integrated24'} 'physics-controller-route25-v1'{'route25'} 'physics-controller-coupled26-v1'{'coupled26'} 'physics-controller-material27-v1'{'material27'} 'physics-controller-joint28-v1'{'joint28'}
  'physics-large-mutable-1000-v1'{'large1000'} 'physics-large-mutable-4000-v1'{'large4000'}
  'physics-ragdoll-v1'{'ragdoll'} 'physics-ragdoll-mixed-v1'{'ragdoll-mixed'} 'physics-ragdoll-mixed-converged-v1'{'ragdoll-mixed-converged'} 'physics-ragdoll-mixed-coupled-v1'{'ragdoll-mixed-coupled'} 'physics-mutable-controller-v1'{'controller'} 'physics-mutable-ecs-v1'{'mutable'} 'physics-mutable-ecs-joints-v2'{'mutable'} 'physics-mutable-ecs-authoring-v3'{'mutable'} 'physics-walk-ecs-v1'{'walk'} default{throw 'Unsupported saved physics profile.'}
 }
 if($taskOptions.ContainsKey('--profile')-and$taskProfile-cne$taskSavedProfile){throw 'CONTROLLER_GAME_LAUNCH_PROFILE'}
 $taskProfile=$taskSavedProfile;$taskSaveBytes=$null;$taskControl=$null
}
$taskLarge=$taskProfile-cin@('large1000','large4000')
if($taskLargeSdk-and-not$taskLarge){throw 'SDK10 requires a large1000|large4000 alias.'}
if($taskLarge-and$null-ne$taskManifest-and-not$taskLargeSdk){throw 'Large aliases require SDK10 or the actual Large Sample; old SDK7 is unchanged.'}
$taskProduction=$taskProfile-cin@('dynamic16','joint18','yaw17','locomotion23','integrated24','route25','coupled26','material27','joint28')
$taskRagdoll=$taskProfile-cin@('ragdoll','ragdoll-mixed','ragdoll-mixed-converged','ragdoll-mixed-coupled')
if($taskProfile-ceq'locomotion23'-and$taskUnsupportedLocomotion){throw 'Locomotion23 requires PHYCGM23-capable SDK9 or Samples.PhysicsController.'}
if($taskProfile-ceq'integrated24'-and$taskUnsupportedIntegrated){throw 'Integrated24 requires PHYCGM24-capable SDK9 or Samples.PhysicsController.'}
if($taskProfile-ceq'route25'-and$taskUnsupportedRoute){throw 'Route25 requires PHYCGM25-capable SDK9 or Samples.PhysicsController.'}
if($taskProfile-ceq'material27'-and$taskUnsupportedMaterials){throw 'Material27 requires PHYCGM27-capable SDK9 or Samples.PhysicsController.'}
if($taskProfile-ceq'joint28'-and$taskUnsupportedJointTypes){throw 'Joint28 requires PHYCGM28-capable SDK9 or Samples.PhysicsController.'}
if($taskProfile-ceq'coupled26'-and$taskUnsupportedCoupled){throw 'Coupled26 requires PHYCGM26-capable SDK9 or Samples.PhysicsController.'}
if($taskOptions.ContainsKey('--stabilized')){
 if(-not$taskProduction-or$taskOptions['--stabilized']-cnotin@('true','false')-or$taskProfile-cin@('yaw17','locomotion23','integrated24','route25','coupled26','material27','joint28')-and$taskOptions['--stabilized']-ceq'true'){throw 'Stabilization requires dynamic16 or joint18; use exact true|false.'}
}
if($taskOptions.ContainsKey('--log-level')-and(-not$taskProduction-and-not$taskRagdoll-and-not$taskLarge-or$taskOptions['--log-level']-cnotin@('play','test','detailed'))){throw '--log-level requires production/ragdoll/Large/SDK9/SDK10 and exact play|test|detailed.'}
if($taskOptions.ContainsKey('--history')-and(-not$taskProduction-or$taskLegacyProduction-or$taskOptions['--history']-cnotin@('1s','5s','10s','full'))){throw '--history requires PHYCGM21 production/SDK9 and exact 1s|5s|10s|full.'}
if($taskOptions.ContainsKey('--scene-editing')-and(-not$taskProduction-or$taskUnsupportedSceneEditing-or$taskOptions['--scene-editing']-cnotin@('true','false')-or$taskProfile-ceq'yaw17'-and$taskOptions['--scene-editing']-ceq'true'-or$taskProfile-cin@('locomotion23','integrated24','route25','coupled26','material27','joint28')-and$taskOptions['--scene-editing']-ceq'false')){throw '--scene-editing requires PHYCGM22/23/24/25/26/27/28-capable production/SDK9 and exact true|false; editable Yaw17 is unsupported and Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true.'}
if($taskOptions.ContainsKey('--game-profile')-and(-not$taskLarge-and($taskProfile-cne'mutable'-or$taskOptions['--game-profile']-cnotin@('bodies','joints','authoring'))-or$taskLarge-and$taskOptions['--game-profile']-cne$taskProfile)){throw '--game-profile must match mutable bodies|joints|authoring or the large alias.'}
if($taskLargeSmoke-and(-not$taskLarge-or$taskVerify)){throw '--large-smoke requires a large alias without --verify.'}
foreach($taskLargeOption in @('--large-initial-count','--large-recipe','--workers')){if($taskOptions.ContainsKey($taskLargeOption)-and-not$taskLarge){throw 'Large options require large1000|large4000.'}}
if($taskOptions.ContainsKey('--large-recipe')-and$taskOptions['--large-recipe']-cnotin@('Burst','NaturalSleep')){throw '--large-recipe requires Burst|NaturalSleep.'}
if($taskOptions.ContainsKey('--workers')-and$taskOptions['--workers']-cnotmatch'^(?:[1-9]|[12][0-9]|3[0-2])$'){throw '--workers requires 1..32.'}
if($taskOptions.ContainsKey('--large-initial-count')){[int]$taskCount=0;if(![int]::TryParse($taskOptions['--large-initial-count'],[ref]$taskCount)-or$taskCount-lt1-or$taskCount-gt$(if($taskProfile-ceq'large1000'){1024}else{4000})){throw '--large-initial-count exceeds this profile.'}}
$taskSample=if($taskProduction-or$taskRagdoll){'Samples.PhysicsController'}elseif($taskProfile-ceq'controller'){'Samples.PhysicsMutableController'}elseif($taskProfile-ceq'mutable'-or$taskLarge){'Samples.PhysicsMutable'}else{'Samples.PhysicsWalk'}
$taskProject=if($taskOptions.ContainsKey('--project')){[IO.Path]::GetFullPath($taskOptions['--project'])}else{Join-Path $taskRoot ('src/'+$taskSample+'/'+$taskSample+'.csproj')}
if(-not(Test-Path -LiteralPath $taskProject -PathType Leaf)){throw 'Project is missing.'}
$taskRuntime=if($taskOptions.ContainsKey('--runtime')){$taskOptions['--runtime']}else{'CoreCLR'}
if($taskRuntime-cnotin@('CoreCLR','NativeAOT')){throw 'Unsupported runtime.'}
$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);if(Test-Path -LiteralPath $taskOutput){throw 'Output must be new.'}
if($taskOptions.ContainsKey('--max-catch-up-steps')-and$taskOptions['--max-catch-up-steps']-cnotmatch'^(?:[1-9]|[12][0-9]|3[0-2])$'){throw '--max-catch-up-steps requires an integer 1..32.'}
$taskPreparation=$taskOutput+'.prepare';if(Test-Path -LiteralPath $taskPreparation){throw 'Preparation exists.'};New-Item -ItemType Directory -Path $taskPreparation|Out-Null
$env:DOTNET_CLI_HOME=Join-Path $taskPreparation 'dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskBuild=Join-Path $taskPreparation 'build';$taskProducts=Join-Path $taskPreparation 'products';$taskConsole=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj'
function Invoke-PhysicsConsolePreparation([string]$Name,[string]$Executable,[string[]]$Arguments){
 $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true;foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
 $taskProcess=[Diagnostics.Process]::Start($taskStart);try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[IO.File]::WriteAllText((Join-Path $taskPreparation ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw ($Name+' failed. See '+$taskPreparation)}}finally{$taskProcess.Dispose()}
}
$taskPrivateProperties=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused-private.lock.json')))
Invoke-PhysicsConsolePreparation 'restore' $taskDotnet (@('restore',$taskConsole,'-r','win-x64','-p:PublishAot=false','-p:NuGetAudit=false','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskBuild,'-m:1','-nodeReuse:false')+$taskPrivateProperties)
Invoke-PhysicsConsolePreparation 'build' $taskDotnet (@('build',$taskConsole,'-c','Release','-r','win-x64','-p:PublishAot=false','--no-restore','--artifacts-path',$taskBuild,'-o',$taskProducts,'-p:UseSharedCompilation=false','-m:1','-nodeReuse:false')+$taskPrivateProperties)
$taskShaders=Join-Path $taskPreparation 'shaders';Invoke-PhysicsConsolePreparation 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)
$taskArguments=@((Join-Path $taskProducts 'Engine.DebugConsole.dll'),'--physics-development','--profile',$taskProfile,'--root',$taskRoot,'--project',$taskProject,'--runtime',$taskRuntime,'--output',$taskOutput,'--shaders',(Join-Path $taskShaders 'a'))
if($taskLargeSmoke){if(-not$taskLarge-or$taskVerify){throw '--large-smoke requires a large alias without --verify.'};$taskArguments+='--large-smoke'}
if($taskVerify){$taskArguments+='--verify'}
if($taskOptions.ContainsKey('--max-catch-up-steps')){$taskArguments+=@('--max-catch-up-steps',$taskOptions['--max-catch-up-steps'])}
if($taskOptions.ContainsKey('--save')){$taskArguments+=@('--snapshot',[IO.Path]::GetFullPath($taskOptions['--save']))}
if($taskOptions.ContainsKey('--ready-file')){$taskArguments+=@('--ready-file',$taskOptions['--ready-file'])}
if($taskOptions.ContainsKey('--game-profile')){$taskArguments+=@('--game-profile',$taskOptions['--game-profile'])}
if($taskOptions.ContainsKey('--stabilized')){$taskArguments+=@('--stabilized',$taskOptions['--stabilized'])}
if($taskProduction-or$taskRagdoll-or$taskLarge){$taskArguments+=@('--log-level',$(if($taskOptions.ContainsKey('--log-level')){$taskOptions['--log-level']}else{'test'}))}
if($taskOptions.ContainsKey('--history')){$taskArguments+=@('--history',$taskOptions['--history'])}
if($taskOptions.ContainsKey('--scene-editing')){$taskArguments+=@('--scene-editing',$taskOptions['--scene-editing'])}
foreach($taskLargeOption in @('--large-initial-count','--large-recipe','--workers')){if($taskOptions.ContainsKey($taskLargeOption)){if(-not$taskLarge){throw 'Large options require large1000|large4000.'};$taskArguments+=@($taskLargeOption,$taskOptions[$taskLargeOption])}}
& $taskDotnet @taskArguments;exit $LASTEXITCODE
