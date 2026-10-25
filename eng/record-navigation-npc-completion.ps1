#Requires -Version 7.0
[CmdletBinding()]
param([string]$EvidenceRoot='artifacts/instant-game-g6-navigation-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$EvidenceRoot=[IO.Path]::GetFullPath($EvidenceRoot);$taskOutput=Join-Path $EvidenceRoot 'completion.json'
if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function Read-Json([string]$Relative){Get-Content -LiteralPath (Join-Path $EvidenceRoot $Relative) -Raw|ConvertFrom-Json}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskCpuCore=Read-Json 'cpu-core-v4/state/result.json';$taskCpuNative=Read-Json 'cpu-native-v2/state/result.json'
$taskCore=Read-Json 'window-core-v4/report.json';$taskNative=Read-Json 'window-native-v2/report.json'
if($taskCpuCore.status-cne'passed'-or$taskCpuNative.status-cne'passed'-or$taskCpuCore.checks-ne61-or$taskCpuNative.checks-ne61-or$taskCore.status-cne'passed'-or$taskNative.status-cne'passed'){throw 'INCOMPLETE_RESULTS'}
$taskPairs=@();$taskPng=@()
foreach($file in @('agent.bin','npc.bin','physics.bin','trace.txt')){
    $a=Join-Path $EvidenceRoot ('cpu-core-v4/state/'+$file);$b=Join-Path $EvidenceRoot ('cpu-native-v2/state/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "CPU_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='cpu';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($file in @('guard.bin','runner.bin','physics.bin','saved-guard.bin','saved-runner.bin','trace.txt','events.txt','patrol-guard.bin','attack-guard.bin','investigate-guard.bin','restore-guard.bin','near-guard.bin','travel-guard.bin','far-guard.bin')){
    $a=Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$file);$b=Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "WINDOW_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='window';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($name in @('patrol','attack','investigate','restore','near','travel','far')){
    $a=Hash (Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$name+'.png'));$b=Hash (Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$name+'.png'))
    $taskPng+=[ordered]@{name=$name;equal=($a-ceq$b);coreclr=$a;nativeaot=$b}
}
$taskProducts=@();$taskPrevious=Join-Path $taskRoot 'artifacts/instant-game-g5-sdk-20261020/EngineSdk-v3/lib/scene-window/coreclr'
foreach($file in Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot 'runtime-v3') -Filter '*.dll'){
    $before=Hash (Join-Path $taskPrevious $file.Name);$after=Hash $file.FullName
    $taskProducts+=[ordered]@{name=$file.Name;before=$before;sha256=$after;changed=($before-cne$after)}
}
if($taskProducts.Count-ne15-or@($taskProducts|Where-Object changed).Count-ne1-or($taskProducts|Where-Object changed).name-cne'Engine.Gameplay.Scene.dll'){throw 'PRODUCT_BOUNDARY_CHANGED'}
$taskProfiles=@()
foreach($case in @('window-core-v4','window-native-v2')){
    $file=Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot ($case+'/profile')) -Filter 'producer-*.ndjson'
    if(@($file).Count-ne1){throw 'PROFILE_REQUIRED'}
    $rows=@(Get-Content -LiteralPath $file.FullName|ForEach-Object{$_|ConvertFrom-Json});$warm=@($rows|Where-Object sequence -gt 20)
    $times=@($warm|ForEach-Object{$_.passes|Where-Object passId -ceq 'forward-pass'|Select-Object -ExpandProperty gpuMilliseconds}|Sort-Object)
    if($times.Count-eq0){throw 'GPU_TIMESTAMPS_REQUIRED'}
    $taskProfiles+=[ordered]@{case=$case;producerRecords=$rows.Count;warmSamples=$times.Count;forwardGpuMedianMs=$times[[int]($times.Count/2)];scope='forward pass only; excludes overlay, shared copy and presenter; no 60FPS certification';raw=$file.FullName}
}
$taskSources=@('src/Engine.Gameplay.Scene/NavigationGraph.cs','src/Engine.Gameplay.Scene/NavigationAgent.cs','src/Engine.Gameplay.Scene/NpcPerception.cs','src/Engine.Gameplay.Scene/NpcController.cs','tests/NavigationNpc/Program.cs','tests/NavigationNpc/NavigationNpc.Tests.csproj','examples/NavigationNpcStarter/Program.cs','examples/NavigationNpcStarter/NavigationLabWorld.cs','examples/NavigationNpcStarter/NavigationNpcStarter.csproj','eng/verify-navigation-npc.ps1','eng/verify-navigation-npc-window.ps1','eng/play-navigation-npc.ps1','eng/record-navigation-npc-completion.ps1')
$taskSourceHashes=@($taskSources|ForEach-Object{[ordered]@{path=$_;sha256=(Hash (Join-Path $taskRoot $_))}})
[ordered]@{status='passed';engineBuilds=3;products=$taskProducts;cpu=@($taskCpuCore,$taskCpuNative);windows=@($taskCore.gpu,$taskNative.gpu);strictComparisons=$taskPairs;pngComparisons=$taskPng;profiles=$taskProfiles;sources=$taskSourceHashes;
    sourceBoundary='Independent DLL references; CPU 1 and game 3 Compile items; no engine ProjectReference or source Compile';
    visualReview='Both runtimes native 1920x1080 near/travel/far directly viewed; fixed scene/material/light/exposure; clock advances between frames 130/138/156; primitives only; no character foot/animation quality certification';
    failuresRetained=@('cpu-core-v1 fixture target-typed params compile failure','window-core-v1 inherited extra model argument','window-core-v2 duplicate shared mesh registration');
    revisionsRetained=@('runtime-v1/v2 and earlier CPU/window runs','window-core-v3 and window-native-v1 near camera partly occluded guard; corrected same-side camera in final runs','Flee memory previously investigated last threat position; changed to keep fleeing while memory lasts');
    remaining=@('SDK templates and Web','Navmesh dynamic obstacles and local avoidance','Physics Character Jump Slope Step and animation/root motion binding','Projectile Hitbox Damage application Knockback and general Combat','Spawn Inventory Dialogue','Full game checkpoint and natural foot contact quality')
}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
