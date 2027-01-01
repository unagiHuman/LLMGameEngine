#Requires -Version 7.5
param(
    [switch]$Reach, [switch]$Far, [switch]$Immediate,
    [ValidateSet('Blade','Carry','Drop','Early','Grill')][string]$Until='Carry',
    [ValidateRange(0,8)][int]$Advance=0,
    [string]$Product,
    [string]$Simulator="$HOME/UnityProj/LLMGameEngine/artifacts/worktrees/dynamic-streams/src/Engine.Quest.Simulator"
)
$ErrorActionPreference='Stop'
$base=Join-Path $PSScriptRoot 'Wild-72'
if(!$Product){$Product=(Get-Content "$base/wild-product.txt" -Raw).Trim()}
$id=[guid]::NewGuid().ToString('N').Substring(0,8)
$stage="$base/joint-$id"
if($Until -eq 'Blade' -and $Advance){throw 'Advance requires a full sweep'}
$flags=@("--advance=$Advance")
if($Immediate){$flags+='--immediate'}
if($Far){$flags+='--far'}
if($Reach){$flags+='--reach'}
if($Until -eq 'Blade'){$flags+='--hold'}
if($Until -eq 'Drop'){$flags+='--drop'}
if($Until -eq 'Early'){$flags+='--early'}
if($Until -eq 'Grill'){$flags+='--drop';$flags+='--grill'}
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
    if($Far){$frames+=330}
    if($Until -eq 'Grill'){$frames+=850}
    & node "$Simulator/run.cjs" $stage $frames live *> "$stage.log"
    $result=Get-Content "$stage.log" -First 1
    Write-Output $result
    if($LASTEXITCODE){throw "Simulator failed. See $stage.log"}
    $session=Get-Content "$result/session.json" -Raw|ConvertFrom-Json
    $s=$session.xr[0].workshop
    $phases=($s.jointStages|ForEach-Object {$_[0]}) -join ','
    $session.cadence[0].steady
    if($s.eyes -ne 2*$frames){throw 'Incomplete stereo frames'}
    if($Immediate){
        Write-Output "Load $($s.hipLoadMs) ms, ready $($s.readyGrains) grains, grip $($s.grabMs) ms, max joint work $($s.maxJointWorkMs) ms"
        if($null -ne $s.jointCollections){
            Write-Output "Managed allocation $($s.jointAllocatedKiB) KiB, GC count $($s.jointCollections), gen 2 $($s.jointFullGC), peak at frame +$($s.peakRelativeFrame)"
        }
        if($s.gripEyes -ne 2 -or $s.missingPullEyes){throw 'Missing stereo response while pulling'}
        if(!$s.readyGrains -or $s.firstPrepared -ne $s.readyFrame){throw 'First peeled frame missing split'}
        if($s.pressFrame -ne $s.readyFrame+1 -or !$s.grabFrame -or $s.grabFrame-$s.pressFrame -gt 2 -or $s.grabMs -gt 28){
            throw 'Grip missed the two-frame deadline'
        }
    }
    if($Until -eq 'Blade'){
        if($phases -ne '0,1,2' -or $s.separated){throw 'Cut before the blade crossed the joint'}
        return
    }
    if($phases -notmatch '^0,1,2(,3(,4,5)?)?,6(,0)?$' -or $s.separated[0] -ne 1 -or
       $s.separated[1] -ne 1 -or $s.separated[2] -lt 0 -or $s.separated[3] -lt 0 -or
       $s.separated[2] -eq $s.separated[3]){throw "Separation failed ($phases)"}
    if($Immediate -and (!$s.shankCount -or $s.badShank)){throw 'Missing live shank during grip'}
    if($s.cutToHandMs -le 0 -or $s.cutToHandFrames -lt 1){throw 'Missing controller timing'}
    if(Test-Path "$Product/src/hip.bin"){
        if($s.cutSide -ne $(if($Far){-1}else{1})){throw "Wrong side"}
        Write-Output "Controller to moving leg in both eyes $($s.followMs) ms, $($s.followFrames) frames. Geometry bytes $($s.followBytes)"
        $lastHeld=if($Until -in 'Drop','Grill'){$s.cutFrame+94}elseif($Until -eq 'Early'){$s.cutFrame+1}else{$frames}
        if($s.lastHeldFrame -ne $lastHeld -or $s.rigidEyes -ne 2*($lastHeld-$s.cutFrame+1) -or
           $s.followBytes -ne 0){throw "Tracking interrupted or geometry uploaded at contact ($($s.rigidEyes) eyes, last $($s.lastHeldFrame), expected $lastHeld)"}
        if($s.rigidFrame -ne $s.cutFrame -or $s.followFrames -notin 1,2 -or $s.followMs -le 0 -or
           $s.followMs -gt 28 -or $s.badPoses -or $s.badRelease -or
           ($Until -ne 'Early' -and $s.peakShift -lt .15)){throw 'Late or inconsistent stereo tracking'}
    }
    if($s.PSObject.Properties['cookGrains'] -and $null -ne $s.cookGrains){
        Write-Output "Cooking graph $($s.cookGrains) grains, $($s.cookFaces) faces. Worker $($s.commitWorkMs) ms. Preparation $($s.hipPrepareMs) ms"
        if($s.preparedGrains -le 0 -or $s.preparedGrains -ne $s.cookGrains -or $s.cookFaces -le 0){
            throw 'No prepared cooking graph in the detached simulation'
        }
        if($s.cutToHandFrames -gt 2 -or $s.cutToHandMs -gt 28){throw 'Physics and cooking missed the two-frame deadline'}
    }
    Write-Output "Detailed volume sync $($s.cutToHandMs) ms ($($s.cutToHandFrames) frames), phases $phases"
    $sum=0
    foreach($i in 0..2){$sum+=[Math]::Pow($s.afterCarry[$i]-$s.beforeCarry[$i],2)}
    $distance=[Math]::Sqrt($sum)
    Write-Output "leg $($s.separated[2]) body $($s.separated[3]) moved $distance m, held $($s.carry)"
    if(($Until -ne 'Early' -and $distance -lt .15) -or $s.carry -ne [int]($Until -eq 'Carry')){
        throw 'Unexpected leg motion or grip state'
    }
    if($Until -eq 'Grill'){
        Write-Output "Grill menu tick $($s.netMenu), first heat frame $($s.firstHeat), batches $($s.heatBatches), active grains $($s.heatMaxGrains)"
        if(!$s.netMenu -or !$s.firstHeat -or $s.heatBatches -lt 2 -or $s.heatMaxGrains -ne $s.cookGrains){
            throw 'No matching cooking activity on the grate'
        }
    }
}finally{
    foreach($key in $old.Keys){[Environment]::SetEnvironmentVariable($key,$old[$key])}
}
