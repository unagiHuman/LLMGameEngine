#Requires -Version 7.0
[CmdletBinding()]
param([string]$EvidenceRoot='artifacts/instant-game-g6-inventory-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$EvidenceRoot=[IO.Path]::GetFullPath($EvidenceRoot)
$taskOutput=Join-Path $EvidenceRoot 'completion.json';if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function Read-Json([string]$Relative){Get-Content -LiteralPath (Join-Path $EvidenceRoot $Relative) -Raw|ConvertFrom-Json}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskCpuCore=Read-Json 'cpu-core-v1/state/result.json';$taskCpuNative=Read-Json 'cpu-native-v2/state/result.json'
$taskCore=Read-Json 'window-core-v4/report.json';$taskNative=Read-Json 'window-native-v1/report.json';$taskBoundary=Read-Json 'game-boundary.json'
if($taskCpuCore.status-cne'passed'-or$taskCpuNative.status-cne'passed'-or$taskCpuCore.checks-ne60-or$taskCpuNative.checks-ne60-or$taskCore.status-cne'passed'-or$taskNative.status-cne'passed'){throw 'INCOMPLETE_RESULTS'}
if(@($taskBoundary.Items.Compile).Count-ne4-or@($taskBoundary.Items.ProjectReference).Count-ne0-or@($taskBoundary.Items.Reference).Count-ne13){throw 'SOURCE_BOUNDARY'}
$taskPairs=@();$taskPng=@();$taskNames=@('initial','acquired','equipment','heal','saved','restore','swap','near','travel','far','final')
foreach($file in @('inventory.bin','receiver.bin','physics.bin','logic.bin','trace.txt')){
    $a=Join-Path $EvidenceRoot ('cpu-core-v1/state/'+$file);$b=Join-Path $EvidenceRoot ('cpu-native-v2/state/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "CPU_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='cpu';name=$file;equal=$equal;sha256=(Hash $a)}
}
$taskFiles=@('arena.bin','inventory.bin','chest.bin','physics.bin','logic.bin','combat.bin','saved-arena.bin','saved-inventory.bin','trace.txt','events.txt')+@($taskNames|ForEach-Object{$_+'-arena.bin'})
foreach($file in $taskFiles){
    $a=Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$file);$b=Join-Path $EvidenceRoot ('window-native-v1/gpu/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "WINDOW_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='window';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($name in $taskNames){$a=Hash (Join-Path $EvidenceRoot ('window-core-v4/gpu/'+$name+'.png'));$b=Hash (Join-Path $EvidenceRoot ('window-native-v1/gpu/'+$name+'.png'));if($a-cne$b){throw "PNG_RUNTIME_DIFFERENCE $name"};$taskPng+=[ordered]@{name=$name;equal=$true;coreclr=$a;nativeaot=$b}}
$taskProducts=@();$taskPrevious=Join-Path $taskRoot 'artifacts/instant-game-g6-spawn-20261020/runtime-v2'
foreach($file in Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot 'runtime-v1') -Filter '*.dll'){$before=Hash (Join-Path $taskPrevious $file.Name);$after=Hash $file.FullName;$taskProducts+=[ordered]@{name=$file.Name;before=$before;sha256=$after;changed=($before-cne$after)}}
if($taskProducts.Count-ne15-or@($taskProducts|Where-Object changed).Count-ne1-or($taskProducts|Where-Object changed).name-cne'Engine.Gameplay.Scene.dll'){throw 'PRODUCT_BOUNDARY_CHANGED'}
$taskProfiles=@()
foreach($case in @('window-core-v4','window-native-v1')){
    $file=Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot ($case+'/profile')) -Filter 'producer-*.ndjson';if(@($file).Count-ne1){throw 'PROFILE_REQUIRED'}
    $rows=@(Get-Content -LiteralPath $file.FullName|ForEach-Object{$_|ConvertFrom-Json});$warm=@($rows|Where-Object sequence -gt 20)
    $times=@($warm|ForEach-Object{$_.passes|Where-Object passId -ceq 'forward-pass'|Select-Object -ExpandProperty gpuMilliseconds}|Sort-Object);if($times.Count-ne160){throw 'GPU_TIMESTAMPS_REQUIRED'}
    $taskProfiles+=[ordered]@{case=$case;producerRecords=$rows.Count;warmSamples=$times.Count;forwardGpuMedianMs=$times[[int]($times.Count/2)];scope='Forward only; excludes overlay, shared copy and presenter. CPU update includes game candidate/five-domain save restore and real physics/logic. No stable 60FPS certification';raw=$file.FullName}
}
$taskSources=@('src/Engine.Gameplay.Scene/InventoryTypes.cs','src/Engine.Gameplay.Scene/ItemInventory.cs','src/Engine.Gameplay.Scene/InventorySnapshot.cs','src/Engine.Gameplay.Scene/InventoryEffects.cs','tests/Inventory/Program.cs','tests/Inventory/Fixture.cs','tests/Inventory/Inventory.Tests.csproj','examples/InventoryStarter/Program.cs','examples/InventoryStarter/InventoryArena.cs','examples/InventoryStarter/InventoryLabWorld.cs','examples/InventoryStarter/InventoryStarter.csproj','eng/verify-inventory.ps1','eng/verify-inventory-window.ps1','eng/play-inventory.ps1','eng/record-inventory-completion.ps1')
$taskSourceHashes=@($taskSources|ForEach-Object{[ordered]@{path=$_;sha256=(Hash (Join-Path $taskRoot $_))}})
[ordered]@{status='passed';engineBuilds=1;products=$taskProducts;cpu=@($taskCpuCore,$taskCpuNative);windows=@($taskCore.gpu,$taskNative.gpu);strictComparisons=$taskPairs;pngComparisons=$taskPng;profiles=$taskProfiles;sources=$taskSourceHashes;
    engineBuildOverride=[ordered]@{path='build-scene.targets';sha256=(Hash (Join-Path $EvidenceRoot 'build-scene.targets'));purpose='Selected Scene source only; ProjectReferences replaced with fixed prior DLL products before ResolveReferences'};
    sourceBoundary='Independent DLL references; CPU 2 Compile/9 references, game 4 Compile/13 references; no engine ProjectReference or source Compile';
    visualReview='Both runtimes 1920x1080 near/travel/far directly viewed. Same source runtime scene light exposure; clocks advance between frames 110/114/120 with the same armor/axe and actors. Primitive function lab; no character animation or clothing contact certification';
    failuresRetained=@('window-core-v1 initial game missing namespace import, fixed before running','window-core-v2 text height rejected by DirectWrite before presenting; increased help height','cpu-native-v1 out-of-process MSBuild TaskHost failed; final run selected fixed DOTNET_ROOT/clean PATH and approved tool execution');
    revisionsRetained=@('window-core-v3 functional passed; moved HUD away from enemy and separated pickup L from free camera E before final both-runtime verification');
    remaining=@('SDK templates and Web','Item-specific durability/weight/crafting/metadata and arbitrary equipment slots','Animation bone sockets and general inventory UI drag','Real-time accumulator and general multi-domain whole game checkpoint','Dialogue and remaining G6 categories')
}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
