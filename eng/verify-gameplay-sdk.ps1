#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Dotnet,[ValidateSet('CoreCLR','NativeAOT')][string[]]$Runtime=@('CoreCLR','NativeAOT'))
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(-not$Dotnet){$Dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'};$Dotnet=[IO.Path]::GetFullPath($Dotnet)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
if(-not$OutputDirectory.StartsWith((Join-Path $taskRoot 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use an evidence directory under artifacts.'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
. (Join-Path $PSScriptRoot 'sdk-temp-workspace.ps1')
$taskSdkTemp=New-SdkTempWorkspace -Prefix 'lgg' -EvidenceDirectory $OutputDirectory
$taskConsumer=$taskSdkTemp.Root
try {
if($taskConsumer.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Consumer must be outside the engine checkout.'}
$taskSdk=Join-Path $taskConsumer 'S';$taskGame=Join-Path $taskConsumer 'G';$taskPackages=Join-Path $taskConsumer 'P';$taskCliHome=Join-Path $taskConsumer 'H'
$null=New-Item -ItemType Directory -Path $taskSdk,$taskPackages,$taskCliHome
$taskManifest=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
if($taskManifest.contract-cne'engine-binary-sdk-v1'-or@($taskManifest.profiles|Where-Object{$_.templateId-in@('scene-events-v1','scene-kit-v1','scene-flow-v1')}).Count-ne3){throw 'SDK_GAMEPLAY_PROFILES_REQUIRED'}
foreach($taskFile in $taskManifest.files){
    if([IO.Path]::IsPathRooted($taskFile.path)-or$taskFile.path.Contains('\')-or$taskFile.path.Split('/')-contains'..'){throw 'SDK_FILE_PATH'}
    $taskSource=Join-Path $SdkRoot $taskFile.path;$taskTarget=[IO.Path]::GetFullPath((Join-Path $taskSdk $taskFile.path))
    if(-not$taskTarget.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SDK_FILE_PATH'}
    if((Get-Item -LiteralPath $taskSource).Length-ne$taskFile.bytes-or(Get-FileHash -LiteralPath $taskSource).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'SDK_FILE_HASH'}
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget));[IO.File]::Copy($taskSource,$taskTarget,$false)
}
[IO.File]::Copy((Join-Path $SdkRoot 'binary-sdk.json'),(Join-Path $taskSdk 'binary-sdk.json'),$false)
if(Test-Path -LiteralPath (Join-Path $taskSdk 'sources')){throw 'REFERENCE_SOURCE_WAS_COPIED'}
if(@(Get-ChildItem -LiteralPath $taskPackages -Force).Count-ne0){throw 'CONSUMER_CACHE_NOT_EMPTY'}
if(Test-Path -LiteralPath (Join-Path $taskSdk 'src')){throw 'ENGINE_SOURCE_WAS_COPIED'}
$taskPwsh=(Get-Command pwsh -CommandType Application|Select-Object -First 1).Source
$taskCommands=[Collections.Generic.List[object]]::new();$taskRuns=[Collections.Generic.List[object]]::new();$taskInputComparisons=[Collections.Generic.List[object]]::new()
function Invoke-GameplaySdkProcess([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Output ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$taskConsumer;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['DOTNET_CLI_HOME']=$taskCliHome
    $taskStart.Environment['NUGET_HTTP_CACHE_PATH']=Join-Path $taskConsumer 'HTTP';$taskStart.Environment['NUGET_SCRATCH']=Join-Path $taskConsumer 'Scratch'
    $taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1';$null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskOutText=$taskOut.GetAwaiter().GetResult();$taskErrText=$taskErr.GetAwaiter().GetResult()}
    finally{$taskProcess.Dispose();$taskWatch.Stop()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskOutText);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskErrText)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;nugetPackages=$taskPackages})
    if($taskExit-ne 0){throw ($Name+' failed: '+$taskOutText+$taskErrText)}
}
try{
    foreach($taskTemplate in @('scene-events','scene-kit','scene-flow')){
        $taskKey=$taskTemplate.Substring(6);$taskName='GameplaySdk'+$taskKey;$taskGame=Join-Path $taskConsumer ('G/'+$taskKey)
        $taskCompile=if($taskKey-ceq'flow'){3}else{4}
        Invoke-GameplaySdkProcess ($taskKey+'-generate') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'new-game.ps1'),'-Template',$taskTemplate,'-Name',$taskName,'-OutputDirectory',$taskGame,'-Dotnet',$Dotnet)
        [xml]$taskProject=Get-Content -LiteralPath (Join-Path $taskGame ($taskName+'.csproj')) -Raw
        if($taskProject.SelectNodes('//ProjectReference').Count){throw 'ENGINE_PROJECT_REFERENCE'}
        $taskGameManifest=Get-Content -LiteralPath (Join-Path $taskGame 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
        if($taskGameManifest.engineRoot-cne''-or$taskGameManifest.publicProjectReferences.Count-ne0-or$taskGameManifest.binarySdk.profileId-cne($taskTemplate+'-v1')){throw 'GAME_MANIFEST_BINDING'}
        foreach($taskRuntime in $Runtime){
            $taskLabel=$taskRuntime.ToLowerInvariant();$taskRun=$taskKey+'-'+$taskLabel;$taskProduct=Join-Path $taskConsumer ('B/'+$taskRun)
            Invoke-GameplaySdkProcess ($taskRun+'-build') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'build-game.ps1'),'-Project',$taskGame,'-Runtime',$taskRuntime,'-Dotnet',$Dotnet,'-OutputDirectory',$taskProduct,'-BinaryLog',(Join-Path $OutputDirectory ($taskRun+'.binlog')))
            if($taskRuntime-ceq'CoreCLR'){$taskExecutable=$Dotnet;$taskPrefix=@((Join-Path $taskProduct ($taskName+'.dll')))}else{$taskExecutable=Join-Path $taskProduct ($taskName+'.exe');$taskPrefix=@()}
            $taskWindow=Join-Path $OutputDirectory ($taskRun+'-window')
            Invoke-GameplaySdkProcess ($taskRun+'-window') $taskExecutable ($taskPrefix+@((Join-Path $taskSdk 'shaders'),$taskWindow,'--self-test'))
            $taskGpuFile=if($taskKey-ceq'flow'){'flow.json'}else{'widgets.json'}
            $taskGpu=Get-Content -LiteralPath (Join-Path $taskWindow $taskGpuFile) -Raw|ConvertFrom-Json
            if($taskGpu.status-cne'passed'-or$taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or
                $taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed-or$taskGpu.handlesOpened-ne$taskGpu.handlesClosed){throw 'SDK_GAMEPLAY_RESOURCE_RESULT'}
            if($taskKey-ceq'flow'){
                if($taskGpu.frames-ne60-or$taskGpu.commands-ne10-or$taskGpu.saves-ne2-or$taskGpu.restores-ne1-or$taskGpu.failedCandidates-ne1-or$taskGpu.gameovers-ne1-or
                    -not$taskGpu.staleReleaseSafe-or$taskGpu.cancelled-ne1-or$taskGpu.sceneCreated-ne7-or$taskGpu.sceneDisposed-ne7-or$taskGpu.fontAcquired-ne$taskGpu.fontReleased-or
                    $taskGpu.result-cne'scene=red;phase=Play;score=7;time=13;physics=28;revision=9;activation=6'){throw 'SDK_FLOW_RESULT'}
            }else{
                $taskScore=if($taskKey-ceq'kit'){13}else{113};$taskUi=if($taskKey-ceq'kit'){4}else{3}
                if($taskGpu.frames-ne40-or$taskGpu.score-ne$taskScore-or$taskGpu.uiActivations-ne$taskUi-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or
                    -not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or-not$taskGpu.resized-or$taskGpu.diagnosticCaptures-ne7-or$taskGpu.nativeTextAcquired-ne$taskGpu.nativeTextReleased){throw 'SDK_EVENT_KIT_RESULT'}
                $taskResultName=if($taskKey-ceq'kit'){'kit-result.txt'}else{'event-result.txt'}
                $taskExpected=if($taskKey-ceq'kit'){'pickup=1;door=1;hp=85;score=13;time=0;goal=True;replay=True'}else{'pickup=1;door=1;contacts=1;score=113;replay=True'}
                if([IO.File]::ReadAllText((Join-Path $taskWindow $taskResultName))-cne$taskExpected){throw 'SDK_GAMEPLAY_LOGIC_RESULT'}
            }
            Invoke-GameplaySdkProcess ($taskRun+'-graph') $Dotnet @('msbuild',(Join-Path $taskGame ($taskName+'.csproj')),'-p:PublishAot=false','-p:RuntimeIdentifier=win-x64','-getItem:Compile,ProjectReference')
            $taskGraph=Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskRun+'-graph.stdout.log')) -Raw|ConvertFrom-Json
            if($taskGraph.Items.ProjectReference.Count-ne0-or$taskGraph.Items.Compile.Count-ne$taskCompile){throw 'CONSUMER_COMPILE_GRAPH'}
            foreach($taskSource in $taskGraph.Items.Compile){if(-not$taskSource.FullPath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'ENGINE_SOURCE_COMPILED'}}
            $taskRuns.Add([ordered]@{template=$taskTemplate;runtime=$taskRuntime;product=$taskProduct;game=$taskGame;window=$taskWindow;compileItems=$taskCompile;engineProjectReferences=0;referenceSourcesPresent=$false;gpu=$taskGpu})
        }
        if($Runtime.Count-eq2){
            # Real window runs can receive OS hover/exit on different frames. Each full history must replay
            # to its own saved Logic (asserted by the game); compare authoritative state across runs.
            $taskFiles=if($taskKey-ceq'flow'){@('checkpoint.bin','final.bin','result.txt','trace.txt')}elseif($taskKey-ceq'kit'){@('session.bin','logic.bin','kit-result.txt')}else{@('session.bin','logic.bin','event-result.txt')}
            foreach($taskFile in $taskFiles){
                $taskA=Join-Path $OutputDirectory ($taskKey+'-coreclr-window/'+$taskFile);$taskB=Join-Path $OutputDirectory ($taskKey+'-nativeaot-window/'+$taskFile)
                if([Convert]::ToBase64String([IO.File]::ReadAllBytes($taskA))-cne[Convert]::ToBase64String([IO.File]::ReadAllBytes($taskB))){throw ('CORECLR_NATIVE_BYTES_DIFFER: '+$taskFile)}
            }
            if($taskKey-cne'flow'){
                foreach($taskFile in @('events.txt',($taskKey.Replace('events','event')+'-history.bin'))){
                    $taskA=Join-Path $OutputDirectory ($taskKey+'-coreclr-window/'+$taskFile);$taskB=Join-Path $OutputDirectory ($taskKey+'-nativeaot-window/'+$taskFile)
                    $taskHashA=(Get-FileHash -LiteralPath $taskA).Hash.ToLowerInvariant();$taskHashB=(Get-FileHash -LiteralPath $taskB).Hash.ToLowerInvariant()
                    $taskInputComparisons.Add([ordered]@{template=$taskTemplate;file=$taskFile;coreclrSha256=$taskHashA;nativeaotSha256=$taskHashB;equal=($taskHashA-ceq$taskHashB);replayedPerRun=$true;authoritativeStateEqual=$true})
                }
            }
        }
    }
    [ordered]@{status='passed';templates=@('scene-events','scene-kit','scene-flow');consumer=$taskConsumer;sdk=$taskSdk;engineSourceAbsent=$true;referenceSourceAbsent=$true;initialNugetCacheEmpty=$true;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray();inputComparisons=$taskInputComparisons.ToArray()}|
        ConvertTo-Json -Depth 11|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output ('Gameplay SDK verified: '+$OutputDirectory)
}catch{
    [ordered]@{status='failed';consumer=$taskConsumer;diagnostic=$_.Exception.Message;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray()}|ConvertTo-Json -Depth 11|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    throw
}
} finally {
    $null=Complete-SdkTempWorkspace -Workspace $taskSdkTemp -EvidenceDirectory $OutputDirectory
}
