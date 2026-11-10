#Requires -Version 7
[CmdletBinding()]
param([Parameter(Mandatory)][switch]$RunWhenIdle)
$ErrorActionPreference='Stop'
if(-not$RunWhenIdle){throw 'Run only after the stage I2 instruction, when other work is idle.'}
$root='C:/Users/tiger/UnityProj/LLMGameEngine'
$base=Join-Path $root 'artifacts/engine-frame-overlap'
$stage1=Join-Path $base 'stage1';$stage2=Join-Path $base 'stage2';$integrated=Join-Path $root 'artifacts/engine-speed-parts-integration/I1'
$runtime=Join-Path $root 'artifacts/tidal-cove-runtime/20261107-015646-ac8107c'
$out=Join-Path $root ('artifacts/engine-speed-parts-integration/I2/run-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6))
$lock=Join-Path $root 'artifacts/breaker-swash-r4/gpu.lock'
$oldB=Join-Path $stage1 'b-product/CoastalShallows.exe';$newB=Join-Path $integrated 'b-overlap-product-aot/CoastalShallows.exe'
$oldPackage=Join-Path $stage1 'b-product/render/coast.dpv';$newPackage=Join-Path $integrated 'b-overlap-product-aot/render/coast.dpv'
$oldLive=Join-Path $runtime 'runtime/Engine.GraphicsShowcase.Live.dll';$newLive=Join-Path $integrated 'live/Engine.GraphicsShowcase.Live.dll'
$helperTemplate=Join-Path $stage1 'capture-c-realtime.ps1';$playTemplate=Join-Path $stage1 'c-gpu1/realtime/realtime-view01.ps1'
$sourceHashes=Join-Path $stage1 'source-hashes.json';$sourceRoot=Join-Path $stage1 'source'
$summarizer=Join-Path $root 'artifacts/threejs-comparison/summarize-engine-profile.cjs'
foreach($file in @($oldB,$newB,$oldPackage,$newPackage,$oldLive,$newLive,$helperTemplate,$playTemplate,$sourceHashes,$summarizer)) {if(-not(Test-Path -LiteralPath $file -PathType Leaf)){throw ('Missing fixed I2 input: '+$file)}}
if((Get-FileHash $oldPackage).Hash-cne(Get-FileHash $newPackage).Hash){throw 'B render packages differ; do not mix inputs.'}
$sourceReference=@(Get-Content $sourceHashes -Raw|ConvertFrom-Json)
function Assert-CSource {foreach($entry in $sourceReference){$p=Join-Path $sourceRoot $entry.file;if(-not(Test-Path -LiteralPath $p -PathType Leaf)-or(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant()-cne$entry.sha256){throw ('C source snapshot changed: '+$entry.file)}}}
Assert-CSource
if(-not(Get-Command node -ErrorAction SilentlyContinue)){throw 'Node is required for the existing timing summarizer.'}
if(Test-Path $out){throw 'Output already exists.'};[IO.Directory]::CreateDirectory($out)|Out-Null
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $stage2 'dotnet-home';$env:NUGET_PACKAGES=Join-Path $stage2 'packages'
$env:GIT_CONFIG_COUNT='1';$env:GIT_CONFIG_KEY_0='safe.directory';$env:GIT_CONFIG_VALUE_0='*'
$env:ENGINE_RENDER_GPU_PROFILE='0'
Remove-Item Env:ENGINE_GPU_PROFILE_DIRECTORY,Env:ENGINE_GPU2_TIMING_DIRECTORY -ErrorAction SilentlyContinue
$manifest=[ordered]@{scope='Stage I2, run only while other work is idle. Profile disabled; B uses fixed-step animation and 30 seconds wall-clock stats. C uses the stage1 realtime method. GPU1 has no lightweight GPU2 query; original B SDK has no GPU2 opt-in.';startUtc=[DateTime]::UtcNow.ToString('o');oldB=$oldB;oldBSha256=(Get-FileHash $oldB).Hash;newB=$newB;newBSha256=(Get-FileHash $newB).Hash;bPackageSha256=(Get-FileHash $oldPackage).Hash;cSourceHashManifest=(Get-FileHash $sourceHashes).Hash;cSourceFiles=$sourceReference.Count;oldLive=$oldLive;oldLiveSha256=(Get-FileHash $oldLive).Hash;newLive=$newLive;newLiveSha256=(Get-FileHash $newLive).Hash;cases=@()}
function Save-Manifest { $manifest|ConvertTo-Json -Depth 12|Set-Content (Join-Path $out 'manifest.json') -Encoding utf8 }
function Save-Preflight([string]$directory,[string]$id){
    $start=@{}; Get-Process | ForEach-Object {if($null-ne$_.CPU){$start[$_.Id]=$_.CPU}}
    $timer=[Diagnostics.Stopwatch]::StartNew();$cpu=(Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 2 | Select-Object -Last 1 -ExpandProperty CounterSamples | Select-Object -ExpandProperty CookedValue);$now=Get-Process;$timer.Stop();$elapsed=$timer.Elapsed.TotalSeconds
    $logical=[Environment]::ProcessorCount
    $top=@($now | Where-Object {$null-ne$_.CPU -and $start.ContainsKey($_.Id)} | ForEach-Object {
        [pscustomobject]@{id=$_.Id;name=$_.ProcessName;cpuPercent=[Math]::Round(100*($_.CPU-$start[$_.Id])/$logical/$elapsed,2);workingSetMiB=[Math]::Round($_.WorkingSet64/1MB,1)}
    } | Sort-Object cpuPercent -Descending | Select-Object -First 12)
    [ordered]@{id=$id;utc=[DateTime]::UtcNow.ToString('o');totalCpuPercent=[Math]::Round($cpu,2);gpuLockExists=(Test-Path -LiteralPath $lock);topProcesses=$top;sampleSeconds=$elapsed} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $directory 'preflight.json') -Encoding utf8
}
function Run-B([string]$revision,[int]$capacity,[int]$view){
    $id="b-$revision-gpu$capacity-view$view";$dir=Join-Path $out $id;[IO.Directory]::CreateDirectory($dir)|Out-Null
    if($revision-eq'old'-and$capacity-eq2){return [ordered]@{id=$id;status='unsupported';reason='Original ac8107c SDK has no local-window GPU2 opt-in; GPU2 is not silently measured as GPU1.'}}
    Save-Preflight $dir $id
    $exe=if($revision-eq'old'){$oldB}else{$newB}
    if($revision-eq'new'-and$capacity-eq2){$env:ENGINE_GPU2_TIMING_DIRECTORY=Join-Path $dir 'timing'}else{Remove-Item Env:ENGINE_GPU2_TIMING_DIRECTORY -ErrorAction SilentlyContinue}
    while($true){try{$h=[IO.File]::Open($lock,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read);break}catch [IO.IOException]{Write-Host "$(Get-Date -Format o) $id waits for GPU lock";Start-Sleep -Seconds 30}}
    try{
        $bytes=[Text.Encoding]::UTF8.GetBytes("speed-parts I2 $id PID=$PID UTC=$([DateTime]::UtcNow.ToString('o'))`n");$h.Write($bytes,0,$bytes.Length);$h.Flush()
        $start=[Diagnostics.ProcessStartInfo]::new($exe);$start.WorkingDirectory=Split-Path $exe -Parent;$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
        foreach($arg in @('--view',"$view",'--width','1920','--height','1080','--stats','--stats-seconds','30')){$start.ArgumentList.Add($arg)}
        if($capacity-eq2){$start.ArgumentList.Add('--gpu2')}
        $p=[Diagnostics.Process]::new();$p.StartInfo=$start;[void]$p.Start();$stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync()
        $deadline=[Diagnostics.Stopwatch]::StartNew()
        while(-not$p.WaitForExit(30000)-and$deadline.Elapsed.TotalSeconds-lt300){Write-Host "$id is still running"}
        $timedOut=-not$p.HasExited;if($timedOut){$p.Kill($true);[void]$p.WaitForExit(10000)}
        [IO.File]::WriteAllText((Join-Path $dir 'stdout.log'),$stdout.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $dir 'stderr.log'),$stderr.GetAwaiter().GetResult())
        $result=[ordered]@{id=$id;exitCode=$p.ExitCode;timedOut=$timedOut;status=if($p.ExitCode-eq0-and-not$timedOut){'completed'}else{'failed'};stats=(Get-Content (Join-Path $dir 'stdout.log')|Where-Object{$_ -like 'stats:*'})};$p.Dispose()
    }finally{$h.Dispose();Remove-Item -LiteralPath $lock}
    return $result
}
function Run-C([string]$revision,[int]$capacity,[int]$view){
    $id="c-$revision-gpu$capacity-view$view";$dir=Join-Path $out $id;[IO.Directory]::CreateDirectory($dir)|Out-Null
    Save-Preflight $dir $id
    $play=[IO.File]::ReadAllText($playTemplate)
    $oldCapacity="ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT='1'";$newCapacity="ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT='$capacity'"
    if(-not$play.Contains($oldCapacity)){throw 'Unexpected stage1 play capacity fixture.'};$play=$play.Replace($oldCapacity,$newCapacity)
    $oldProducts='$products=Join-Path $base ''runtime''';$products=if($revision-eq'old'){Split-Path $oldLive -Parent}else{Split-Path $newLive -Parent}
    if(-not$play.Contains($oldProducts)){throw 'Unexpected stage1 product fixture.'};$play=$play.Replace($oldProducts,('$products='''+$products.Replace("'","''")+''''))
    $cache=Join-Path $out ("cache-$revision-gpu$capacity");[IO.Directory]::CreateDirectory($cache)|Out-Null
    $play=$play.Replace('C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-frame-overlap/stage1/cache-c/cook-cache',((Join-Path $cache 'cook-cache').Replace('\','/'))).Replace('C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-frame-overlap/stage1/cache-c/pipeline-cache',((Join-Path $cache 'pipeline-cache').Replace('\','/')))
    $playPath=Join-Path $dir 'play-source.ps1';[IO.File]::WriteAllText($playPath,$play,[Text.UTF8Encoding]::new($false))
    $helper=[IO.File]::ReadAllText($helperTemplate);$oldRead='$play=[IO.File]::ReadAllText((Join-Path $rt ''play.ps1''))'
    if(-not$helper.Contains($oldRead)){throw 'Unexpected stage1 capture helper.'};$helper=$helper.Replace($oldRead,('$play=[IO.File]::ReadAllText('''+$playPath.Replace("'","''")+''')'))
    $query='$gpu=& nvidia-smi --query-gpu=pstate,clocks.gr,clocks.mem,temperature.gpu,power.draw,utilization.gpu,memory.used --format=csv,noheader,nounits'
    if(-not$helper.Contains($query)){throw 'Unexpected stage1 GPU telemetry fixture.'};$helper=$helper.Replace($query,'$gpu=''not-sampled''')
    $helperPath=Join-Path $dir 'capture.ps1';[IO.File]::WriteAllText($helperPath,$helper,[Text.UTF8Encoding]::new($false))
    $env:STAGE1_GPU_FRAMES="$capacity"
    if($revision-eq'new'-and$capacity-eq2){$env:ENGINE_GPU2_TIMING_DIRECTORY=Join-Path $dir 'timing'}else{Remove-Item Env:ENGINE_GPU2_TIMING_DIRECTORY -ErrorAction SilentlyContinue}
    & pwsh -NoProfile -File $helperPath -View $view -Output (Join-Path $dir ('view{0:D2}' -f $view)) *> (Join-Path $dir 'driver.log')
    return [ordered]@{id=$id;exitCode=$LASTEXITCODE;status=if($LASTEXITCODE-eq0){'completed'}else{'failed'};live=(Join-Path $dir ('view{0:D2}/live.json' -f $view));meta=(Join-Path $dir ('realtime-view{0:D2}-meta.json' -f $view))}
}
try{
    Save-Manifest
    foreach($view in 1,7){foreach($revision in 'old','new'){foreach($capacity in 1,2){$manifest.cases+=@(Run-B $revision $capacity $view);Save-Manifest}}}
    foreach($view in 1,7){foreach($revision in 'old','new'){foreach($capacity in 1,2){$manifest.cases+=@(Run-C $revision $capacity $view);Save-Manifest}}}
    Assert-CSource
    foreach($file in Get-ChildItem -LiteralPath $out -Filter 'producer-gpu2-*.ndjson' -Recurse -File){
        & node $summarizer $file.FullName 150 15 > (Join-Path $file.DirectoryName 'timing-summary.json')
        if($LASTEXITCODE-ne0){throw ('Timing summary failed: '+$file.FullName)}
    }
    $timing=@(foreach($case in $manifest.cases|Where-Object{$_.status-eq'completed'-and$_.id-match '^(b|c)-new-gpu2-'}){
        $directory=Join-Path $out ($case.id+'/timing')
        $files=@(Get-ChildItem -LiteralPath $directory -Filter 'producer-gpu2-*.ndjson' -File -ErrorAction SilentlyContinue)
        $records=@(foreach($file in $files){Get-Content -LiteralPath $file.FullName|Where-Object{$_}|ForEach-Object{$_|ConvertFrom-Json}})
        [ordered]@{id=$case.id;files=$files.Count;records=$records.Count;availableGpu=@($records|Where-Object{$null-ne$_.gpuStageMilliseconds}).Count;calibrated=@($records|Where-Object{$null-ne$_.calibrationGpu-and$null-ne$_.calibrationQpc}).Count}
    })
    $timing|ConvertTo-Json -Depth 6|Set-Content (Join-Path $out 'timing-availability.json') -Encoding utf8
    $manifest.endUtc=[DateTime]::UtcNow.ToString('o');Save-Manifest
    & node (Join-Path $PSScriptRoot 'summarize-frame-overlap.cjs') $out
    if($LASTEXITCODE-ne0){throw 'Frame comparison summary failed; original run retained.'}
    if(@($timing|Where-Object{$_.records-eq0}).Count){throw 'A completed GPU2 case has no lightweight timestamp records; originals retained.'}
    if(@($manifest.cases|Where-Object{$_.status-eq'failed'}).Count){throw 'At least one measurement failed; original cases and summary retained.'}
    Write-Output $out
}finally{Remove-Item Env:ENGINE_GPU2_TIMING_DIRECTORY -ErrorAction SilentlyContinue}
