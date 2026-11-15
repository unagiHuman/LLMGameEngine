#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$UpdateLocks)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'P6 evidence requires a new directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not(Test-Path -LiteralPath $taskDotnet)){$taskDotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$taskPwsh=(Get-Command pwsh -ErrorAction Stop).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_MULTILEVEL_LOOKUP='0'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskGpuStatus='unverified';$taskGameStatus='unverified';$taskPerformanceStatus='unverified'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
function Get-P6Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-P6Json([string]$Path,$Value){[IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 80)+"`n",$taskUtf8)}
function Confirm-P6([string]$Name,[bool]$Passed,$Observed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed});if(-not $Passed){throw ('P6 evidence check failed: '+$Name)}}
function Invoke-P6([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExitCode=0){
    Write-Host ('Running P6 '+$Name);$taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskStart=[Diagnostics.ProcessStartInfo]::new();$taskStart.FileName=$Executable;$taskStart.WorkingDirectory=$taskRoot
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart
    try{
        if(-not $taskProcess.Start()){throw ('Failed to start '+$Name)}
        $taskActualPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode
        $taskText=$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult()
    }finally{$taskProcess.Dispose()}
    $taskClock.Stop()
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskText+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;executableSha256=(Get-P6Hash $Executable);arguments=$Arguments;processId=$taskActualPid;exitCode=$taskExit;expectedExitCode=$ExpectedExitCode;passed=($taskExit-eq$ExpectedExitCode);wallClockMilliseconds=$taskClock.Elapsed.TotalMilliseconds;log=($Name+'.log')})
    if($taskExit-ne$ExpectedExitCode){throw ($Name+' failed. See '+(Join-Path $taskOutput ($Name+'.log')))}
    $taskText
}
function Get-P6Report([string]$Relative){Get-Content -LiteralPath (Join-Path $taskOutput $Relative) -Raw|ConvertFrom-Json}
function Confirm-P6Suite([string]$Name,[string]$Relative){
    $taskSuite=Get-P6Report $Relative
    Confirm-P6 $Name ($taskSuite.status-ceq'passed'-and@($taskSuite.checks).Count-gt0-and@($taskSuite.checks|Where-Object{-not $_.passed}).Count-eq0) @{report=$Relative;sha256=(Get-P6Hash (Join-Path $taskOutput $Relative));checks=@($taskSuite.checks).Count}
    $taskSuite
}
function Confirm-P6Identity([string]$Name,$Report,[string]$CommandName,[string]$BuildDirectory,[string]$Mode,[string]$Application){
    $taskCommand=@($taskCommands|Where-Object name -CEQ $CommandName)
    Confirm-P6 ($Name+'-actual-child-pid') ($taskCommand.Count-eq1-and$taskCommand[0].processId-gt0-and$Report.processId-eq$taskCommand[0].processId) @{reported=$Report.processId;observed=$(if($taskCommand.Count-eq1){$taskCommand[0].processId}else{$null});command=$CommandName}
    $taskExpectedHost=[IO.Path]::GetFullPath($taskCommand[0].executable)
    if($null-ne$Report.buildIdentity){
        $taskIdentity=$Report.buildIdentity
        Confirm-P6 ($Name+'-runtime-and-host') ($taskIdentity.runtime-ceq$Mode-and$taskIdentity.architecture-ceq'X64'-and$taskIdentity.framework-ceq'.NET 10.0.14'-and$taskIdentity.processId-eq$Report.processId-and[string]::Equals($taskIdentity.hostPath,$taskExpectedHost,[StringComparison]::OrdinalIgnoreCase)-and$taskIdentity.hostSha256-ceq$taskCommand[0].executableSha256) $taskIdentity
        [string[]]$taskExpectedNames=@(Get-ChildItem -LiteralPath $BuildDirectory -File|Where-Object{$_.Extension-in@('.exe','.dll','.json')}|ForEach-Object{$_.Name})
        [Array]::Sort($taskExpectedNames,[StringComparer]::Ordinal)
        $taskActualNames=@($taskIdentity.applicationFiles|ForEach-Object{$_.path})
        Confirm-P6 ($Name+'-complete-build-file-set') (($taskActualNames-join"`n")-ceq($taskExpectedNames-join"`n")) @{actual=$taskActualNames;expected=$taskExpectedNames}
        foreach($taskFile in $taskIdentity.applicationFiles){$taskReal=Get-Item -LiteralPath (Join-Path $BuildDirectory $taskFile.path);Confirm-P6 ($Name+'-build-'+$taskFile.path) ($taskFile.sha256-ceq(Get-P6Hash $taskReal.FullName)-and$taskFile.bytes-eq$taskReal.Length) $taskFile}
        $taskActualBuildText=($taskIdentity.applicationFiles|ForEach-Object{$_.path+'='+$_.sha256})-join"`n"
        $taskActualBuildHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskActualBuildText))).ToLowerInvariant()
        Confirm-P6 ($Name+'-build-hash') ($taskIdentity.buildHash-ceq$taskActualBuildHash) $taskActualBuildHash
    }else{
        Confirm-P6 ($Name+'-runtime-and-host') ($Report.mode-ceq$Mode-and$Report.architecture-ceq'X64'-and$Report.runtimeVersion-ceq'10.0.14'-and$Report.runtimeIdentifier-ceq'win-x64'-and[string]::Equals($Report.runtimeHostPath,$taskExpectedHost,[StringComparison]::OrdinalIgnoreCase)-and$Report.runtimeHostSha256-ceq$taskCommand[0].executableSha256) @{mode=$Report.mode;runtime=$Report.runtimeVersion;host=$Report.runtimeHostPath;hostSha256=$Report.runtimeHostSha256}
        [string[]]$taskExpectedNames=$(if($Mode-ceq'CoreCLR'){@('Engine.Rendering.ForwardProbe.dll','Engine.Rendering.Vulkan.dll','Engine.Rendering.dll','Silk.NET.Core.dll','Silk.NET.Vulkan.dll')}else{@($Application+'.exe')})
        [Array]::Sort($taskExpectedNames,[StringComparer]::Ordinal)
        $taskActualNames=@($Report.buildFiles|ForEach-Object{$_.name})
        Confirm-P6 ($Name+'-declared-code-file-set') (($taskExpectedNames-join"`n")-ceq($taskActualNames-join"`n")) @{expected=$taskExpectedNames;actual=$taskActualNames}
        foreach($taskFile in $Report.buildFiles){Confirm-P6 ($Name+'-build-'+$taskFile.name) ($taskFile.sha256-ceq(Get-P6Hash (Join-Path $BuildDirectory $taskFile.name))) $taskFile}
        $taskActualBuildText=(($Report.buildFiles|ForEach-Object{$_.name+'='+$_.sha256})-join"`n")+"`n"
        $taskActualBuildHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskActualBuildText))).ToLowerInvariant()
        Confirm-P6 ($Name+'-build-hash') ($Report.buildHash-ceq$taskActualBuildHash) $taskActualBuildHash
    }
}
function Get-P6SourceSnapshot{
    $taskSnapshotFiles=@(foreach($taskDirectory in @('src','eng','assets','tests','spec','third_party')){Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse|Where-Object{$_.FullName-notmatch'[\\/](bin|obj)[\\/]' }})
    $taskSnapshotFiles+=@('global.json','Directory.Build.props','NuGet.Config','LLMGameEngine.slnx','.gitattributes','.github/workflows/windows-core.yml')|ForEach-Object{Get-Item -LiteralPath (Join-Path $taskRoot $_)}
    @($taskSnapshotFiles|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/');sha256=(Get-P6Hash $_.FullName)}})
}
function Confirm-P6Ui([string]$Name,[string]$Relative,$Report){
    $taskWindow=Get-P6Report ($Relative+'/window.json')
    $taskTitleWindow=Get-P6Report ($Relative+'/title-window.json')
    foreach($taskWindowCase in @(@{name='title';observation=$taskTitleWindow},@{name='clear';observation=$taskWindow})){
        $taskObservation=$taskWindowCase.observation
        Confirm-P6 ($Name+'-native-window-'+$taskWindowCase.name) ($taskObservation.processId-eq$Report.processId-and$taskObservation.windowHandle-ne0-and$taskObservation.status-ceq'passed'-and$taskObservation.screenshotSha256-ceq(Get-P6Hash $taskObservation.screenshotPath)) @{window=$taskObservation.windowHandle;image=$taskObservation.screenshotPath;sha256=$taskObservation.screenshotSha256}
        $taskNativeCapture=$taskObservation.capture
        Confirm-P6 ($Name+'-actual-gdi-gpu-display-'+$taskWindowCase.name) ($null-ne$taskNativeCapture-and$taskNativeCapture.gpuRgbExact-and$taskNativeCapture.stateHeld-and$taskNativeCapture.printClientCalls-eq1-and$taskNativeCapture.comparedGpuPixels-eq262144-and$taskNativeCapture.matchingGpuPixels-eq262144-and$taskNativeCapture.nonzeroRgbPixels-gt262144-and$taskNativeCapture.gameViewX-eq12-and$taskNativeCapture.gameViewY-eq84-and$taskNativeCapture.gameViewWidth-eq512-and$taskNativeCapture.gameViewHeight-eq512-and$taskNativeCapture.gpuSourceRgbaSha256-ceq(Get-P6Hash (Join-Path $taskOutput ($Relative+'/'+$taskWindowCase.name+'-color.rgba')))-and@($taskNativeCapture.controls).Count-ge6-and@($taskNativeCapture.controls|Where-Object{$_.windowHandle-eq0-or$_.message-ne791-or([string]$_.text).Length-eq0-or$_.distinctRgbColors-le1}).Count-eq0) $taskNativeCapture
        $taskCapture=Get-P6Report ($Relative+'/'+$taskWindowCase.name+'-capture.json')
        $taskCaptureState=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskObservation.finalCanonicalState))).ToLowerInvariant()
        Confirm-P6 ($Name+'-gpu-game-binding-'+$taskWindowCase.name) ($taskCapture.origin-ceq'vulkan-gpu-attachment-readback'-and$taskCapture.binding.buildHash-ceq$Report.buildIdentity.buildHash-and$taskCapture.binding.canonicalState-ceq$taskObservation.finalCanonicalState-and$taskCapture.binding.stateSha256-ceq$taskCaptureState-and$taskCapture.width-eq256-and$taskCapture.height-eq256-and$taskCapture.colorSha256-ceq(Get-P6Hash (Join-Path $taskOutput ($Relative+'/'+$taskWindowCase.name+'-color.rgba')))-and$taskCapture.depthSha256-ceq(Get-P6Hash (Join-Path $taskOutput ($Relative+'/'+$taskWindowCase.name+'-depth.f32')))-and$taskCapture.objectIdSha256-ceq(Get-P6Hash (Join-Path $taskOutput ($Relative+'/'+$taskWindowCase.name+'-objectids.u32')))) $taskCapture.binding
    }
    Confirm-P6 ($Name+'-full-final-state') ($taskWindow.finalCanonicalState-ceq$Report.finalCanonicalState-and@($taskWindow.ui).Count-ge14-and@($taskWindow.ui|Where-Object{-not $_.applied}).Count-eq0) @{uiCommands=@($taskWindow.ui).Count;windowStateSha256=(Get-P6Report ($Relative+'/clear-capture.json')).binding.stateSha256}
    $taskInspectorFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskOutput $Relative) -Filter 'inspector-*.json' -File)
    Confirm-P6 ($Name+'-actual-inspector-selection-and-code-jump') ($taskInspectorFiles.Count-ge2-and$taskWindow.inspectorText.Length-gt0) @{packets=$taskInspectorFiles.Count;text=$taskWindow.inspectorText}
    foreach($taskInspectorFile in $taskInspectorFiles){$taskPacket=Get-Content -LiteralPath $taskInspectorFile.FullName -Raw|ConvertFrom-Json;Confirm-P6 ($Name+'-inspector-source-'+$taskInspectorFile.BaseName) ($taskPacket.sourceLine-gt0-and$taskPacket.sourceSha256-ceq(Get-P6Hash $taskPacket.sourcePath)-and$taskPacket.sourceSnippet.Length-gt0-and$taskPacket.binding.buildHash-ceq$Report.buildIdentity.buildHash-and$null-ne$taskPacket.object-and$taskPacket.object.objectId-eq$taskPacket.selectedObjectId) @{source=$taskPacket.sourcePath;line=$taskPacket.sourceLine;object=$taskPacket.selectedObjectId;codeJump=$taskPacket.codeJump}}
    foreach($taskSound in @(Get-P6Report ($Relative+'/sounds.json'))){
        [byte[]]$taskPcm=[byte[]]::new(5292);$taskPeak=0
        for($taskSampleIndex=0;$taskSampleIndex-lt2646;$taskSampleIndex++){
            $taskPhase=[long][Math]::Floor($taskSampleIndex*[double]$taskSound.frequency*65536/22050)%65536
            $taskTriangle=$(if($taskPhase-lt32768){$taskPhase*2-32768}else{98304-$taskPhase*2})
            $taskValue=$(if($taskSound.muted){0}else{[int][Math]::Truncate([Math]::Truncate($taskTriangle*$taskSound.gainPermille/1000.0)/4)})
            $taskPeak=[Math]::Max($taskPeak,[Math]::Abs($taskValue));$taskPcm[2*$taskSampleIndex]=[byte]($taskValue-band255);$taskPcm[2*$taskSampleIndex+1]=[byte](($taskValue-shr8)-band255)
        }
        $taskPcmSha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskPcm)).ToLowerInvariant()
        Confirm-P6 ($Name+'-actual-pcm-'+$taskSound.cue) ($taskSound.samples-eq2646-and$taskSound.peak-eq$taskPeak-and$taskSound.pcmSha256-ceq$taskPcmSha-and(($taskSound.status-ceq'completed'-and$taskSound.openResult-eq0-and$taskSound.writeResult-eq0-and$taskSound.headerDone-and$taskSound.unprepared-and$taskSound.freed)-or$taskSound.status-ceq'unverified-device-unavailable'-or$taskSound.status-ceq'unverified-native-completion')) $taskSound
    }
}
Push-Location $taskRoot
try{
    $taskFrozen=[ordered]@{
        'spec/p6-windows-acceptance.md'='5347bbd7beeae1419a475dba52634d567daf8814bd855e65e6d92c12de941dd0'
        'tests/p6/fixtures-v1.json'='916fa0a5a707804685add3a89ab8ff6a80d149fbc8b7fb2f8af295800b69b29e'
        'spec/p6-contract-details-v1.md'='08fe75f172162c55e0230a021ce35c365affaaa35e08ce0f482fb5699c5e0f9c'
        'tests/p6/contract-details-v1.json'='2e53558c64e10575a60c76954bae265ce1e4714640848a66ed72427763087601'
        'tests/p6/scenes-v1.json'='6db1d9194e6d65ca8bddb773d5bab9f4f4d03b853c18257112b90f3189f537ab'
    }
    foreach($taskPath in $taskFrozen.Keys){Confirm-P6 ('frozen-'+$taskPath) ((Get-P6Hash $taskPath)-ceq$taskFrozen[$taskPath]) $taskFrozen[$taskPath]}
    $taskShaderOutput=Join-Path $taskOutput 'shaders'
    $null=Invoke-P6 'fixed-p6-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaderOutput)
    $taskShaderReport=Get-P6Report 'shaders/report.json'
    Confirm-P6 'actual-independent-shaders-and-reflection' ($taskShaderReport.status-ceq'passed'-and@($taskShaderReport.products).Count-eq10-and$taskShaderReport.repeatedBuildBytesEqual) @{products=@($taskShaderReport.products).Count;archiveSha256=$taskShaderReport.archiveSha256}
    $taskLockArgs=$(if($UpdateLocks){@('--force-evaluate')}else{@('--locked-mode')})
    $null=Invoke-P6 'locked-windows-sdk' $taskDotnet (@('restore','eng/WindowsSdk/WindowsSdk.csproj')+$taskLockArgs)
    $taskProjects=@('Engine.Rendering.ForwardProbe','Engine.Gameplay.Probe','Samples.GravityGate','Engine.Gameplay.SdkGenerator')
    foreach($taskProjectName in $taskProjects){
        $taskProject='src/'+$taskProjectName+'/'+$taskProjectName+'.csproj'
        $null=Invoke-P6 ($taskProjectName+'-restore') $taskDotnet (@('restore',$taskProject,'-r','win-x64','-p:PublishAot=true')+$taskLockArgs)
        $null=Invoke-P6 ($taskProjectName+'-coreclr-build') $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',(Join-Path $taskOutput ($taskProjectName+'-coreclr')))
        if($taskProjectName-cne'Engine.Gameplay.SdkGenerator'){
            $null=Invoke-P6 ($taskProjectName+'-nativeaot-publish') $taskDotnet @('publish',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',(Join-Path $taskOutput ($taskProjectName+'-native')))
        }
    }
    foreach($taskMode in @('coreclr','native')){
        $taskRenderingExecutable=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'Engine.Rendering.ForwardProbe-native/Engine.Rendering.ForwardProbe.exe'})
        $taskRenderingArgs=@('--cpu','--fixture',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--scenes',(Join-Path $taskRoot 'tests/p6/scenes-v1.json'),'--reflection',(Join-Path $taskShaderOutput 'a/forward.frag.spv.reflection.json'),'--output',(Join-Path $taskOutput ($taskMode+'-render-cpu')))
        if($taskMode-ceq'coreclr'){$taskRenderingArgs=@((Join-Path $taskOutput 'Engine.Rendering.ForwardProbe-coreclr/Engine.Rendering.ForwardProbe.dll'))+$taskRenderingArgs}
        $null=Invoke-P6 ($taskMode+'-render-cpu-suite') $taskRenderingExecutable $taskRenderingArgs
        $taskRenderCpu=Confirm-P6Suite ($taskMode+'-render-cpu-accepted') ($taskMode+'-render-cpu/report.json')
        $taskIdentityMode=$(if($taskMode-ceq'coreclr'){'CoreCLR'}else{'NativeAOT'})
        Confirm-P6Identity ($taskMode+'-render-cpu') $taskRenderCpu ($taskMode+'-render-cpu-suite') (Join-Path $taskOutput ('Engine.Rendering.ForwardProbe-'+$taskMode)) $taskIdentityMode 'Engine.Rendering.ForwardProbe'
        foreach($taskCopiedFixture in @(@{name='fixture.json';source='tests/p6/fixtures-v1.json'},@{name='details.json';source='tests/p6/contract-details-v1.json'},@{name='scenes.json';source='tests/p6/scenes-v1.json'})){Confirm-P6 ($taskMode+'-render-'+$taskCopiedFixture.name) ((Get-P6Hash (Join-Path $taskOutput ($taskMode+'-render-cpu/'+$taskCopiedFixture.name)))-ceq$taskFrozen[$taskCopiedFixture.source]) $taskFrozen[$taskCopiedFixture.source]}
        $taskGameExecutable=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'Engine.Gameplay.Probe-native/Engine.Gameplay.Probe.exe'})
        $taskGameArgs=@('--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',(Join-Path $taskOutput ($taskMode+'-game-cpu')))
        if($taskMode-ceq'coreclr'){$taskGameArgs=@((Join-Path $taskOutput 'Engine.Gameplay.Probe-coreclr/Engine.Gameplay.Probe.dll'))+$taskGameArgs}
        $null=Invoke-P6 ($taskMode+'-game-cpu-suite') $taskGameExecutable $taskGameArgs
        $taskGameCpu=Confirm-P6Suite ($taskMode+'-game-cpu-accepted') ($taskMode+'-game-cpu/report.json')
        Confirm-P6Identity ($taskMode+'-game-cpu') $taskGameCpu ($taskMode+'-game-cpu-suite') (Join-Path $taskOutput ('Engine.Gameplay.Probe-'+$taskMode)) $taskIdentityMode 'Engine.Gameplay.Probe'
        Confirm-P6 ($taskMode+'-game-fixed-fixture-binding') ($taskGameCpu.fixtureSha256-ceq$taskFrozen['tests/p6/fixtures-v1.json']-and$taskGameCpu.detailsSha256-ceq$taskFrozen['tests/p6/contract-details-v1.json']) @{fixture=$taskGameCpu.fixtureSha256;details=$taskGameCpu.detailsSha256}
        $taskNegativeNames=@($taskRenderCpu.checks|Where-Object passed|ForEach-Object name)+@($taskGameCpu.checks|Where-Object passed|ForEach-Object name)
        foreach($taskNegativeCase in (Get-Content -LiteralPath 'tests/p6/fixtures-v1.json' -Raw|ConvertFrom-Json).negativeCases){Confirm-P6 ($taskMode+'-frozen-negative-'+$taskNegativeCase) ($taskNegativeCase-cin$taskNegativeNames) $taskNegativeCase}
        $taskTape=Join-Path $taskOutput ($taskMode+'-game-cpu/input-open.json')
        $taskSampleExecutable=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'Samples.GravityGate-native/Samples.GravityGate.exe'})
        [string[]]$taskPrefix=@(if($taskMode-ceq'coreclr'){Join-Path $taskOutput 'Samples.GravityGate-coreclr/Samples.GravityGate.dll'})
        $null=Invoke-P6 ($taskMode+'-game-new-process') $taskSampleExecutable ($taskPrefix+@('--headless','--input',$taskTape,'--ticks','112','--saveAt','64','--output',(Join-Path $taskOutput ($taskMode+'-game-start'))))
        $null=Invoke-P6 ($taskMode+'-game-resume-process') $taskSampleExecutable ($taskPrefix+@('--headless','--input',$taskTape,'--resume',(Join-Path $taskOutput ($taskMode+'-game-start/save-tick64.json')),'--ticks','112','--output',(Join-Path $taskOutput ($taskMode+'-game-resume'))))
        $taskStart=Get-P6Report ($taskMode+'-game-start/report.json');$taskResume=Get-P6Report ($taskMode+'-game-resume/report.json')
        Confirm-P6Identity ($taskMode+'-game-start') $taskStart ($taskMode+'-game-new-process') (Join-Path $taskOutput ('Samples.GravityGate-'+$taskMode)) $taskIdentityMode 'Samples.GravityGate'
        Confirm-P6Identity ($taskMode+'-game-resume') $taskResume ($taskMode+'-game-resume-process') (Join-Path $taskOutput ('Samples.GravityGate-'+$taskMode)) $taskIdentityMode 'Samples.GravityGate'
        Confirm-P6 ($taskMode+'-actual-pid-save-resume') ($taskStart.status-ceq'passed'-and$taskResume.status-ceq'passed'-and$taskStart.processId-ne$taskResume.processId-and$taskStart.finalCanonicalState-ceq$taskResume.finalCanonicalState) @{startProcessId=$taskStart.processId;resumeProcessId=$taskResume.processId;startReport=($taskMode+'-game-start/report.json');resumeReport=($taskMode+'-game-resume/report.json')}
        $taskStartRows=@(Get-P6Report ($taskMode+'-game-start/states.json'));$taskResumeRows=@(Get-P6Report ($taskMode+'-game-resume/states.json'))
        $taskSaveRow=@($taskStartRows|Where-Object simulationTick -EQ 64)
        Confirm-P6 ($taskMode+'-restore-ready-full-state') ($taskSaveRow.Count-eq1-and$taskResume.restoreReadyCanonicalState-ceq$taskSaveRow[0].canonicalState-and$taskResumeRows[0].canonicalState-ceq$taskSaveRow[0].canonicalState) @{saveTick=64;readyReport=($taskMode+'-game-resume/report.json')}
        Confirm-P6 ($taskMode+'-actual-full-suffix-count') ($taskStartRows.Count-eq113-and$taskResumeRows.Count-eq49) @{startRows=$taskStartRows.Count;resumeRows=$taskResumeRows.Count}
        foreach($taskResumedRow in $taskResumeRows){$taskOriginal=@($taskStartRows|Where-Object simulationTick -EQ $taskResumedRow.simulationTick);$taskComputedSha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskResumedRow.canonicalState))).ToLowerInvariant();Confirm-P6 ($taskMode+'-suffix-tick-'+$taskResumedRow.simulationTick) ($taskOriginal.Count-eq1-and$taskOriginal[0].canonicalState-ceq$taskResumedRow.canonicalState-and$taskOriginal[0].stateSha256-ceq$taskComputedSha-and$taskResumedRow.stateSha256-ceq$taskComputedSha) $taskResumedRow.stateSha256}
        $null=Invoke-P6 ($taskMode+'-game-v1-migration-process') $taskSampleExecutable ($taskPrefix+@('--headless','--input',$taskTape,'--resume',(Join-Path $taskOutput ($taskMode+'-game-cpu/save-v1.json')),'--ticks','112','--output',(Join-Path $taskOutput ($taskMode+'-game-migration'))))
        $taskMigrated=Get-P6Report ($taskMode+'-game-migration/report.json')
        Confirm-P6Identity ($taskMode+'-game-migration') $taskMigrated ($taskMode+'-game-v1-migration-process') (Join-Path $taskOutput ('Samples.GravityGate-'+$taskMode)) $taskIdentityMode 'Samples.GravityGate'
        Confirm-P6 ($taskMode+'-v1-migration-full-ready-and-suffix') ($taskMigrated.status-ceq'passed'-and$taskMigrated.restoreReadyCanonicalState-ceq$taskResume.restoreReadyCanonicalState-and(Get-P6Hash (Join-Path $taskOutput ($taskMode+'-game-migration/states.json')))-ceq(Get-P6Hash (Join-Path $taskOutput ($taskMode+'-game-resume/states.json')))) @{migrated=($taskMode+'-game-migration/restore-ready-save.json');suffix=($taskMode+'-game-migration/states.json')}
    }
    foreach($taskPayload in @('physics-states.json','game-states.json','input-freefall.json','input-closed.json','input-open.json','save-tick64.json')){Confirm-P6 ('runtime-raw-equality-'+$taskPayload) ((Get-P6Hash (Join-Path $taskOutput ('coreclr-game-cpu/'+$taskPayload)))-ceq(Get-P6Hash (Join-Path $taskOutput ('native-game-cpu/'+$taskPayload)))) @{left=('coreclr-game-cpu/'+$taskPayload);right=('native-game-cpu/'+$taskPayload)}}
    $taskSourceBefore=@(Get-P6SourceSnapshot)
    foreach($taskReservedName in @('int','return','void')){
        $taskInvalidSource=Join-Path $taskOutput ('invalid-template-'+$taskReservedName)
        $null=Invoke-P6 ('sdk-refuse-reserved-name-'+$taskReservedName) $taskDotnet @((Join-Path $taskOutput 'Engine.Gameplay.SdkGenerator-coreclr/Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate'),'--engineRoot',$taskRoot,'--name',$taskReservedName,'--output',$taskInvalidSource) 1
        Confirm-P6 ('sdk-invalid-name-no-project-'+$taskReservedName) (-not(Test-Path -LiteralPath $taskInvalidSource)) $taskReservedName
    }
    $taskDemoSource=Join-Path $taskOutput 'template-source'
    $null=Invoke-P6 'generate-independent-game' $taskDotnet @((Join-Path $taskOutput 'Engine.Gameplay.SdkGenerator-coreclr/Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate'),'--engineRoot',$taskRoot,'--name','DemoGate','--output',$taskDemoSource)
    $taskDemoProject=Join-Path $taskDemoSource 'DemoGate.csproj'
    Confirm-P6 'template-actual-project-generated' (Test-Path -LiteralPath $taskDemoProject) @{project='template-source/DemoGate.csproj'}
    # Initial lock creation evaluates the new dependency graph. The engine sources and locks must remain byte-identical, checked below.
    $null=Invoke-P6 'template-initial-restore' $taskDotnet @('restore',$taskDemoProject,'-r','win-x64','-p:PublishAot=true','--force-evaluate')
    $null=Invoke-P6 'template-locked-restore' $taskDotnet @('restore',$taskDemoProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $null=Invoke-P6 'template-coreclr-build' $taskDotnet @('build',$taskDemoProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',(Join-Path $taskOutput 'template-coreclr'))
    $null=Invoke-P6 'template-nativeaot-publish' $taskDotnet @('publish',$taskDemoProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',(Join-Path $taskOutput 'template-native'))
    $taskTemplateTape=Join-Path $taskOutput 'coreclr-game-cpu/input-open.json'
    $null=Invoke-P6 'template-coreclr-game-startup' $taskDotnet @((Join-Path $taskOutput 'template-coreclr/DemoGate.dll'),'--headless','--input',$taskTemplateTape,'--ticks','112','--output',(Join-Path $taskOutput 'template-coreclr-start'))
    $null=Invoke-P6 'template-nativeaot-game-startup' (Join-Path $taskOutput 'template-native/DemoGate.exe') @('--headless','--input',$taskTemplateTape,'--ticks','112','--output',(Join-Path $taskOutput 'template-native-start'))
    $taskSourceAfter=@(Get-P6SourceSnapshot)
    Write-P6Json (Join-Path $taskOutput 'template-engine-source-preservation.json') ([ordered]@{before=$taskSourceBefore;after=$taskSourceAfter})
    Confirm-P6 'template-public-api-build-without-engine-patch' ((ConvertTo-Json -InputObject $taskSourceBefore -Depth 8 -Compress)-ceq(ConvertTo-Json -InputObject $taskSourceAfter -Depth 8 -Compress)) @{sourceFiles=$taskSourceBefore.Count;beforeAndAfter='template-engine-source-preservation.json';generatedProject='template-source/DemoGate.csproj'}
    $taskTemplateClr=Get-P6Report 'template-coreclr-start/report.json';$taskTemplateAot=Get-P6Report 'template-native-start/report.json'
    Confirm-P6Identity 'template-coreclr-start' $taskTemplateClr 'template-coreclr-game-startup' (Join-Path $taskOutput 'template-coreclr') 'CoreCLR' 'DemoGate'
    Confirm-P6Identity 'template-native-start' $taskTemplateAot 'template-nativeaot-game-startup' (Join-Path $taskOutput 'template-native') 'NativeAOT' 'DemoGate'
    Confirm-P6 'generated-game-actual-both-runtimes' ($taskTemplateClr.status-ceq'passed'-and$taskTemplateAot.status-ceq'passed'-and$taskTemplateClr.finalCanonicalState-ceq$taskTemplateAot.finalCanonicalState) @{coreclr='template-coreclr-start/report.json';nativeaot='template-native-start/report.json'}
    $null=Invoke-P6 'package-native-game' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'pack-p6-game.ps1'),'-NativeDirectory',(Join-Path $taskOutput 'Samples.GravityGate-native'),'-ShaderDirectory',(Join-Path $taskShaderOutput 'a'),'-OutputDirectory',(Join-Path $taskOutput 'distribution'))
    $null=Invoke-P6 'distribution-native-actual-startup' (Join-Path $taskOutput 'distribution/Samples.GravityGate.exe') @('--headless','--input',$taskTemplateTape,'--ticks','112','--output',(Join-Path $taskOutput 'distribution-start'))
    $taskDistributionReport=Get-P6Report 'distribution-start/report.json'
    Confirm-P6Identity 'distribution-start' $taskDistributionReport 'distribution-native-actual-startup' (Join-Path $taskOutput 'distribution') 'NativeAOT' 'Samples.GravityGate'
    Confirm-P6 'packaged-native-game-starts-and-clears' ($taskDistributionReport.status-ceq'passed'-and$taskDistributionReport.finalCanonicalState-ceq(Get-P6Report 'native-game-start/report.json').finalCanonicalState) @{distribution='distribution/distribution.json';startup='distribution-start/report.json'}
    $taskGameStatus='passed';$taskPerformanceGoals=[Collections.Generic.List[object]]::new()
    foreach($taskMode in @('coreclr','native')){
        $taskCpuRender=Get-P6Report ($taskMode+'-render-cpu/report.json')
        $taskPerformanceGoals.Add([ordered]@{name=($taskMode+'-prepared-extraction');goalMet=$taskCpuRender.extraction.goalMet;observed=$taskCpuRender.extraction})
    }
    if($Gpu){
        foreach($taskMode in @('coreclr','native')){
            $taskIdentityMode=$(if($taskMode-ceq'coreclr'){'CoreCLR'}else{'NativeAOT'})
            $taskRenderExe=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'Engine.Rendering.ForwardProbe-native/Engine.Rendering.ForwardProbe.exe'})
            [string[]]$taskRenderPrefix=@(if($taskMode-ceq'coreclr'){Join-Path $taskOutput 'Engine.Rendering.ForwardProbe-coreclr/Engine.Rendering.ForwardProbe.dll'})
            $taskGpuArgs=$taskRenderPrefix+@('--gpu','--fixture',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--scenes',(Join-Path $taskRoot 'tests/p6/scenes-v1.json'),'--output',(Join-Path $taskOutput ($taskMode+'-render-gpu')),'--vertex',(Join-Path $taskShaderOutput 'a/forward.vert.spv'),'--fragment',(Join-Path $taskShaderOutput 'a/forward.frag.spv'),'--shadow',(Join-Path $taskShaderOutput 'a/shadow.vert.spv'),'--uiVertex',(Join-Path $taskShaderOutput 'a/ui.vert.spv'),'--uiFragment',(Join-Path $taskShaderOutput 'a/ui.frag.spv'),'--reflection',(Join-Path $taskShaderOutput 'a/forward.frag.spv.reflection.json'))
            $null=Invoke-P6 ($taskMode+'-actual-forward-gpu') $taskRenderExe $taskGpuArgs
            $taskGpuReport=Confirm-P6Suite ($taskMode+'-forward-gpu-accepted') ($taskMode+'-render-gpu/report.json')
            Confirm-P6Identity ($taskMode+'-render-gpu') $taskGpuReport ($taskMode+'-actual-forward-gpu') (Join-Path $taskOutput ('Engine.Rendering.ForwardProbe-'+$taskMode)) $taskIdentityMode 'Engine.Rendering.ForwardProbe'
            Confirm-P6 ($taskMode+'-actual-gpu-scope') ($taskGpuReport.gpuStatus-ceq'passed'-and@($taskGpuReport.captures).Count-ge17-and$taskGpuReport.afterDispose.live-eq0-and$taskGpuReport.afterDispose.allocationBytes-eq0) @{captures=@($taskGpuReport.captures).Count;before=$taskGpuReport.beforeDispose;after=$taskGpuReport.afterDispose}
            $taskExpectedShaders=@('forward.vert.spv','forward.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json')
            Confirm-P6 ($taskMode+'-gpu-shader-set') (@($taskGpuReport.shaderFiles).Count-eq6-and@($taskGpuReport.shaderFiles|Group-Object name|Where-Object Count -NE 1).Count-eq0-and@($taskGpuReport.shaderFiles|Where-Object{$_.name-notin$taskExpectedShaders}).Count-eq0) $taskGpuReport.shaderFiles
            foreach($taskShaderFile in $taskGpuReport.shaderFiles){Confirm-P6 ($taskMode+'-shader-'+$taskShaderFile.name) ($taskShaderFile.sha256-ceq(Get-P6Hash (Join-Path $taskShaderOutput ('a/'+$taskShaderFile.name)))) $taskShaderFile.sha256}
            foreach($taskCapture in $taskGpuReport.captures){
                $taskCapturePath=Join-Path $taskOutput ($taskMode+'-render-gpu/'+$taskCapture.name)
                $taskStateHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskCapture.binding.canonicalState))).ToLowerInvariant()
                Confirm-P6 ($taskMode+'-capture-binding-'+$taskCapture.name) ($taskCapture.binding.buildHash-ceq$taskGpuReport.buildHash-and$taskCapture.binding.stateSha256-ceq$taskStateHash-and$taskCapture.binding.assetHash-ceq$taskCapture.sceneSha256-and$taskCapture.sceneSha256-ceq(Get-P6Hash (Join-Path $taskCapturePath 'scene.json'))-and$taskCapture.colorSha256-ceq(Get-P6Hash (Join-Path $taskCapturePath 'color.rgba'))-and$taskCapture.depthSha256-ceq(Get-P6Hash (Join-Path $taskCapturePath 'depth.f32le'))-and$taskCapture.objectIdSha256-ceq(Get-P6Hash (Join-Path $taskCapturePath 'object-id.u32le'))-and$taskCapture.shadowSha256-ceq(Get-P6Hash (Join-Path $taskCapturePath 'shadow-depth.f32le'))) @{frame=($taskMode+'-render-gpu/'+$taskCapture.name+'/frame.json');stateSha256=$taskStateHash}
            }
            $taskPerformanceGoals.Add([ordered]@{name=($taskMode+'-device-timestamp-p95');goalMet=$taskGpuReport.gpuTiming.goalMet;observed=$taskGpuReport.gpuTiming})
            $taskPerformanceGoals.Add([ordered]@{name=($taskMode+'-whole-capture-p95');goalMet=$taskGpuReport.wholeCaptureTiming.goalMet;observed=$taskGpuReport.wholeCaptureTiming})
            $taskPerformanceRows=@(Get-P6Report ($taskMode+'-render-gpu/performance-samples.json'))
            Confirm-P6 ($taskMode+'-raw-performance-sample-binding') ($taskPerformanceRows.Count-eq32-and$taskGpuReport.performanceSamplesSha256-ceq(Get-P6Hash (Join-Path $taskOutput ($taskMode+'-render-gpu/performance-samples.json')))-and$taskGpuReport.finalSubmissionLedger[-1].serial-eq$taskGpuReport.beforeDispose.completedSerial) @{samples=$taskPerformanceRows.Count;sha256=$taskGpuReport.performanceSamplesSha256;ledgerCount=@($taskGpuReport.finalSubmissionLedger).Count}
            $taskCandidate=Join-Path $taskOutput ($taskMode+'-render-gpu/instance-draw')
            $taskBaselineBefore=Get-P6Hash (Join-Path $taskCandidate 'baseline-manifest.json')
            $null=Invoke-P6 ($taskMode+'-readonly-visual-compare') $taskRenderExe ($taskRenderPrefix+@('--visualCompare',(Join-Path $taskOutput ($taskMode+'-render-gpu/single-draw')),$taskCandidate))
            $taskUnapproved=Join-Path $taskOutput ($taskMode+'-unapproved-baseline')
            $null=Invoke-P6 ($taskMode+'-refuse-unapproved-visual-adoption') $taskRenderExe ($taskRenderPrefix+@('--adopt',$taskCandidate,$taskUnapproved)) 1
            Confirm-P6 ($taskMode+'-baseline-candidate-remains-byte-identical') (-not(Test-Path -LiteralPath $taskUnapproved)-and$taskBaselineBefore-ceq(Get-P6Hash (Join-Path $taskCandidate 'baseline-manifest.json'))) @{candidate=($taskMode+'-render-gpu/instance-draw');sha256=$taskBaselineBefore;approvedBaseline='not-created'}
            foreach($taskShadow in $taskGpuReport.shadowGoals){$taskPerformanceGoals.Add([ordered]@{name=($taskMode+'-'+$taskShadow.profile+'-shadow-receiver');goalMet=$taskShadow.goalMet;observed=$taskShadow})}
            $taskSampleExe=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'Samples.GravityGate-native/Samples.GravityGate.exe'})
            [string[]]$taskSamplePrefix=@(if($taskMode-ceq'coreclr'){Join-Path $taskOutput 'Samples.GravityGate-coreclr/Samples.GravityGate.dll'})
            $null=Invoke-P6 ($taskMode+'-actual-game-ui-audio') $taskSampleExe ($taskSamplePrefix+@('--ui-probe','--shaders',(Join-Path $taskShaderOutput 'a'),'--output',(Join-Path $taskOutput ($taskMode+'-game-ui'))))
            $taskUiReport=Confirm-P6Suite ($taskMode+'-game-native-ui-accepted') ($taskMode+'-game-ui/report.json')
            Confirm-P6Identity ($taskMode+'-game-ui') $taskUiReport ($taskMode+'-actual-game-ui-audio') (Join-Path $taskOutput ('Samples.GravityGate-'+$taskMode)) $taskIdentityMode 'Samples.GravityGate'
            Confirm-P6Ui ($taskMode+'-game-ui') ($taskMode+'-game-ui') $taskUiReport
            $null=Invoke-P6 ($taskMode+'-live-ui-resume-process') $taskSampleExe ($taskSamplePrefix+@('--headless','--input',(Join-Path $taskOutput ($taskMode+'-game-ui/live-input.json')),'--resume',(Join-Path $taskOutput ($taskMode+'-game-ui/live-save.json')),'--ticks','112','--output',(Join-Path $taskOutput ($taskMode+'-live-resume'))))
            $taskLiveResume=Get-P6Report ($taskMode+'-live-resume/report.json')
            Confirm-P6Identity ($taskMode+'-live-resume') $taskLiveResume ($taskMode+'-live-ui-resume-process') (Join-Path $taskOutput ('Samples.GravityGate-'+$taskMode)) $taskIdentityMode 'Samples.GravityGate'
            Confirm-P6 ($taskMode+'-live-save-reaches-clear-in-new-pid') ($taskLiveResume.status-ceq'passed'-and$taskLiveResume.processId-ne$taskUiReport.processId-and$taskLiveResume.finalCanonicalState-ceq$taskUiReport.finalCanonicalState) @{saved=($taskMode+'-game-ui/live-save.json');resumed=($taskMode+'-live-resume/report.json');scope='Paused save restored byte-for-byte, then the same common Resume action and all remaining live input produce identical full final State.'}
        }
        $null=Invoke-P6 'distribution-actual-native-ui' (Join-Path $taskOutput 'distribution/Samples.GravityGate.exe') @('--ui-probe','--output',(Join-Path $taskOutput 'distribution-ui'))
        $taskPackedUi=Confirm-P6Suite 'distribution-native-ui-accepted' 'distribution-ui/report.json'
        Confirm-P6Identity 'distribution-ui' $taskPackedUi 'distribution-actual-native-ui' (Join-Path $taskOutput 'distribution') 'NativeAOT' 'Samples.GravityGate'
        Confirm-P6Ui 'distribution-ui' 'distribution-ui' $taskPackedUi
        $taskGpuStatus='passed'
    }
    $taskPerformanceStatus=$(if(@($taskPerformanceGoals|Where-Object{$_.goalMet-ne$true}).Count-gt0){'unmet-or-unverified'}elseif(-not$Gpu){'GPU-unverified'}else{'passed-for-measured-fixtures'})
    Write-P6Json (Join-Path $taskOutput 'performance-goals.json') ([ordered]@{goals=@($taskPerformanceGoals.ToArray());gpuRequested=[bool]$Gpu;scope='Prepared extraction, fixed small-scene GPU device timestamps and whole Capture API wall-clock time excluding evidence file serialization/PNG/write. Whole-game CPU/UI/diagnostic/allocation budgets and mobile performance remain unverified.'})
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    $taskArtifacts=@(Get-ChildItem -LiteralPath $taskOutput -File -Recurse|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-P6Hash $_.FullName)}})
    Write-P6Json (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;suiteVersion='p6-windows-production-foundation-v1';status=$taskStatus;failure=$taskFailure;gpuRequested=[bool]$Gpu;gpuStatus=$taskGpuStatus;gameStatus=$taskGameStatus;performanceStatus=$taskPerformanceStatus;generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');commands=@($taskCommands.ToArray());checks=@($taskChecks.ToArray());artifacts=$taskArtifacts;scope='Windows x64 CoreCLR/NativeAOT P6 subset. W29-W64/G5/G6/all-platform G7, human usability, physical controller/touch, other Targets and cross-GPU tolerance remain unverified. Visual baseline candidate only.'})
    Pop-Location
}
if($taskStatus-cne'passed'){throw $taskFailure}
Write-Output ('P6 verification passed: '+$taskOutput)
