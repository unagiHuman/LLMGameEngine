#Requires -Version 7.0
[CmdletBinding()]
param([string]$EvidenceRoot='artifacts/instant-game-g6-dialogue-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$EvidenceRoot=[IO.Path]::GetFullPath($EvidenceRoot)
$taskOutput=Join-Path $EvidenceRoot 'completion.json';if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function Read-Json([string]$Relative){Get-Content -LiteralPath (Join-Path $EvidenceRoot $Relative) -Raw|ConvertFrom-Json}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskCpuCore=Read-Json 'cpu-core-v3/state/result.json';$taskCpuNative=Read-Json 'cpu-native-v2/state/result.json'
$taskCore=Read-Json 'window-core-v5/report.json';$taskNative=Read-Json 'window-native-v2/report.json';$taskBoundary=Read-Json 'game-boundary.json'
if($taskCpuCore.status-cne'passed'-or$taskCpuNative.status-cne'passed'-or$taskCpuCore.checks-ne56-or$taskCpuNative.checks-ne56-or$taskCore.status-cne'passed'-or$taskNative.status-cne'passed'){throw 'INCOMPLETE_RESULTS'}
if(@($taskBoundary.Items.Compile).Count-ne4-or@($taskBoundary.Items.ProjectReference).Count-ne0-or@($taskBoundary.Items.Reference).Count-ne13){throw 'SOURCE_BOUNDARY'}
$taskPairs=@();$taskPng=@();$taskNames=@('revealing','disabled','hint','enabled','rejected','saved','restore','gate-open','near','travel','far','final')
foreach($file in @('dialogue.bin','halfway.bin','once.bin','inventory.bin','logic.bin','events.bin')){
    $a=Join-Path $EvidenceRoot ('cpu-core-v3/state/'+$file);$b=Join-Path $EvidenceRoot ('cpu-native-v2/state/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "CPU_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='cpu';name=$file;equal=$equal;sha256=(Hash $a)}
}
$taskFiles=@('arena.bin','dialogue.bin','inventory.bin','physics.bin','logic.bin','saved-arena.bin','saved-dialogue.bin','trace.txt','events.txt')+@($taskNames|ForEach-Object{$_+'-arena.bin'})
foreach($file in $taskFiles){
    $a=Join-Path $EvidenceRoot ('window-core-v5/gpu/'+$file);$b=Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$file)
    $equal=[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($a),[IO.File]::ReadAllBytes($b));if(-not$equal){throw "WINDOW_RUNTIME_DIFFERENCE $file"}
    $taskPairs+=[ordered]@{category='window';name=$file;equal=$equal;sha256=(Hash $a)}
}
foreach($name in $taskNames){$a=Hash (Join-Path $EvidenceRoot ('window-core-v5/gpu/'+$name+'.png'));$b=Hash (Join-Path $EvidenceRoot ('window-native-v2/gpu/'+$name+'.png'));$taskPng+=[ordered]@{name=$name;equal=($a-ceq$b);coreclr=$a;nativeaot=$b}}
$taskProducts=@();$taskPrevious=Join-Path $taskRoot 'artifacts/instant-game-g6-inventory-20261020/runtime-v1'
foreach($file in Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot 'runtime-v3') -Filter '*.dll'){$before=Hash (Join-Path $taskPrevious $file.Name);$after=Hash $file.FullName;$taskProducts+=[ordered]@{name=$file.Name;before=$before;sha256=$after;changed=($before-cne$after)}}
if($taskProducts.Count-ne15-or@($taskProducts|Where-Object changed).Count-ne1-or($taskProducts|Where-Object changed).name-cne'Engine.Gameplay.Scene.dll'){throw 'PRODUCT_BOUNDARY_CHANGED'}
$taskProfiles=@()
foreach($case in @('window-core-v5','window-native-v2')){
    $file=Get-ChildItem -LiteralPath (Join-Path $EvidenceRoot ($case+'/profile')) -Filter 'producer-*.ndjson';if(@($file).Count-ne1){throw 'PROFILE_REQUIRED'}
    $rows=@(Get-Content -LiteralPath $file.FullName|ForEach-Object{$_|ConvertFrom-Json});$warm=@($rows|Where-Object sequence -gt 20)
    $times=@($warm|ForEach-Object{$_.passes|Where-Object passId -ceq 'forward-pass'|Select-Object -ExpandProperty gpuMilliseconds}|Sort-Object);if($times.Count-ne160){throw 'GPU_TIMESTAMPS_REQUIRED'}
    $taskProfiles+=[ordered]@{case=$case;producerRecords=$rows.Count;warmSamples=$times.Count;forwardGpuMedianMs=$times[[int]($times.Count/2)];scope='Forward only; excludes overlay, shared copy and presenter. CPU update includes game candidate/four-domain save restore and real physics/logic. No stable 60FPS certification';raw=$file.FullName}
}
$taskSources=@('src/Engine.Gameplay.Scene/DialogueTypes.cs','src/Engine.Gameplay.Scene/DialogueCondition.cs','src/Engine.Gameplay.Scene/DialogueScript.cs','src/Engine.Gameplay.Scene/DialogueSession.cs','src/Engine.Gameplay.Scene/DialogueSnapshot.cs','src/Engine.Gameplay.Scene/DialoguePanel.cs','tests/Dialogue/Program.cs','tests/Dialogue/Fixture.cs','tests/Dialogue/Dialogue.Tests.csproj','examples/DialogueStarter/Program.cs','examples/DialogueStarter/DialogueArena.cs','examples/DialogueStarter/DialogueLabWorld.cs','examples/DialogueStarter/DialogueStarter.csproj','eng/verify-dialogue.ps1','eng/verify-dialogue-window.ps1','eng/play-dialogue.ps1','eng/record-dialogue-completion.ps1')
$taskSourceHashes=@($taskSources|ForEach-Object{[ordered]@{path=$_;sha256=(Hash (Join-Path $taskRoot $_))}})
[ordered]@{status='passed';engineBuilds=3;products=$taskProducts;cpu=@($taskCpuCore,$taskCpuNative);windows=@($taskCore.gpu,$taskNative.gpu);strictComparisons=$taskPairs;pngComparisons=$taskPng;profiles=$taskProfiles;sources=$taskSourceHashes;
    engineBuildOverride=[ordered]@{path='build-scene-v3.targets';sha256=(Hash (Join-Path $EvidenceRoot 'build-scene-v3.targets'));purpose='Scene source only; ProjectReferences replaced with fixed prior DLL products before ResolveReferences'};
    sourceBoundary='Independent DLL references; CPU 2 Compile/9 references, game 4 Compile/13 references; no engine ProjectReference or source Compile';
    visualReview='Both runtimes 1920x1080 near/travel/far directly viewed. Same source runtime scene light exposure; clocks advance between frames 110/114/120 with the same actors and visible Japanese choices. Primitive function lab, no natural character or animation certification';
    failuresRetained=@('cpu-core-v1: DirectWrite title height/padding rejected; fixed panel layout','window-core-v1: authored gate thinner than existing physics minimum; corrected to 0.25m','window-core-v2: self-test foreground guard rejected before completion; same test rerun in approved normal user environment');
    revisionsRetained=@('runtime-v2 and CPU55 results retained; runtime-v3 adds restore epoch to panel input identity and CPU condition','window-core-v3/v4 and window-native-v1 functional results retained; final near camera keeps actors between HUD and dialogue panel');
    remaining=@('G6 SDK templates/source-free empty-cache generation and Web','Localization tables/markup/voice/lip sync and dialogue graph editor','Automatic text paging and arbitrary panel layout','Real-time accumulator and general whole-game checkpoint','Natural character presentation and stable frame-rate certification')
}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
