#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Gameplay.PhysicsProbe/Engine.Gameplay.PhysicsProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskTrace=$null;$taskCheckpoint=$null;$taskExpected=$null
function Invoke-Physics([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
}
try{
    # The sandbox cannot reach NuGet's audit endpoint. Package versions/hashes remain locked.
    Invoke-Physics 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode','-p:NuGetAudit=false')
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-Physics ('build-'+$taskMode) $taskDotnet @($(if($taskMode-ceq'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskProduct 'Engine.Gameplay.PhysicsProbe.exe'})
        $taskPrefix=@();if($taskMode-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskProduct 'Engine.Gameplay.PhysicsProbe.dll'))}
        $taskRun=Join-Path $taskOutput $taskMode
        Invoke-Physics ('run-'+$taskMode) $taskHost ($taskPrefix+@('--output',$taskRun))
        $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId){throw 'Physics probe report rejected.'}
        $taskTraceHash=(Get-FileHash -LiteralPath (Join-Path $taskRun 'trace.tsv')).Hash.ToLowerInvariant()
        if($null-ne$taskTrace-and$taskTrace-cne$taskTraceHash){throw 'CoreCLR/NativeAOT per-Tick raw Snapshot hash traces differ.'};$taskTrace=$taskTraceHash
        if($null-eq$taskCheckpoint){$taskCheckpoint=Join-Path $taskRun 'checkpoint.bin';$taskExpected=Join-Path $taskRun 'restart-expected.bin'}
        $taskRestart=Join-Path $taskOutput ('restart-'+$taskMode)
        Invoke-Physics ('restart-'+$taskMode) $taskHost ($taskPrefix+@('--output',$taskRestart,'--restore',$taskCheckpoint))
        $taskRestartReport=Get-Content -LiteralPath (Join-Path $taskRestart 'report.json') -Raw|ConvertFrom-Json
        if($taskRestartReport.status-cne'passed'-or$taskRestartReport.traceTicks-ne128-or$taskRestartReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or$taskRestartReport.processId-eq$taskReport.processId){throw 'Separate-process restart report rejected.'}
        if((Get-FileHash -LiteralPath (Join-Path $taskRestart 'final.bin')).Hash-cne(Get-FileHash -LiteralPath $taskExpected).Hash){throw 'Complete separate-process Snapshot restoration differs.'}
        $taskRestartExpected=@(Get-Content -LiteralPath (Join-Path $taskRun 'trace.tsv')|Where-Object{$_.StartsWith("restart`t",[StringComparison]::Ordinal)}) -join "`n"
        $taskRestartActual=@(Get-Content -LiteralPath (Join-Path $taskRestart 'trace.tsv')) -join "`n"
        if($taskRestartExpected-cne$taskRestartActual){throw 'Separate-process per-Tick continuation differs.'}
        $taskBuildFiles=@(Get-ChildItem -LiteralPath $taskProduct -File|ForEach-Object{[ordered]@{name=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;ticks=$taskReport.traceTicks;traceSha256=$taskTraceHash;report=[IO.Path]::GetRelativePath($taskOutput,$taskReportPath);reportSha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant();restartProcessId=$taskRestartReport.processId;buildFiles=$taskBuildFiles})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;contract='multi-sphere-static-aabb-q32.32-v1';target='Windows x64';gpu='not used';nugetAudit='offline/unverified';commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Bounded translation-only multi-sphere/axis-aligned static box/floor physics. No angular rigid body, Joint, CCD, game Console integration, ARM64, fresh clone, hosted CI or formal G5 acceptance.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Physics foundation verification passed: '+$taskOutput)
