#Requires -Version 7.5
param(
    [switch]$Baseline,[switch]$PackedTrace,
    [ValidateRange(1,7200)][int]$Frames=1600,
    [ValidateSet('direct','reverse','drop','reach','deer','work','cut','portion','leg','take','grill')][string]$Scenario='grill',
    [ValidateRange(70,100)][int]$Scale=100,
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Tag
)
$ErrorActionPreference='Stop'
if(!$Tag){$Tag=if($Baseline){'stride-old'}else{'stride-new'}}
$w=$PSScriptRoot
$eng="$HOME/UnityProj/LLMGameEngine/artifacts/worktrees/dynamic-streams"
$base=if($Baseline){"$w/Wild-Drift72"}else{"$w/Wild-72"}
$out=(Get-Content -LiteralPath "$base/wild-product.txt" -Raw).Trim()
$trial="$w/traces/$Tag"
if(Test-Path -LiteralPath $trial){throw "Existing test $trial"}

# Replay uses disposable copies with the same input and telemetry hooks.
$src=Get-Content -LiteralPath "$out/src/index.js" -Raw
$hook=(Get-Content -LiteralPath "$w/solve72-replay.txt" -Raw).Replace('SCENARIO',$Scenario)
if($Scenario -in 'direct','reverse','drop','reach'){$hook=(Get-Content "$w/drift72-replay.txt" -Raw).Replace('SCENARIO',$Scenario)}
if($Scenario -eq 'reverse' -and $Tag -match '^stride72-stressreverse[0-9]+$'){
    $hook=(Get-Content "$w/stride72-hold.txt" -Raw).Replace('SCENARIO',$Scenario)
}
$update='  stats.updates++;'
if($src.Split($update,[StringSplitOptions]::None).Length -ne 2){throw "Expected one update hook in $out/src/index.js"}

$src=$src.Replace('textLabels.set(id,s);','if(s.includes("反対の手のトリガー"))stats.hintFrame=stats.updates;textLabels.set(id,s);')
if(!$src.Contains('textLabels')){throw "Missing text labels in $out/src/index.js"}
$src=$src.Replace($update,"$update`n  {`n$hook`n  }")
if($Scenario -in 'direct','reverse','drop','reach'){

    $src=$src.Replace('  renderer.grip=grip.correction;',@'
  renderer.grip=grip.correction;
  if(stats.path){
    const active=!!grip.mark, s=stats.xrGrip;
    const goal=active?new Vector3().fromArray(s,6).add(new Vector3().fromArray(sample,10)):null;
    stats.path.at(-1).push(active?goal.distanceTo(new Vector3().fromArray(s,12))*1000:null,
      active?goal.distanceTo(grip.mark)*1000:null,sample[0],sample[13],focused?1:0,stats.sent,stats.recolors||0,stats.reusedVertexBytes||0,stats.solver.total,stats.solver.search,stats.solver.constraints);
  }
'@)
}
# Instrument the duplicate product only. Capture all updates including startup.
$src=$src.Replace('  page.begin?.(time);','  page.begin?.(time); const commitDuration=performance.now()-start;').Replace('  stats.stepMs=performance.now()-start;','  stats.stepMs=performance.now()-start; (stats.profile??=[]).push([stats.updates-1,stats.ticks,Math.round(commitDuration*1000),Math.round(stats.stepMs*1000),stats.sent,stats.savedStreams||0,stats.skippedHair||0,stats.arenaCount||0,stats.gripFrames||0,stats.physicsMs]);')
$src=$src.Replace('function renderStereo(left,right) {','function renderStereo(left,right) { const paint=performance.now();').Replace('  renderer.stereo(left.width,left.height,i=>renderView(i?right:left,overlay));','  renderer.stereo(left.width,left.height,i=>renderView(i?right:left,overlay));stats.profile.at(-1).push(Math.round((performance.now()-paint)*1000),stats.gpuHairDraws);')
if(!$src.Contains('stats.profile.at(-1)')){throw 'Missing renderer telemetry'}
if($PackedTrace){
    $recorder=(Get-Content "$w/stride72-trace.txt" -Raw).Replace('TRACE_FRAME_COUNT',[string]$Frames)
    $src=$recorder+[char]10+$src.Replace('stats.path??=[]','stats.path??=handRows').Replace('stats.profile??=[]','stats.profile??=renderRows')
}
New-Item -Path $trial -ItemType Directory | Out-Null
if(!(Test-Path -LiteralPath "$w/traces/node_modules")){
    Copy-Item -LiteralPath "$out/node_modules" -Destination "$w/traces/node_modules" -Recurse
}
Copy-Item -LiteralPath "$out/src" -Destination "$trial/src" -Recurse
Set-Content -LiteralPath "$trial/src/index.js" -Value $src -Encoding utf8NoBOM
$before=@{}
foreach($name in 'GPU_PRIORITY','ENGINE_XR_MULTIVIEW','ENGINE_XR_SCALE','ENGINE_XR_SHADER_INPUT'){
    $before[$name]=[Environment]::GetEnvironmentVariable($name)
}
try {
    $env:GPU_PRIORITY='high'
    $env:ENGINE_XR_MULTIVIEW='1'
    $env:ENGINE_XR_SCALE="$Scale"
    $env:ENGINE_XR_SHADER_INPUT=if(Test-Path -LiteralPath "$base/Quest3-joint/shaders.pkg"){"$base/Quest3-joint/shaders.pkg"}elseif(Test-Path "$base/Cache/shaders.pkg"){"$base/Cache/shaders.pkg"}else{$null}
    & node "$eng/src/Engine.Quest.Simulator/run.cjs" $trial $Frames live *> "$w/$Tag.log"
    $code=$LASTEXITCODE
    Get-Content -LiteralPath "$w/$Tag.log" -Tail 25
    if($code){exit $code}
    if($Scenario -in 'portion','leg','take','grill'){
        $session=Get-Content -LiteralPath "$w/$Tag.log" -First 1
        $workshop=(Get-Content -LiteralPath "$session/session.json" -Raw|ConvertFrom-Json).xr[0].workshop
        if($workshop.swipePreviewFrames){
            Write-Host ('Swipe release to cut preview {0:F1} ms, {1} submitted frames' -f $workshop.swipePreviewMs,$workshop.swipePreviewFrames)
            if($Scenario -eq 'leg' -and $workshop.ticks -ge 359 -and $workshop.step359 -notmatch '後ろ脚'){
                throw 'The leg preview did not match the replay'
            }
        }elseif($workshop.ticks -ge 359){
            throw 'Cut preview did not appear after the swipe'
        }
    }
} finally {
    foreach($name in $before.Keys){[Environment]::SetEnvironmentVariable($name,$before[$name])}
}
