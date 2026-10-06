#Requires -Version 7.0
# New bounded binary physics/ECS Console. All preparation uses private products.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if('--help' -in $args){Write-Output 'physics console --output <new> [--profile walk|mutable|controller] [--project <SDK-v4..v8.csproj>] [--game-profile bodies|joints|authoring (Sample/SDK7)] [--runtime CoreCLR|NativeAOT] [--save <DEVHOST1>] [--verify]';exit 0}
$taskOptions=@{};$taskVerify=$false
for($taskIndex=0;$taskIndex-lt$args.Count;$taskIndex++){
 if($args[$taskIndex]-ceq'--verify'){$taskVerify=$true;continue}
 $taskKey=$args[$taskIndex];if($taskKey-cnotin@('--output','--profile','--game-profile','--project','--runtime','--save','--ready-file')-or$taskOptions.ContainsKey($taskKey)){throw 'Use supported exact option/value pairs.'}
 $taskIndex++;if($taskIndex-ge$args.Count){throw 'Missing option value.'};$taskOptions[$taskKey]=$args[$taskIndex]
}
if(-not$taskOptions.ContainsKey('--output')){throw '--output is required.'}
$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);if(Test-Path -LiteralPath $taskOutput){throw 'Output must be new.'}
$taskPreparation=$taskOutput+'.prepare';if(Test-Path -LiteralPath $taskPreparation){throw 'Preparation exists.'};New-Item -ItemType Directory -Path $taskPreparation|Out-Null
$taskProfile=if($taskOptions.ContainsKey('--profile')){$taskOptions['--profile']}else{'walk'};if($taskProfile-cnotin@('walk','mutable','controller')){throw 'Unsupported physics profile.'}
if(-not$taskOptions.ContainsKey('--profile')-and$taskOptions.ContainsKey('--project')){
 $taskManifestPath=Join-Path (Split-Path ([IO.Path]::GetFullPath($taskOptions['--project'])) -Parent) 'game-sdk-manifest.json'
 if(Test-Path -LiteralPath $taskManifestPath){$taskManifest=Get-Content -LiteralPath $taskManifestPath -Raw|ConvertFrom-Json;if(($taskManifest.schemaVersion-eq5-and$taskManifest.templateId-ceq'physics-mutable-v1'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME1/RIGSES12')-or($taskManifest.schemaVersion-eq6-and$taskManifest.templateId-ceq'physics-mutable-v2'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME2/RIGSES13')-or($taskManifest.schemaVersion-eq7-and$taskManifest.templateId-ceq'physics-mutable-v3'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME3/RIGSES14')){$taskProfile='mutable'}}
 if([IO.Path]::GetFullPath($taskOptions['--project'])-eq(Join-Path $taskRoot 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj')){$taskProfile='mutable'}
 if((Test-Path -LiteralPath $taskManifestPath)-and$taskManifest.schemaVersion-eq8-and$taskManifest.templateId-ceq'physics-mutable-controller-v1'-and$taskManifest.serializer-ceq'DEVHOST1/MUTCGM01'){$taskProfile='controller'}
 if([IO.Path]::GetFullPath($taskOptions['--project'])-eq(Join-Path $taskRoot 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj')){$taskProfile='controller'}
}
$taskProject=if($taskOptions.ContainsKey('--project')){[IO.Path]::GetFullPath($taskOptions['--project'])}else{Join-Path $taskRoot ('src/'+$(if($taskProfile-ceq'controller'){'Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj'}elseif($taskProfile-ceq'mutable'){'Samples.PhysicsMutable/Samples.PhysicsMutable.csproj'}else{'Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'}))}
$taskRuntime=if($taskOptions.ContainsKey('--runtime')){$taskOptions['--runtime']}else{'CoreCLR'};if($taskRuntime-cnotin@('CoreCLR','NativeAOT')){throw 'Unsupported runtime.'}
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskConsole=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskBuilt=Get-EngineCliProduct $taskRoot $taskConsole 'physics-console' 'Engine.DebugConsole'
$taskProducts=$taskBuilt.Products
$taskBuilt | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskPreparation 'build-receipt.json') -Encoding utf8
. (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
$taskShaderBuilt=Get-EngineP6ShaderProduct -Root $taskRoot
$taskShaders=$taskShaderBuilt.Products
$taskShaderBuilt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskPreparation 'shader-receipt.json') -Encoding utf8
$taskArguments=@((Join-Path $taskProducts 'Engine.DebugConsole.dll'),'--physics-development','--profile',$taskProfile,'--root',$taskRoot,'--project',$taskProject,'--runtime',$taskRuntime,'--output',$taskOutput,'--shaders',(Join-Path $taskShaders 'a'))
if($taskVerify){$taskArguments+='--verify'};if($taskOptions.ContainsKey('--save')){$taskArguments+=@('--snapshot',[IO.Path]::GetFullPath($taskOptions['--save']))};if($taskOptions.ContainsKey('--ready-file')){$taskArguments+=@('--ready-file',$taskOptions['--ready-file'])}
if($taskOptions.ContainsKey('--game-profile')){$taskArguments+=@('--game-profile',$taskOptions['--game-profile'])}
& $taskDotnet @taskArguments;exit $LASTEXITCODE
