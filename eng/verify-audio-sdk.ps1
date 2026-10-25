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
$taskSdkTemp=New-SdkTempWorkspace -Prefix 'lga' -EvidenceDirectory $OutputDirectory
$taskConsumer=$taskSdkTemp.Root
try {
if($taskConsumer.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Consumer must be outside the engine checkout.'}
$taskSdk=Join-Path $taskConsumer 'S';$taskGame=Join-Path $taskConsumer 'G';$taskPackages=Join-Path $taskConsumer 'P';$taskCliHome=Join-Path $taskConsumer 'H'
$null=New-Item -ItemType Directory -Path $taskSdk,$taskPackages,$taskCliHome
$taskManifest=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
if($taskManifest.contract-cne'engine-binary-sdk-v1'-or-not($taskManifest.profiles|Where-Object templateId -CEQ 'scene-audio-v1')){throw 'SDK_AUDIO_PROFILE_REQUIRED'}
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
$taskCommands=[Collections.Generic.List[object]]::new();$taskRuns=[Collections.Generic.List[object]]::new()
function Invoke-AudioSdkProcess([string]$Name,[string]$Executable,[string[]]$Arguments){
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
    Invoke-AudioSdkProcess 'generate' $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'new-game.ps1'),'-Template','scene-audio','-Name','AudioSdkCheck','-OutputDirectory',$taskGame,'-Dotnet',$Dotnet)
    [xml]$taskProject=Get-Content -LiteralPath (Join-Path $taskGame 'AudioSdkCheck.csproj') -Raw
    if($taskProject.SelectNodes('//ProjectReference').Count){throw 'ENGINE_PROJECT_REFERENCE'}
    foreach($taskRuntime in $Runtime){
        $taskLabel=$taskRuntime.ToLowerInvariant();$taskProduct=Join-Path $taskConsumer ('B/'+$taskLabel)
        Invoke-AudioSdkProcess ($taskLabel+'-build') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'build-game.ps1'),'-Project',$taskGame,'-Runtime',$taskRuntime,'-Dotnet',$Dotnet,'-OutputDirectory',$taskProduct,'-BinaryLog',(Join-Path $OutputDirectory ($taskLabel+'.binlog')))
        if($taskRuntime-ceq'CoreCLR'){$taskExecutable=$Dotnet;$taskPrefix=@((Join-Path $taskProduct 'AudioSdkCheck.dll'))}else{$taskExecutable=Join-Path $taskProduct 'AudioSdkCheck.exe';$taskPrefix=@()}
        $taskWindow=Join-Path $OutputDirectory ($taskLabel+'-window')
        Invoke-AudioSdkProcess ($taskLabel+'-window') $taskExecutable ($taskPrefix+@((Join-Path $taskSdk 'shaders'),$taskWindow,'--self-test'))
        $taskGpu=Get-Content -LiteralPath (Join-Path $taskWindow 'widgets.json') -Raw|ConvertFrom-Json
        if($taskGpu.status-cne'passed'-or$taskGpu.frames-ne 40-or$taskGpu.score-ne 3-or$taskGpu.uiActivations-ne 5-or$taskGpu.worldClicks-ne 1-or
            $taskGpu.cancelledPresses-ne 1-or-not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or-not$taskGpu.resized-or
            $taskGpu.ordinaryImageReadbackBytes-ne 0-or$taskGpu.cpuImageTransferBytes-ne 0-or$taskGpu.diagnosticCaptures-ne 7-or
            $taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed-or$taskGpu.handlesOpened-ne$taskGpu.handlesClosed-or
            $taskGpu.nativeTextAcquired-ne$taskGpu.nativeTextReleased){throw 'SDK_AUDIO_RESULT'}
        $taskAudio=Get-Content -LiteralPath (Join-Path $taskWindow 'audio.json') -Raw|ConvertFrom-Json
        if($taskAudio.deviceStatus-cne'closed'-or$taskAudio.effects-ne3-or$taskAudio.pauseToggles-ne2-or$taskAudio.cacheImports-ne2-or
            $taskAudio.submitted-le0-or$taskAudio.playedFrames-le0-or$taskAudio.submitted-ne$taskAudio.completed+$taskAudio.cancelled-or
            $taskAudio.allocations-ne8-or$taskAudio.frees-ne8-or$taskAudio.prepared-ne4-or$taskAudio.unprepared-ne4-or
            $taskAudio.handlesOpened-ne1-or$taskAudio.handlesClosed-ne1){throw 'SDK_AUDIO_DEVICE_RESULT'}
        Invoke-AudioSdkProcess ($taskLabel+'-graph') $Dotnet @('msbuild',(Join-Path $taskGame 'AudioSdkCheck.csproj'),'-p:PublishAot=false','-p:RuntimeIdentifier=win-x64','-getItem:Compile,ProjectReference')
        $taskGraph=Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskLabel+'-graph.stdout.log')) -Raw|ConvertFrom-Json
        if($taskGraph.Items.ProjectReference.Count-ne 0-or$taskGraph.Items.Compile.Count-ne 4){throw 'CONSUMER_COMPILE_GRAPH'}
        foreach($taskSource in $taskGraph.Items.Compile){if(-not$taskSource.FullPath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'ENGINE_SOURCE_COMPILED'}}
        $taskRuns.Add([ordered]@{runtime=$taskRuntime;product=$taskProduct;compileItems=4;engineProjectReferences=0;referenceSourcesPresent=$false;gpu=$taskGpu;audio=$taskAudio})
    }
    if($taskRuns.Count-eq 2){
        foreach($taskFile in @('session.bin','logic.bin','events.txt','music.audio','effect.audio','assets/music.wav','assets/effect.wav','preview.wav')){
            if([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $OutputDirectory ('coreclr-window/'+$taskFile))))-cne[Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $OutputDirectory ('nativeaot-window/'+$taskFile))))){throw ('CORECLR_NATIVE_BYTES_DIFFER: '+$taskFile)}
        }
    }
    [ordered]@{status='passed';template='scene-audio';consumer=$taskConsumer;sdk=$taskSdk;game=$taskGame;engineSourceAbsent=$true;referenceSourceAbsent=$true;initialNugetCacheEmpty=$true;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray()}|
        ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output ('Audio SDK verified: '+$OutputDirectory)
}catch{
    [ordered]@{status='failed';consumer=$taskConsumer;diagnostic=$_.Exception.Message;commands=$taskCommands.ToArray()}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    throw
}
} finally {
    $null=Complete-SdkTempWorkspace -Workspace $taskSdkTemp -EvidenceDirectory $OutputDirectory
}
