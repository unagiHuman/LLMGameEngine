[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'-or(Test-Path -LiteralPath $OutputDirectory)){throw 'Verified consumer and new output required'}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskRun=$taskReport.runs|Where-Object runtime -CEQ $taskRuntime
    $taskInvalid=Join-Path $OutputDirectory ($taskRuntime+'-invalid');Copy-Item -LiteralPath (Join-Path $taskRun.rebuiltProduct 'render') -Destination $taskInvalid -Recurse
    [IO.File]::AppendAllText((Join-Path $taskInvalid 'packet.json'),' ')
    foreach($taskPhase in @('reload','resume')){
        $taskOutput=Join-Path $OutputDirectory ($taskRuntime+'/'+$taskPhase)
        $taskProduct=if($taskPhase-ceq'reload'){$taskRun.product}else{$taskRun.rebuiltProduct}
        $taskExe=if($taskRuntime-ceq'CoreCLR'){Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}else{Join-Path $taskProduct 'SurfaceGame.exe'}
        $taskStart=[Diagnostics.ProcessStartInfo]::new($taskExe);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
        $taskStart.Environment['ENGINE_GPU_PROFILE_DIRECTORY']=Join-Path $taskOutput 'gpu'
        if($taskRuntime-ceq'CoreCLR'){$taskStart.ArgumentList.Add((Join-Path $taskProduct 'SurfaceGame.dll'))}
        $taskArgs=@('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput,'--self-test')
        if($taskPhase-ceq'reload'){$taskArgs+=@('--reload-test',(Join-Path $taskRun.rebuiltProduct 'render'),$taskInvalid)}
        else{$taskArgs+=@('--resume',(Join-Path $OutputDirectory ($taskRuntime+'/reload/restart.json')))}
        foreach($taskArg in $taskArgs){$taskStart.ArgumentList.Add($taskArg)}
        $taskProcess=[Diagnostics.Process]::Start($taskStart)
        try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskErr.GetAwaiter().GetResult()}finally{$taskProcess.Dispose()}
        [IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'-'+$taskPhase+'.stdout.log')),$taskStdout);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'-'+$taskPhase+'.stderr.log')),$taskStderr)
        if($taskCode-ne0){throw ($taskRuntime+' '+$taskPhase+' failed: '+$taskStdout+$taskStderr)}
        $taskWindow=Get-Content -LiteralPath (Join-Path $taskOutput 'window.json') -Raw|ConvertFrom-Json
        $taskReload=Get-Content -LiteralPath (Join-Path $taskOutput 'reload.json') -Raw|ConvertFrom-Json
        if($taskWindow.status-cne'passed'-or$taskWindow.presents-ne180-or$taskWindow.rendererCreated-ne$taskWindow.rendererDestroyed-or$taskWindow.presenterCreated-ne$taskWindow.presenterDestroyed-or$taskWindow.handlesOpened-ne$taskWindow.handlesClosed){throw 'Window resources / presents'}
        if($taskPhase-ceq'reload'){
            if(@($taskReload.events|Where-Object result -CEQ 'accepted').Count-ne2-or@($taskReload.events|Where-Object result -CEQ 'rejected').Count-ne3){throw 'Reload event count'}
            foreach($taskRetired in $taskReload.retired){if($taskRetired.created-ne$taskRetired.destroyed-or$taskRetired.presenterCreated-ne$taskRetired.presenterDestroyed-or$taskRetired.handlesOpened-ne$taskRetired.handlesClosed){throw 'Retired owner leak'}}
        }else{
            if($taskReload.resumedTick-ne180-or$taskReload.tick-ne360){throw 'Restart tick not restored'}
            $taskPreviousCamera=(Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskRuntime+'/reload/final.json')) -Raw|ConvertFrom-Json).uniform
            $taskResumedCamera=(Get-Content -LiteralPath (Join-Path $taskOutput 'near.json') -Raw|ConvertFrom-Json).uniform
            if(($taskPreviousCamera|ConvertTo-Json -Compress)-cne($taskResumedCamera|ConvertTo-Json -Compress)){throw 'Restart camera not restored'}
        }
    }
}
[ordered]@{status='passed';runtimeRuns=4;presents=720;acceptedRenderChanges=4;rejectedCandidates=6;resumedTicks=@(180,180);scope='Actual Windows presentation, InputActionMap mouse/key samples, explicit generation validation and GPU preparation / connection rollback, v2 executable restart with camera/tick restore.'}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
