#Requires -Version 7.0
# Dedicated 64Hz game runner. Build and GPU work must remain exclusive.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if('--help' -in $args){Write-Output 'physics game --output <new-directory> [--project <PhysicsWalk.csproj>] [--runtime CoreCLR|NativeAOT] [--load <save.phywalk>] [--verify]';exit 0}
$taskOptions=@{};$taskVerify=$false
for($taskIndex=0;$taskIndex-lt$args.Count;$taskIndex++){
    $taskKey=$args[$taskIndex]
    if($taskKey-ceq'--verify'){if($taskVerify){throw 'Duplicate --verify'};$taskVerify=$true;continue}
    if($taskKey-cnotin@('--output','--project','--runtime','--ready-file','--load')-or$taskOptions.ContainsKey($taskKey)){throw 'Use exact supported option/value pairs.'}
    $taskIndex++;if($taskIndex-ge$args.Count){throw 'Missing option value.'}
    $taskOptions[$taskKey]=$args[$taskIndex]
}
if(-not$taskOptions.ContainsKey('--output')){throw '--output <new-directory> is required.'}
$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);if(Test-Path -LiteralPath $taskOutput){throw 'Output must be a new directory.'}
$taskRuntime=if($taskOptions.ContainsKey('--runtime')){$taskOptions['--runtime']}else{'CoreCLR'}
if($taskRuntime-cnotin@('CoreCLR','NativeAOT')){throw 'Runtime must be CoreCLR or NativeAOT.'}
$taskProject=if($taskOptions.ContainsKey('--project')){[IO.Path]::GetFullPath($taskOptions['--project'])}else{Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'}
if(-not(Test-Path -LiteralPath $taskProject -PathType Leaf)){throw 'PhysicsWalk project is missing.'}
$taskPreparation=$taskOutput+'.prepare';if(Test-Path -LiteralPath $taskPreparation){throw 'Preparation directory exists.'};New-Item -ItemType Directory -Path $taskPreparation|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskProducts=Join-Path $taskPreparation 'products';$taskBuild=Join-Path $taskPreparation 'build'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-WalkPreparation([string]$Name,[string]$Executable,[string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[IO.File]::WriteAllText((Join-Path $taskPreparation ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw ($Name+' failed. See '+$taskPreparation)}}finally{$taskProcess.Dispose()}
}
# Generated projects get their first lock here; subsequent invocations are locked.
if(-not(Test-Path -LiteralPath (Join-Path (Split-Path $taskProject -Parent) 'packages.lock.json'))){Invoke-WalkPreparation 'restore-first-lock' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--artifacts-path',$taskProducts)}
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskName=[IO.Path]::GetFileNameWithoutExtension($taskProject)
$taskBuilt=Get-EngineCliProduct $taskRoot $taskProject 'physics-game' $taskName -Runtime $taskRuntime
$taskBuild=$taskBuilt.Products
$taskBuilt | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskPreparation 'build-receipt.json') -Encoding utf8
. (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
$taskShaderBuilt=Get-EngineP6ShaderProduct -Root $taskRoot
$taskShaders=$taskShaderBuilt.Products
$taskShaderBuilt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskPreparation 'shader-receipt.json') -Encoding utf8
$taskProgramArgs=@($(if($taskVerify){'--verify'}else{'--show'}),'--output',$taskOutput,'--shaders',(Join-Path $taskShaders 'a'))
if($taskVerify){$taskProgramArgs+='--gpu'}
if($taskOptions.ContainsKey('--ready-file')){$taskProgramArgs+=@('--ready-file',$taskOptions['--ready-file'])}
if($taskOptions.ContainsKey('--load')){$taskProgramArgs+=@('--load',$taskOptions['--load'])}
if($taskRuntime-ceq'CoreCLR'){& $taskDotnet (Join-Path $taskBuild ($taskName+'.dll')) @taskProgramArgs}else{& (Join-Path $taskBuild ($taskName+'.exe')) @taskProgramArgs}
exit $LASTEXITCODE
