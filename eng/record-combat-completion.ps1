#Requires -Version 7.0
[CmdletBinding()]
param([string]$EvidenceRoot='artifacts/instant-game-g6-combat-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$EvidenceRoot=[IO.Path]::GetFullPath($EvidenceRoot)
$taskOutput=Join-Path $EvidenceRoot 'completion.json';if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function Read-Json([string]$Relative){Get-Content -LiteralPath (Join-Path $EvidenceRoot $Relative) -Raw|ConvertFrom-Json}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskCpuCore=Read-Json 'cpu-core-v3/state/result.json';$taskCpuNative=Read-Json 'cpu-native-v2/state/result.json'
$taskCore=Read-Json 'window-core-v4/report.json';$taskNative=Read-Json 'window-native-v2/report.json'
if($taskCpuCore.status-cne'passed'-or$taskCpuNative.status-cne'passed'-or$taskCpuCore.checks-ne53-or$taskCpuNative.checks-ne53-or$taskCore.status-cne'passed'-or$taskNative.status-cne'passed'){throw 'INCOMPLETE_RESULTS'}
$taskPairs=@();$taskPng=@();$taskNames=@('initial','hitbox','invulnerable','in-flight','restore','wall','near','travel','far')
foreach($file in @('combat.bin','physics.bin','health.bin','trace.txt')){
    $a=Join-Path $EvidenceRoot ('cpu-core-v3/state/'+$file);$b=Join-Path $EvidenceRoot ('cpu-native-v2/state/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "CPU_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='cpu';name=$file;equal=$equal;sha256=(Hash $a)}
}
$taskWindowFiles=@('arena.bin','combat.bin','physics.bin','health.bin','saved-arena.bin','saved-combat.bin','trace.txt','events.txt')+@($taskNames|ForEach-Object{$_+'-arena.bin'})
foreach($file in $taskWindowFiles){
    $a=Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$file);$b=Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "WINDOW_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='window';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($name in $taskNames){
    $a=Hash (Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$name+'.png'));$b=Hash (Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$name+'.png'))
    $taskPng+=[ordered]@{name=$name;equal=($a-ceq$b);coreclr=$a;nativeaot=$b}
}
$taskProducts=@();$taskPrevious=Join-Path $taskRoot 'artifacts/instant-game-g6-navigation-20261020/runtime-v3'
foreach($file in Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot 'runtime-v3') -Filter '*.dll'){
    $before=Hash (Join-Path $taskPrevious $file.Name);$after=Hash $file.FullName
    $taskProducts+=[ordered]@{name=$file.Name;before=$before;sha256=$after;changed=($before-cne$after)}
}
if($taskProducts.Count-ne15-or@($taskProducts|Where-Object changed).Count-ne1-or($taskProducts|Where-Object changed).name-cne'Engine.Gameplay.Scene.dll'){throw 'PRODUCT_BOUNDARY_CHANGED'}
$taskProfiles=@()
foreach($case in @('window-core-v4','window-native-v2')){
    $file=Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot ($case+'/profile')) -Filter 'producer-*.ndjson';if(@($file).Count-ne1){throw 'PROFILE_REQUIRED'}
    $rows=@(Get-Content -LiteralPath $file.FullName|ForEach-Object{$_|ConvertFrom-Json});$warm=@($rows|Where-Object sequence -gt 20)
    $times=@($warm|ForEach-Object{$_.passes|Where-Object passId -ceq 'forward-pass'|Select-Object -ExpandProperty gpuMilliseconds}|Sort-Object)
    if($times.Count-eq0){throw 'GPU_TIMESTAMPS_REQUIRED'}
    $taskProfiles+=[ordered]@{case=$case;producerRecords=$rows.Count;warmSamples=$times.Count;forwardGpuMedianMs=$times[[int]($times.Count/2)];scope='Forward only; excludes overlay, shared copy, presenter. CPU update includes game three-domain candidate save/restore and Physics/HP. No full frame or stable 60FPS certification';raw=$file.FullName}
}
$taskSources=@('src/Engine.Gameplay.Scene/CombatTypes.cs','src/Engine.Gameplay.Scene/CombatSystem.cs','src/Engine.Gameplay.Scene/CombatSnapshot.cs','src/Engine.Gameplay.Scene/CombatEffects.cs','tests/Combat/Program.cs','tests/Combat/Fixture.cs','tests/Combat/Combat.Tests.csproj','examples/CombatStarter/Program.cs','examples/CombatStarter/CombatArena.cs','examples/CombatStarter/CombatLabWorld.cs','examples/CombatStarter/CombatStarter.csproj','eng/verify-combat.ps1','eng/verify-combat-window.ps1','eng/play-combat.ps1','eng/record-combat-completion.ps1')
$taskSourceHashes=@($taskSources|ForEach-Object{[ordered]@{path=$_;sha256=(Hash (Join-Path $taskRoot $_))}})
[ordered]@{status='passed';engineBuilds=3;products=$taskProducts;cpu=@($taskCpuCore,$taskCpuNative);windows=@($taskCore.gpu,$taskNative.gpu);strictComparisons=$taskPairs;pngComparisons=$taskPng;profiles=$taskProfiles;sources=$taskSourceHashes;
    sourceBoundary='Independent DLL references; CPU 2 and game 4 Compile items; no engine ProjectReference or source Compile';
    visualReview='Both runtimes 1920x1080 near/travel/far directly viewed. Fixed source scene material light exposure; simulation clocks advance between captures. Primitive function lab, no animation or natural death/foot-contact certification';
    failuresRetained=@('window-core-v1 missing Scene namespace in demo renderer');
    revisionsRetained=@('runtime-v1/v2 and earlier CPU results retained','window-core-v2/window-native-v1 floor-below unused hitbox visible at far floor edge; final removes unused instances and renders hitbox rings','Disabled source cooldown formerly removed; final preserves timer while source remains in roster');
    remaining=@('SDK templates and Web','Box Capsule Mesh Hitbox and rotating continuous melee','Projectile piercing ricochet homing and moving-target relative CCD','Weapon inventory and animation/root motion binding','General multi-domain game checkpoint','Spawn Inventory Dialogue and remaining G6 categories')
}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
