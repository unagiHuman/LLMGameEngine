#Requires -Version 7.5
param(
    [switch]$Reach,
    [ValidateSet('Blade','Carry','Drop')][string]$Until='Carry',
    [string]$Product,
    [string]$Simulator="$HOME/UnityProj/LLMGameEngine/artifacts/worktrees/dynamic-streams/src/Engine.Quest.Simulator"
)
$ErrorActionPreference='Stop'
$base=Join-Path $PSScriptRoot 'Wild-72'
if(!$Product){$Product=(Get-Content "$base/wild-product.txt" -Raw).Trim()}
$id=[guid]::NewGuid().ToString('N').Substring(0,8)
$stage="$base/joint-$id"
$flags=@()
if($Reach){$flags+='--reach'}
if($Until -eq 'Blade'){$flags+='--hold'}
if($Until -eq 'Drop'){$flags+='--drop'}
& node "$PSScriptRoot/stage-joint.mjs" $Product $stage @flags
if($LASTEXITCODE){throw 'Replay staging failed'}
$old=@{}
foreach($key in 'DOTNET_TieredCompilation','ENGINE_XR_SCALE','ENGINE_XR_MULTIVIEW','ENGINE_XR_SHADER_INPUT','GPU_PRIORITY'){
    $old[$key]=[Environment]::GetEnvironmentVariable($key)
}
try{
    $env:DOTNET_TieredCompilation='0'
    $env:ENGINE_XR_SCALE='100'
    $env:ENGINE_XR_MULTIVIEW='1'
    $env:GPU_PRIORITY='high'
    $env:ENGINE_XR_SHADER_INPUT=if(Test-Path "$base/Quest3-joint/shaders.pkg"){"$base/Quest3-joint/shaders.pkg"}else{$null}
    $frames=if($Until -eq 'Blade'){480}else{760}
    & node "$Simulator/run.cjs" $stage $frames live *> "$stage.log"
    $result=Get-Content "$stage.log" -First 1
    Write-Output $result
    if($LASTEXITCODE){throw "Simulator failed. See $stage.log"}
    $session=Get-Content "$result/session.json" -Raw|ConvertFrom-Json
    $s=$session.xr[0].workshop
    $phases=($s.jointStages|ForEach-Object {$_[0]}) -join ','
    $session.cadence[0].steady
    if($s.eyes -ne 2*$frames){throw 'Incomplete stereo frames'}
    if($Until -eq 'Blade'){
        if($phases -ne '0,1,2' -or $s.separated){throw 'Cut before the blade crossed the joint'}
        return
    }
    if($phases -notmatch '^0,1,2(,3(,4,5)?)?,6(,0)?$' -or $s.separated[0] -ne 1 -or
       $s.separated[1] -ne 1 -or $s.separated[2] -lt 0 -or $s.separated[3] -lt 0 -or
       $s.separated[2] -eq $s.separated[3]){throw "Separation failed ($phases)"}
    if($s.cutToHandMs -le 0 -or $s.cutToHandFrames -lt 1){throw 'Missing controller timing'}
    Write-Output "Blade to grip $($s.cutToHandMs) ms ($($s.cutToHandFrames) frames), phases $phases"
    $sum=0
    foreach($i in 0..2){$sum+=[Math]::Pow($s.afterCarry[$i]-$s.beforeCarry[$i],2)}
    $distance=[Math]::Sqrt($sum)
    Write-Output "leg $($s.separated[2]) body $($s.separated[3]) moved $distance m, held $($s.carry)"
    if($distance -lt .15 -or $s.carry -ne [int]($Until -eq 'Carry')){throw 'Unexpected leg motion or grip state'}
}finally{
    foreach($key in $old.Keys){[Environment]::SetEnvironmentVariable($key,$old[$key])}
}
