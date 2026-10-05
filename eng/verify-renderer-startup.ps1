#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$CompareUncached)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskRun=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $taskRun) { throw 'Choose a new verification directory.' }
$null=New-Item -ItemType Directory -Path $taskRun
$taskCache=Join-Path $taskRun 'driver-cache'
$taskCases=[Collections.Generic.List[object]]::new()
$taskHash=$null
try {
    $taskModes=if($CompareUncached) {@('uncached','cold','warm','corrupt','repaired')} else {@('cold','warm','corrupt','repaired')}
    foreach($taskMode in $taskModes) {
        if($taskMode -ceq 'corrupt') {
            $taskCacheFile=@(Get-ChildItem -LiteralPath $taskCache -Filter '*.vpc' -File)
            if($taskCacheFile.Count -ne 1) { throw 'Expected one generated driver cache.' }
            $taskBytes=[IO.File]::ReadAllBytes($taskCacheFile[0].FullName); $taskBytes[-1]=$taskBytes[-1] -bxor 1
            [IO.File]::WriteAllBytes($taskCacheFile[0].FullName,$taskBytes)
        }
        $taskSelectedCache=if($taskMode -ceq 'uncached') {'off'} else {$taskCache}
        $taskOutput=Join-Path $taskRun $taskMode
        $taskInfo=[Diagnostics.ProcessStartInfo]::new('pwsh')
        $taskInfo.WorkingDirectory=$taskRoot; $taskInfo.UseShellExecute=$false; $taskInfo.CreateNoWindow=$true
        $taskInfo.RedirectStandardOutput=$true; $taskInfo.RedirectStandardError=$true
        foreach($taskArgument in @('-NoProfile','-File',(Join-Path $PSScriptRoot 'engine.ps1'),'render','showcase','--output',$taskOutput,'--frames','8','--fixed-time','0','--pipeline-cache',$taskSelectedCache)) { $taskInfo.ArgumentList.Add($taskArgument) }
        $taskWatch=[Diagnostics.Stopwatch]::StartNew(); $taskProcess=[Diagnostics.Process]::Start($taskInfo)
        try {
            $taskOut=$taskProcess.StandardOutput.ReadToEndAsync(); $taskError=$taskProcess.StandardError.ReadToEndAsync()
            $taskProcess.WaitForExit()
            [IO.File]::WriteAllText((Join-Path $taskRun ($taskMode+'.stdout.log')),$taskOut.GetAwaiter().GetResult())
            [IO.File]::WriteAllText((Join-Path $taskRun ($taskMode+'.stderr.log')),$taskError.GetAwaiter().GetResult())
            if($taskProcess.ExitCode -ne 0) { throw ('Renderer startup failed: '+$taskMode) }
        } finally { $taskProcess.Dispose() }
        $taskReport=Get-Content -LiteralPath (Join-Path $taskOutput 'scene.json') -Raw | ConvertFrom-Json
        $taskDriver=$taskReport.driverPipelineCache
        if($taskReport.status -cne 'closed' -or $taskReport.frames -ne 8 -or $taskReport.producerTeardown.live -ne 0 -or $taskReport.consumerTeardown.live -ne 0 -or $taskReport.producerTeardown.allocationBytes -ne 0 -or $taskReport.consumerTeardown.allocationBytes -ne 0 -or $taskReport.present.imageReadbackBytes -ne 0 -or $taskReport.present.cpuImageTransferBytes -ne 0 -or $taskReport.sharingTeardown.exportHandlesOpened -ne $taskReport.sharingTeardown.exportHandlesClosed -or $taskReport.consumerTeardown.ntHandlesOpened -ne $taskReport.consumerTeardown.ntHandlesClosed -or $taskReport.sharingTeardown.processHandlesOpened -ne $taskReport.sharingTeardown.processHandlesClosed) { throw ('Present or teardown failed: '+$taskMode) }
        if($taskMode -ceq 'uncached' -and $taskDriver.enabled) { throw 'Cache-off did not retain the uncached path.' }
        if($taskMode -ceq 'cold' -and (-not $taskDriver.enabled -or $taskDriver.loadedBytes -ne 0 -or $taskDriver.savedBytes -lt 32 -or $taskDriver.rejected -or $taskDriver.diagnostic)) { throw 'Fresh driver cache was not published.' }
        if($taskMode -cin @('warm','repaired') -and (-not $taskDriver.enabled -or $taskDriver.loadedBytes -lt 32 -or $taskDriver.rejected -or $taskDriver.diagnostic -or $taskReport.compilerStarts -ne 0)) { throw 'Validated driver cache did not load on restart.' }
        if($taskMode -ceq 'corrupt' -and (-not $taskDriver.rejected -or $taskDriver.loadedBytes -ne 0 -or $taskDriver.savedBytes -lt 32 -or $taskDriver.diagnostic -cne 'DRIVER_CACHE_DATA')) { throw 'Corrupt cache was not rejected and repaired.' }
        $taskImageHash=(Get-FileHash -LiteralPath (Join-Path $taskOutput 'consumer/aureole-8.png')).Hash
        if($taskHash -and $taskHash -cne $taskImageHash) { throw 'GPU pixels changed across cache conditions.' }
        $taskHash=$taskImageHash
        $taskCases.Add([pscustomobject]@{mode=$taskMode;wallMs=$taskWatch.Elapsed.TotalMilliseconds;startup=$taskReport.startupMilliseconds;cache=$taskDriver;producer=$taskReport.producerTeardown;consumer=$taskReport.consumerTeardown})
    }
    [pscustomobject]@{status='passed';cases=$taskCases;imageSha256=$taskHash;producerExtent=@(1920,1080);presentExtent=@($taskReport.present.width,$taskReport.present.height)} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $taskRun 'report.json') -Encoding utf8
} catch {
    [pscustomobject]@{status='failed';failure=$_.Exception.Message;cases=$taskCases} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $taskRun 'report.json') -Encoding utf8
    throw
}
