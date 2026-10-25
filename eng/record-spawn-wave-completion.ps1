#Requires -Version 7.0
[CmdletBinding()]
param([string]$EvidenceRoot='artifacts/instant-game-g6-spawn-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$EvidenceRoot=[IO.Path]::GetFullPath($EvidenceRoot)
$taskOutput=Join-Path $EvidenceRoot 'completion.json';if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function Read-Json([string]$Relative){Get-Content -LiteralPath (Join-Path $EvidenceRoot $Relative) -Raw|ConvertFrom-Json}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskCpuCore=Read-Json 'cpu-core-v2/state/result.json';$taskCpuNative=Read-Json 'cpu-native-v2/state/result.json'
$taskCore=Read-Json 'window-core-v3/report.json';$taskNative=Read-Json 'window-native-v2/report.json'
if($taskCpuCore.status-cne'passed'-or$taskCpuNative.status-cne'passed'-or$taskCpuCore.checks-ne56-or$taskCpuNative.checks-ne56-or$taskCore.status-cne'passed'-or$taskNative.status-cne'passed'){throw 'INCOMPLETE_RESULTS'}
$taskPairs=@();$taskPng=@();$taskNames=@('initial','blocked','capacity','saved','restore','waiting','near','travel','far','complete')
foreach($file in @('director.bin','pending.bin','physics.bin','trace.txt')){
    $a=Join-Path $EvidenceRoot ('cpu-core-v2/state/'+$file);$b=Join-Path $EvidenceRoot ('cpu-native-v2/state/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "CPU_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='cpu';name=$file;equal=$equal;sha256=(Hash $a)}
}
$taskFiles=@('arena.bin','director.bin','physics.bin','logic.bin','saved-arena.bin','saved-director.bin','trace.txt','events.txt')+@($taskNames|ForEach-Object{$_+'-arena.bin'})
foreach($file in $taskFiles){
    $a=Join-Path $EvidenceRoot ('window-core-v3/gpu/'+$file);$b=Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "WINDOW_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='window';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($name in $taskNames){$a=Hash (Join-Path $EvidenceRoot ('window-core-v3/gpu/'+$name+'.png'));$b=Hash (Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$name+'.png'));$taskPng+=[ordered]@{name=$name;equal=($a-ceq$b);coreclr=$a;nativeaot=$b}}
$taskProducts=@();$taskPrevious=Join-Path $taskRoot 'artifacts/instant-game-g6-combat-20261020/runtime-v3'
foreach($file in Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot 'runtime-v2') -Filter '*.dll'){$before=Hash (Join-Path $taskPrevious $file.Name);$after=Hash $file.FullName;$taskProducts+=[ordered]@{name=$file.Name;before=$before;sha256=$after;changed=($before-cne$after)}}
if($taskProducts.Count-ne15-or@($taskProducts|Where-Object changed).Count-ne1-or($taskProducts|Where-Object changed).name-cne'Engine.Gameplay.Scene.dll'){throw 'PRODUCT_BOUNDARY_CHANGED'}
$taskProfiles=@()
foreach($case in @('window-core-v3','window-native-v2')){
    $file=Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot ($case+'/profile')) -Filter 'producer-*.ndjson';if(@($file).Count-ne1){throw 'PROFILE_REQUIRED'}
    $rows=@(Get-Content -LiteralPath $file.FullName|ForEach-Object{$_|ConvertFrom-Json});$warm=@($rows|Where-Object sequence -gt 20)
    $times=@($warm|ForEach-Object{$_.passes|Where-Object passId -ceq 'forward-pass'|Select-Object -ExpandProperty gpuMilliseconds}|Sort-Object);if($times.Count-eq0){throw 'GPU_TIMESTAMPS_REQUIRED'}
    $taskProfiles+=[ordered]@{case=$case;producerRecords=$rows.Count;warmSamples=$times.Count;forwardGpuMedianMs=$times[[int]($times.Count/2)];scope='Forward only; excludes overlay, shared copy and presenter. CPU update includes game candidate/three-domain save restore and real physics. No stable 60FPS certification';raw=$file.FullName}
}
$taskSources=@('src/Engine.Gameplay.Scene/SpawnTypes.cs','src/Engine.Gameplay.Scene/SpawnDirector.cs','src/Engine.Gameplay.Scene/SpawnSnapshot.cs','src/Engine.Gameplay.Scene/SpawnPhysics.cs','tests/SpawnWave/Program.cs','tests/SpawnWave/Fixture.cs','tests/SpawnWave/SpawnWave.Tests.csproj','examples/SpawnWaveStarter/Program.cs','examples/SpawnWaveStarter/WaveArena.cs','examples/SpawnWaveStarter/WaveLabWorld.cs','examples/SpawnWaveStarter/SpawnWaveStarter.csproj','eng/verify-spawn-wave.ps1','eng/verify-spawn-wave-window.ps1','eng/play-spawn-wave.ps1','eng/record-spawn-wave-completion.ps1')
$taskSourceHashes=@($taskSources|ForEach-Object{[ordered]@{path=$_;sha256=(Hash (Join-Path $taskRoot $_))}})
[ordered]@{status='passed';engineBuilds=2;products=$taskProducts;cpu=@($taskCpuCore,$taskCpuNative);windows=@($taskCore.gpu,$taskNative.gpu);strictComparisons=$taskPairs;pngComparisons=$taskPng;profiles=$taskProfiles;sources=$taskSourceHashes;
    sourceBoundary='Independent DLL references; CPU 2 and game 4 Compile items; no engine ProjectReference or source Compile';
    visualReview='Both runtimes 1920x1080 near/travel/far directly viewed. Same source runtime scene light exposure; clocks advance between frames 114/118/124 with the same 4 green actors. Primitive function lab; no animation or natural contact certification';
    failuresRetained=@('window-core-v1 finished 3 Waves and 15 bodies but failed diagnostics: Acknowledge cleared same-step Blocked flags; fixed API and added CPU condition');
    revisionsRetained=@('runtime-v1 and earlier CPU results retained','window-core-v2/window-native-v1 travel capture overlapped auto-despawn; final camera review moved into the same live Wave');
    remaining=@('SDK templates and Web','General object pool and arbitrary Prefab NPC Combat composition','Navmesh placement and non-sphere clearance','Large-scale spawn performance and real-time accumulator','General multi-domain whole game checkpoint','Inventory Dialogue and remaining G6 categories')
}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
