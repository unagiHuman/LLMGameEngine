#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Dotnet,[string]$Model,[ValidateSet('CoreCLR','NativeAOT')][string[]]$Runtime=@('CoreCLR','NativeAOT'),[switch]$Capture,[switch]$Window)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(-not $Dotnet){$Dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}
$Dotnet=[IO.Path]::GetFullPath($Dotnet)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
if(-not$OutputDirectory.StartsWith((Join-Path $taskRoot 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use an evidence directory under artifacts.'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
. (Join-Path $PSScriptRoot 'sdk-temp-workspace.ps1')
$taskSdkTemp=New-SdkTempWorkspace -Prefix 'lgs' -EvidenceDirectory $OutputDirectory
$taskConsumer=$taskSdkTemp.Root
try {
if($taskConsumer.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Consumer must be outside the engine checkout.'}
$taskSdk=Join-Path $taskConsumer 'S';$taskGame=Join-Path $taskConsumer 'G';$taskPackages=Join-Path $taskConsumer 'P';$taskCliHome=Join-Path $taskConsumer 'H'
$null=New-Item -ItemType Directory -Path $taskSdk,$taskPackages,$taskCliHome
$taskManifest=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskTemplate=if($Window){'scene-window'}else{'scene-game'}
$taskGameName=if($Window){'WindowSdkCheck'}else{'SceneSdkCheck'}
$taskCompileCount=if($Window){3}else{4}
if($Window-and$Model){throw 'Window fixture does not load a model.'}
if($taskManifest.contract-cne 'engine-binary-sdk-v1'-or-not($taskManifest.profiles|Where-Object templateId -CEQ ($taskTemplate+'-v1'))){throw 'SDK_SCENE_PROFILE_REQUIRED'}
foreach($taskFile in $taskManifest.files){
    if([IO.Path]::IsPathRooted($taskFile.path)-or$taskFile.path.Contains('\')-or$taskFile.path.Split('/')-contains '..'){throw 'SDK_FILE_PATH'}
    $taskSource=Join-Path $SdkRoot $taskFile.path;$taskTarget=[IO.Path]::GetFullPath((Join-Path $taskSdk $taskFile.path))
    if(-not$taskTarget.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SDK_FILE_PATH'}
    if((Get-Item -LiteralPath $taskSource).Length-ne $taskFile.bytes-or(Get-FileHash -LiteralPath $taskSource).Hash.ToLowerInvariant()-cne $taskFile.sha256){throw 'SDK_FILE_HASH'}
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget));[IO.File]::Copy($taskSource,$taskTarget,$false)
}
[IO.File]::Copy((Join-Path $SdkRoot 'binary-sdk.json'),(Join-Path $taskSdk 'binary-sdk.json'),$false)
if(Test-Path -LiteralPath (Join-Path $taskSdk 'sources')){throw 'REFERENCE_SOURCE_WAS_COPIED'}
$taskModel=$null
if($Model){
    $Model=[IO.Path]::GetFullPath($Model);$taskAsset=Join-Path $taskConsumer 'A';$null=New-Item -ItemType Directory -Path $taskAsset
    $taskJson=Get-Content -LiteralPath $Model -Raw|ConvertFrom-Json
    $taskUris=@($taskJson.buffers|ForEach-Object uri)+@($taskJson.images|ForEach-Object uri)
    foreach($taskUri in $taskUris|Select-Object -Unique){
        if(-not$taskUri-or[IO.Path]::IsPathRooted($taskUri)-or$taskUri.Contains(':')-or$taskUri.Contains('\')-or$taskUri.Split('/')-contains '..'){throw 'REFERENCE_MODEL_URI'}
        $taskTarget=Join-Path $taskAsset $taskUri;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget))
        [IO.File]::Copy((Join-Path ([IO.Path]::GetDirectoryName($Model)) $taskUri),$taskTarget,$false)
    }
    $taskModel=Join-Path $taskAsset ([IO.Path]::GetFileName($Model));[IO.File]::Copy($Model,$taskModel,$false)
}
$taskPwsh=(Get-Command pwsh -CommandType Application|Select-Object -First 1).Source
$taskCommands=[Collections.Generic.List[object]]::new();$taskRuns=[Collections.Generic.List[object]]::new()
function Invoke-SceneSdkProcess([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$WorkingDirectory){
    Write-Output ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$WorkingDirectory;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['DOTNET_CLI_HOME']=$taskCliHome
    $taskStart.Environment['NUGET_HTTP_CACHE_PATH']=Join-Path $taskConsumer 'HTTP';$taskStart.Environment['NUGET_SCRATCH']=Join-Path $taskConsumer 'Scratch'
    $taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1';$null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskOutText=$taskOut.GetAwaiter().GetResult();$taskErrText=$taskErr.GetAwaiter().GetResult()}
    finally{$taskProcess.Dispose();$taskWatch.Stop()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskOutText)
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskErrText)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;nugetPackages=$taskPackages})
    if($taskExit-ne 0){throw ($Name+' failed: '+$taskOutText+$taskErrText)}
}
try{
    Invoke-SceneSdkProcess 'generate' $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'new-game.ps1'),'-Template',$taskTemplate,'-Name',$taskGameName,'-OutputDirectory',$taskGame,'-Dotnet',$Dotnet) $taskConsumer
    [xml]$taskProject=Get-Content -LiteralPath (Join-Path $taskGame ($taskGameName+'.csproj')) -Raw
    if($taskProject.SelectNodes('//ProjectReference').Count){throw 'ENGINE_PROJECT_REFERENCE'}
    foreach($taskRuntime in $Runtime){
        $taskLabel=$taskRuntime.ToLowerInvariant();$taskProduct=Join-Path $taskConsumer ('B/'+$taskLabel)
        Invoke-SceneSdkProcess ($taskLabel+'-build') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'build-game.ps1'),'-Project',$taskGame,'-Runtime',$taskRuntime,'-Dotnet',$Dotnet,'-OutputDirectory',$taskProduct,'-BinaryLog',(Join-Path $OutputDirectory ($taskLabel+'.binlog'))) $taskConsumer
        if($taskRuntime-ceq'CoreCLR'){$taskExecutable=$Dotnet;$taskPrefix=@((Join-Path $taskProduct ($taskGameName+'.dll')))}else{$taskExecutable=Join-Path $taskProduct ($taskGameName+'.exe');$taskPrefix=@()}
        if($Window){
            $taskWindowOutput=Join-Path $OutputDirectory ($taskLabel+'-window')
            Invoke-SceneSdkProcess ($taskLabel+'-window') $taskExecutable ($taskPrefix+@((Join-Path $taskSdk 'shaders'),$taskWindowOutput,'--self-test')) $taskConsumer
            $taskWindowResult=Get-Content -LiteralPath (Join-Path $taskWindowOutput 'window.json') -Raw|ConvertFrom-Json
            if($taskWindowResult.status-cne'passed'-or$taskWindowResult.selfChecks-ne 9-or$taskWindowResult.frames-ne 28-or-not$taskWindowResult.mouseRotated-or-not$taskWindowResult.keyboardMoved-or-not$taskWindowResult.focusCancelled-or
                $taskWindowResult.score-ne 2-or$taskWindowResult.clickedEntityHealth-ne 99-or$taskWindowResult.cameraTravelFrames-ne 6-or-not$taskWindowResult.recordingComplete-or$taskWindowResult.recordingFrames-ne 28){throw 'SDK_WINDOW_RESULT'}
            $taskContinuous=(Get-FileHash -LiteralPath (Join-Path $taskWindowOutput 'session.bin')).Hash
            if($taskContinuous.ToLowerInvariant()-cne$taskWindowResult.sessionSha256){throw 'SDK_WINDOW_SAVE_HASH'}
            $taskReplayOutput=Join-Path $OutputDirectory ($taskLabel+'-replay')
            Invoke-SceneSdkProcess ($taskLabel+'-replay') $taskExecutable ($taskPrefix+@((Join-Path $taskSdk 'shaders'),$taskReplayOutput,'--self-test','--replay',(Join-Path $taskWindowOutput 'input.json'))) $taskConsumer
            $taskReplayResult=Get-Content -LiteralPath (Join-Path $taskReplayOutput 'window.json') -Raw|ConvertFrom-Json
            if($taskReplayResult.status-cne'passed'-or-not$taskReplayResult.replayed-or$taskReplayResult.automatedWin32Messages-or$taskReplayResult.frames-ne 28-or$taskReplayResult.score-ne 2){throw 'SDK_WINDOW_REPLAY_RESULT'}
            foreach($taskReplayFile in @('session.bin','logic.bin','input.json','scene-graph.json','selected.png','dragged.png','near.png','travel.png','far.png')){
                if((Get-FileHash -LiteralPath (Join-Path $taskWindowOutput $taskReplayFile)).Hash-cne(Get-FileHash -LiteralPath (Join-Path $taskReplayOutput $taskReplayFile)).Hash){throw ('SDK_WINDOW_INPUT_REPLAY_MISMATCH: '+$taskReplayFile)}
            }
        }else{
          foreach($taskCase in @(@{name='base';steps=256},@{name='resume';steps=64},@{name='continuous';steps=320})){
            $taskRun=Join-Path $OutputDirectory ($taskLabel+'-'+$taskCase.name);$taskArguments=$taskPrefix+@('--output',$taskRun,'--steps',[string]$taskCase.steps)
            if($taskCase.name-ceq'resume'){$taskArguments+=@('--load',(Join-Path $OutputDirectory ($taskLabel+'-base/session.bin')))}
            Invoke-SceneSdkProcess ($taskLabel+'-'+$taskCase.name) $taskExecutable $taskArguments $taskConsumer
          }
          $taskResumed=(Get-FileHash -LiteralPath (Join-Path $OutputDirectory ($taskLabel+'-resume/session.bin'))).Hash
          $taskContinuous=(Get-FileHash -LiteralPath (Join-Path $OutputDirectory ($taskLabel+'-continuous/session.bin'))).Hash
          if($taskResumed-cne $taskContinuous){throw 'SAVE_RESTORE_CONTINUATION_MISMATCH'}
        }
        if($Capture-and-not$Window){
            $taskArguments=$taskPrefix+@('--output',(Join-Path $OutputDirectory ($taskLabel+'-gpu')),'--steps','256','--capture','--shaders',(Join-Path $taskSdk 'shaders'))
            if($taskModel){$taskArguments+=@('--model',$taskModel)}
            Invoke-SceneSdkProcess ($taskLabel+'-gpu') $taskExecutable $taskArguments $taskConsumer
        }
        Invoke-SceneSdkProcess ($taskLabel+'-graph') $Dotnet @('msbuild',(Join-Path $taskGame ($taskGameName+'.csproj')),'-p:PublishAot=false','-p:RuntimeIdentifier=win-x64','-getItem:Compile,ProjectReference') $taskConsumer
        $taskGraph=Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskLabel+'-graph.stdout.log')) -Raw|ConvertFrom-Json
        if($taskGraph.Items.ProjectReference.Count-ne 0-or$taskGraph.Items.Compile.Count-ne $taskCompileCount){throw 'CONSUMER_COMPILE_GRAPH'}
        foreach($taskSource in $taskGraph.Items.Compile){if(-not$taskSource.FullPath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'ENGINE_SOURCE_COMPILED'}}
        $taskRuns.Add([ordered]@{runtime=$taskRuntime;product=$taskProduct;saveReplayIdentical=$true;saveReplayScope=$(if($Window){'startup-12-tick-plus-input-pointer-logic-28-frame-gpu-replay'}else{'explicit-256-plus-64-vs-320'});stateSha256=$taskContinuous.ToLowerInvariant();logicSha256=$(if($Window){$taskWindowResult.logicSha256}else{$null});inputSha256=$(if($Window){$taskWindowResult.inputSha256}else{$null});compileItems=$taskGraph.Items.Compile.Count;engineProjectReferences=0;referenceSourcesPresent=$false;gpuExecuted=([bool]$Capture-or[bool]$Window);windowExecuted=[bool]$Window})
    }
    if($taskRuns.Count-eq 2-and$taskRuns[0].stateSha256-cne$taskRuns[1].stateSha256){throw 'CORECLR_NATIVE_STATE_MISMATCH'}
    if($Window-and$taskRuns.Count-eq 2-and$taskRuns[0].logicSha256-cne$taskRuns[1].logicSha256){throw 'CORECLR_NATIVE_LOGIC_MISMATCH'}
    [ordered]@{status='passed';template=$taskTemplate;consumer=$taskConsumer;sdk=$taskSdk;game=$taskGame;engineSourceAbsent=$true;referenceSourceAbsent=$true;initialNugetCacheEmpty=$true;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray()}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output ('Scene SDK verified: '+$OutputDirectory)
}catch{
    [ordered]@{status='failed';consumer=$taskConsumer;diagnostic=$_.Exception.Message;commands=$taskCommands.ToArray()}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    throw
}
} finally {
    $null=Complete-SdkTempWorkspace -Workspace $taskSdkTemp -EvidenceDirectory $OutputDirectory
}
