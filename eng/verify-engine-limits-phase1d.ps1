#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$LiveProducts,
    [Parameter(Mandatory)][string]$ProbeProducts,[Parameter(Mandatory)][string]$ShaderDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskRun=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskRun){throw '新しい確認出力先を指定してください。'}
$null=New-Item -ItemType Directory -Path $taskRun
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskLive=[IO.Path]::GetFullPath((Join-Path $LiveProducts 'Engine.GraphicsShowcase.Live.dll'),$taskRoot)
$taskProbe=[IO.Path]::GetFullPath((Join-Path $ProbeProducts 'Engine.Rendering.PipelineProbe.dll'),$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskSource=Join-Path $taskRun 'Module.cs';$taskOriginal=[IO.File]::ReadAllText((Join-Path $taskRoot 'eng/fixtures/EngineLimitsBudgetLiveModule.cs'))
[IO.File]::WriteAllText($taskSource,$taskOriginal)
@{type='EngineLimitsExample.BudgetModule';files=@('Module.cs')}|ConvertTo-Json|Set-Content (Join-Path $taskRun 'source.json')
$taskOutput=Join-Path $taskRun 'live'
$taskInfo=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
$taskInfo.Environment['ENGINE_SHOWCASE_RENDER_THREAD']='1'
$taskInfo.Environment['ENGINE_SHOWCASE_SKIP_COMPILER_WARMUP']='1'
foreach($arg in @($taskLive,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,'--output',$taskOutput,
    '--live-source',(Join-Path $taskRun 'source.json'),'--fixed-time','0','--save-pipeline','true','--save-size','16x16')){$taskInfo.ArgumentList.Add($arg)}
$taskProcess=[Diagnostics.Process]::Start($taskInfo)
$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
$taskChecks=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm([string]$Name,[bool]$Passed,$Detail=$null){$taskChecks.Add(@{name=$Name;passed=$Passed;detail=$Detail});if(-not $Passed){throw $Name}}
function Read-Live {
    $file=Join-Path $taskOutput 'live.json'
    if(Test-Path -LiteralPath $file){try{Get-Content -LiteralPath $file -Raw|ConvertFrom-Json}catch [IO.IOException]{return $null}}
}
function Wait-Live([scriptblock]$Predicate,[string]$Name){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while($watch.Elapsed.TotalSeconds-lt120){
        $r=Read-Live
        if($r.status-eq'failed'){throw $r.failure}
        if($r-and(& $Predicate $r)){return $r}
        if($taskProcess.HasExited){throw ('Live終了: '+$Name)}
        Start-Sleep -Milliseconds 100
    }
    throw ('Live待機期限: '+$Name)
}
function Capture {
    $before=Read-Live
    [IO.File]::WriteAllText((Join-Path $taskOutput 'capture.request'),'capture')
    $r=Wait-Live {param($x)$x.capturePath-cne$before.capturePath-and$x.frames-gt$before.frames} '撮影'
    (Get-FileHash -LiteralPath $r.capturePath).Hash
}
try{
    $initial=Wait-Live {param($r)$r.status-eq'running'-and$r.frames-ge8-and$r.captureRevision-eq1} '初期表示'
    Confirm '作者C#のDeviceBudgetで実Present' ($initial.reloads[0].applied-and$initial.reloads[0].historyCount-eq1)
    $first=Capture
    $edited=$taskOriginal.Replace('new(.2f,.5f,.8f,1)','new(.8f,.2f,.1f,1)')
    [IO.File]::WriteAllText($taskSource,$edited)
    $second=Wait-Live {param($r)$r.revision-eq2} '成功Reload'
    Confirm '同じprocessで成功Reload' ($second.producerPid-eq$initial.producerPid-and$second.consumerPid-eq$initial.consumerPid)
    $accepted=Capture
    Confirm '成功候補の実画素変化' ($first-cne$accepted)
    [IO.File]::WriteAllText($taskSource,$edited.Replace('2L*1024*1024*1024','1L'))
    $denied=Wait-Live {param($r)$r.reloads.Count-ge3-and$r.reloads[-1].failure-match'DEVICE_BUDGET'} 'native予算拒否'
    Confirm 'native拒否で旧revision保持' ($denied.revision-eq2-and-not$denied.reloads[-1].applied) $denied.reloads[-1].failure
    Confirm 'native拒否で旧画素保持' ((Capture)-ceq$accepted)
    $taskNativeText=[IO.File]::ReadAllText((Join-Path $taskOutput 'component-inspector.txt'))
    Confirm 'I診断の必要量と予算' ($taskNativeText.Contains('必要量=')-and$taskNativeText.Contains('予算=1 byte'))
    Copy-Item (Join-Path $taskOutput 'component-inspector.txt') (Join-Path $taskRun 'native-rejection-inspector.txt')
    Copy-Item (Join-Path $taskOutput 'component-inspection.json') (Join-Path $taskRun 'native-rejection-inspection.json')
    [IO.File]::WriteAllText($taskSource,$edited.Replace('8L*1024*1024','80L'))
    $inputDenied=Wait-Live {param($r)$r.reloads.Count-ge4-and$r.reloads[-1].failure-match'DEVICE_BUDGET_INPUT'} '入力予算拒否'
    Confirm '入力拒否で旧revisionと画素保持' ($inputDenied.revision-eq2-and(Capture)-ceq$accepted) $inputDenied.reloads[-1].failure
    Copy-Item (Join-Path $taskOutput 'component-inspector.txt') (Join-Path $taskRun 'input-rejection-inspector.txt')
    [IO.File]::WriteAllText($taskSource,$taskOriginal)
    $recovered=Wait-Live {param($r)$r.revision-eq3} '拒否後の回復'
    Confirm '拒否後の成功候補' ((Capture)-ceq$first)
    [IO.File]::WriteAllText((Join-Path $taskOutput 'close.request'),'close')
    if(-not$taskProcess.WaitForExit(30000)){throw 'Live終了期限'}
    $final=Read-Live
    Confirm '終了時の全回収' ($taskProcess.ExitCode-eq0-and-not$final.cleanupFailure-and$final.consumerTeardown.live-eq0-and$final.consumerTeardown.allocationBytes-eq0-and
        @($final.producerTeardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0-and
        @($final.reloadGpuPreparations|ForEach-Object{$_.teardowns}|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0-and$final.liveRetiredContexts-eq0)
    Confirm 'Historyの成功frame' ($final.finalHistoryFrames[0]-gt0)
    $archive=$final.reloads|Where-Object{$_.revision-eq3-and$_.applied}|Select-Object -Last 1 -ExpandProperty ownedPipelinePath
    $restore=Join-Path $taskRun 'restore'
    & $taskDotnet $taskProbe engine-limits-phase1d-restore $archive 8388608 $restore blue > (Join-Path $taskRun 'restore.log') 2>&1
    Confirm '別processでDPV7復元' ($LASTEXITCODE-eq0) $archive
    $restored=Get-Content (Join-Path $restore 'report.json') -Raw|ConvertFrom-Json
    Confirm '復元したGPU資源の全回収' ($restored.status-eq'passed'-and@($restored.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0)
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    if(-not$taskProcess.HasExited){[IO.File]::WriteAllText((Join-Path $taskOutput 'close.request'),'close');if(-not$taskProcess.WaitForExit(10000)){$taskProcess.Kill($true);$taskProcess.WaitForExit()}}
    [IO.File]::WriteAllText((Join-Path $taskRun 'stdout.log'),$taskOut.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskRun 'stderr.log'),$taskErr.GetAwaiter().GetResult())
    $taskProcess.Dispose()
}
@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;checks=$taskChecks.ToArray();scope='明示予算のLive表示・Reload・拒否時保持・DPV7別process復元・全回収。画質・全frame60FPSは対象外。'}|ConvertTo-Json -Depth 12|Set-Content (Join-Path $taskRun 'report.json')
if($taskFailure){throw $taskFailure}
Write-Host ('第1段階D Live確認完了: '+$taskRun)
