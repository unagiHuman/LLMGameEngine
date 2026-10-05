#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$InputDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskInput=[IO.Path]::GetFullPath($InputDirectory,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
function Assert-LClosePath([string]$Path){if(-not$Path.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw ('Path escapes this source workspace: '+$Path)}}
Assert-LClosePath $taskInput
Assert-LClosePath $taskOutput
if(-not(Test-Path -LiteralPath $taskInput -PathType Container)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use an existing passed ccon input and a fresh output inside this workspace.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$taskChecks=[Collections.Generic.List[object]]::new()
$taskEvidence=[Collections.Generic.List[object]]::new()
$taskComparisons=[Collections.Generic.List[object]]::new()
$taskFailure=$null
$taskConsole=$null
$taskCliProcess=$null
$taskConsoleHandle=[IntPtr]::Zero
$taskRunnerHandle=[IntPtr]::Zero
$taskHwnd=[IntPtr]::Zero
$taskSession=$null
$taskRun=$null
$taskCleanup=$null
$taskSourceBefore=@()
$taskSdkBefore=@()
$taskCliBefore=@()
$taskSourcePaths=@('src/Engine.DebugConsole/PhysicsDevelopmentProgram.cs','src/Engine.DebugConsole/PhysicsDevelopmentWindow.cs','eng/verify-physics-controller-legacy-close.ps1')
function Hash-LClose([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-LClose([string]$Path,$Value){[IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 80)+[char]10,$taskUtf8)}
function Check-LClose([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('Legacy public Console check failed: '+$Name)}}
function Evidence-LClose([string]$Path){$taskEvidence.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$Path).Replace('\','/');bytes=(Get-Item -LiteralPath $Path).Length;sha256=Hash-LClose $Path})}
function Sources-LClose{foreach($p in $taskSourcePaths){$f=Join-Path $taskRoot $p;[ordered]@{path=$p;bytes=(Get-Item -LiteralPath $f).Length;sha256=Hash-LClose $f}}}
function Files-LClose([string]$Directory){foreach($f in Get-ChildItem -LiteralPath $Directory -File -Recurse|Sort-Object FullName){[ordered]@{path=[IO.Path]::GetRelativePath($Directory,$f.FullName).Replace('\','/');bytes=$f.Length;sha256=Hash-LClose $f.FullName}}}
function SameInventory-LClose($A,$B){$x=@($A|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256});$y=@($B|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256});if($x.Count-ne$y.Count){return $false};if($x.Count-eq0){return $true};return @(Compare-Object $x $y -CaseSensitive).Count-eq0}
function Bytes-LClose([string]$Name,[string]$Expected,[string]$Actual){
    $a=[IO.File]::ReadAllBytes($Expected);$b=[IO.File]::ReadAllBytes($Actual);$same=[Linq.Enumerable]::SequenceEqual[byte]($a,$b)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$same;bytes=$a.Length;expected=[IO.Path]::GetRelativePath($taskOutput,$Expected).Replace('\','/');actual=[IO.Path]::GetRelativePath($taskOutput,$Actual).Replace('\','/');expectedSha256=Hash-LClose $Expected;actualSha256=Hash-LClose $Actual})
    Check-LClose $Name $same
}
function Packet-LClose([string]$Path){
    $b=[IO.File]::ReadAllBytes($Path)
    if($b.Length-lt56-or$b.Length-gt66*1024*1024-or[Text.Encoding]::ASCII.GetString($b,0,8)-cne'DPDEV002'-or[BitConverter]::ToUInt32($b,8)-ne2){throw 'Invalid reply packet header.'}
    $m=[BitConverter]::ToInt32($b,12);$s=[BitConverter]::ToInt32($b,16);$i=[BitConverter]::ToInt32($b,20)
    if($m-le0-or$s-le0-or$i-ne262144-or[long]$m+$s+$i+56-ne$b.LongLength){throw 'Invalid reply packet bounds.'}
    $digest=[Security.Cryptography.SHA256]::HashData([byte[]]$b[0..($b.Length-33)])
    if(-not[Linq.Enumerable]::SequenceEqual[byte]($digest,[byte[]]$b[($b.Length-32)..($b.Length-1)])){throw 'Reply packet SHA differs.'}
    [pscustomobject]@{reply=($taskUtf8.GetString($b,24,$m)|ConvertFrom-Json -Depth 100);state=$b[(24+$m)..(23+$m+$s)];image=$b[(24+$m+$s)..(23+$m+$s+$i)]}
}
function Resources-LClose($R,[string]$Name){Check-LClose $Name ($null-ne$R-and$R.created-gt0-and$R.created-eq$R.destroyed-and$R.live-eq0-and$R.allocationBytes-eq0-and-not$R.poisoned)}
if(-not('LegacyControllerConsoleWindow'-as[type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class LegacyControllerConsoleWindow {
 [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h,StringBuilder text,int capacity);
 [DllImport("user32.dll",SetLastError=true)] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll",SetLastError=true)] public static extern bool PostMessageW(IntPtr h,uint message,UIntPtr w,IntPtr l);
 [DllImport("kernel32.dll",SetLastError=true)] public static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
 [DllImport("kernel32.dll",SetLastError=true)] public static extern bool GetExitCodeProcess(IntPtr h,out uint code);
 [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
'@
}
try{
    $taskSourceBefore=@(Sources-LClose)
    Write-LClose (Join-Path $taskOutput 'source-before.json') $taskSourceBefore
    $taskInputReportPath=Join-Path $taskInput 'report.json'
    $taskInputReport=Get-Content -LiteralPath $taskInputReportPath -Raw|ConvertFrom-Json -Depth 100
    Check-LClose 'passed-controller-console-input' ($taskInputReport.status-ceq'passed'-and$taskInputReport.gpu-and$taskInputReport.parentInputDirectory-and$taskInputReport.sdkDirectory)
    Check-LClose 'same-source-workspace' ([IO.Path]::GetFullPath($taskInputReport.snapshotRoot,$taskRoot)-ceq$taskRoot)
    Evidence-LClose $taskInputReportPath
    $taskProducer=[IO.Path]::GetFullPath($taskInputReport.parentInputDirectory,$taskRoot)
    $taskControllerSdk=[IO.Path]::GetFullPath($taskInputReport.sdkDirectory,$taskRoot)
    Assert-LClosePath $taskProducer
    Assert-LClosePath $taskControllerSdk
    $taskLegacy=[IO.Path]::GetFullPath((Join-Path (Split-Path $taskControllerSdk -Parent) 'LegacySdk7'))
    Assert-LClosePath $taskLegacy
    Check-LClose 'sdk-reference-is-parent-sibling' ($taskLegacy-ceq(Join-Path $taskProducer 'LegacySdk7'))
    $taskManifest=Get-Content -LiteralPath (Join-Path $taskLegacy 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    Check-LClose 'legacy-sdk7-authoring-manifest' ($taskManifest.schemaVersion-eq7-and$taskManifest.templateId-ceq'physics-mutable-v3'-and$taskManifest.serializer-ceq'DEVHOST1/MUTGAME3/RIGSES14'-and$taskManifest.factory-ceq'Generated.LegacySdk7.PhysicsMutableGame'-and[IO.Path]::GetFullPath($taskManifest.engineRoot,$taskRoot)-ceq$taskRoot)
    $taskOriginalSdk=@(Files-LClose $taskLegacy)
    $taskProject=Join-Path $taskOutput 'LegacySdk7'
    Copy-Item -LiteralPath $taskLegacy -Destination $taskProject -Recurse
    $taskSdkBefore=@(Files-LClose $taskProject)
    Check-LClose 'copied-sdk-files-exact' (SameInventory-LClose $taskOriginalSdk $taskSdkBefore)
    Write-LClose (Join-Path $taskOutput 'sdk-before.json') $taskSdkBefore
    $taskCliDirectory=Join-Path $taskInput 'products-cli'
    $taskCli=Join-Path $taskCliDirectory 'Engine.Cli.dll'
    $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
    $taskCliBefore=@(Files-LClose $taskCliDirectory)
    Write-LClose (Join-Path $taskOutput 'cli-before.json') $taskCliBefore
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
    $taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskArguments=@($taskCli,'project','open','--path',$taskProject,'--runtime','CoreCLR','--console')
    foreach($a in $taskArguments){$taskStart.ArgumentList.Add($a)}
    $taskCliProcess=[Diagnostics.Process]::Start($taskStart)
    $taskCliPid=$taskCliProcess.Id
    $taskOut=$taskCliProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskCliProcess.StandardError.ReadToEndAsync()
    $taskCliProcess.WaitForExit()
    $taskText=$taskOut.GetAwaiter().GetResult()
    $taskLog=Join-Path $taskOutput 'CoreCLR-launch.log'
    [IO.File]::WriteAllText($taskLog,$taskText+$taskErr.GetAwaiter().GetResult(),$taskUtf8)
    Evidence-LClose $taskLog
    Check-LClose 'public-cli-exit-zero' ($taskCliProcess.ExitCode-eq0)
    $taskOpened=$taskText|ConvertFrom-Json
    Check-LClose 'public-cli-opened-coreclr' ($taskOpened.success-and$taskOpened.status-ceq'opened'-and$taskOpened.runtime-ceq'CoreCLR'-and$taskOpened.processId-gt0)
    $taskSession=[IO.Path]::GetFullPath($taskOpened.session,$taskRoot)
    Assert-LClosePath $taskSession
    $taskReceiptPath=$taskSession+'.launch.json'
    $taskReceipt=Get-Content -LiteralPath $taskReceiptPath -Raw|ConvertFrom-Json
    Evidence-LClose $taskReceiptPath
    $taskConsole=[Diagnostics.Process]::GetProcessById($taskOpened.processId)
    $taskConsoleHandle=[LegacyControllerConsoleWindow]::OpenProcess(0x1000,$false,[uint32]$taskConsole.Id)
    $taskRunnerHandle=[LegacyControllerConsoleWindow]::OpenProcess(0x1000,$false,[uint32]$taskReceipt.runnerProcessId)
    Check-LClose 'retained-console-runner-handles' ($taskConsoleHandle-ne[IntPtr]::Zero-and$taskRunnerHandle-ne[IntPtr]::Zero)
    Check-LClose 'ready-receipt-process-identity' ($taskReceipt.status-ceq'started'-and$taskReceipt.processId-eq$taskConsole.Id-and$taskReceipt.runnerProcessId-gt0-and$taskReceipt.runnerProcessId-ne$taskConsole.Id-and$taskReceipt.runtime-ceq'CoreCLR'-and[IO.Path]::GetFullPath($taskReceipt.output,$taskRoot)-ceq$taskSession-and$taskReceipt.windowHandle-ne0)
    $taskHwnd=[IntPtr][long]$taskReceipt.windowHandle
    $taskClass=[Text.StringBuilder]::new(256)
    $taskClassLength=[LegacyControllerConsoleWindow]::GetClassNameW($taskHwnd,$taskClass,256)
    [uint32]$taskOwnerPid=0
    $taskThread=[LegacyControllerConsoleWindow]::GetWindowThreadProcessId($taskHwnd,[ref]$taskOwnerPid)
    Check-LClose 'real-ready-hwnd-class-visible-owner' ([LegacyControllerConsoleWindow]::IsWindow($taskHwnd)-and[LegacyControllerConsoleWindow]::IsWindowVisible($taskHwnd)-and$taskClassLength-gt0-and$taskClass.ToString()-ceq'Engine.PhysicsDevelopment.Console'-and$taskThread-ne0-and$taskOwnerPid-eq$taskConsole.Id)
    $taskStartupPath=Join-Path $taskSession 'runner-0001/last-checkpoint.devhost'
    $taskStartupCopy=Join-Path $taskOutput 'startup.devhost'
    [IO.File]::WriteAllBytes($taskStartupCopy,[IO.File]::ReadAllBytes($taskStartupPath))
    Evidence-LClose $taskStartupCopy
    Check-LClose 'wm-close-posted' ([LegacyControllerConsoleWindow]::PostMessageW($taskHwnd,0x10,[UIntPtr]::Zero,[IntPtr]::Zero))
    Check-LClose 'normal-close-within-thirty-seconds' ($taskConsole.WaitForExit(30000))
    [uint32]$taskConsoleCode=999
    [uint32]$taskRunnerCode=999
    Check-LClose 'retained-console-exit-zero' ([LegacyControllerConsoleWindow]::GetExitCodeProcess($taskConsoleHandle,[ref]$taskConsoleCode)-and$taskConsoleCode-eq0)
    Check-LClose 'retained-runner-exit-zero' ([LegacyControllerConsoleWindow]::GetExitCodeProcess($taskRunnerHandle,[ref]$taskRunnerCode)-and$taskRunnerCode-eq0)
    Check-LClose 'actual-hwnd-destroyed' (-not[LegacyControllerConsoleWindow]::IsWindow($taskHwnd))
    $taskLifePath=Join-Path $taskSession 'window-lifecycle.txt'
    $taskPhasePath=Join-Path $taskSession 'phase.txt'
    $taskLife=@(Get-Content -LiteralPath $taskLifePath)
    $taskRunIndex=[Array]::IndexOf($taskLife,'run')
    $taskCloseIndex=[Array]::IndexOf($taskLife,'close')
    $taskDestroyIndex=[Array]::IndexOf($taskLife,'destroy')
    $taskCompleteIndex=[Array]::IndexOf($taskLife,'run-complete')
    Check-LClose 'run-close-destroy-complete-order' ($taskRunIndex-ge0-and$taskCloseIndex-gt$taskRunIndex-and$taskDestroyIndex-gt$taskCloseIndex-and$taskCompleteIndex-gt$taskDestroyIndex-and(Get-Content -LiteralPath $taskPhasePath -Raw)-ceq'controller-complete')
    Evidence-LClose $taskLifePath
    Evidence-LClose $taskPhasePath
    Bytes-LClose 'initial-final-full-save-exact' $taskStartupCopy (Join-Path $taskSession 'final.devhost')
    $taskPacketPath=Join-Path $taskSession 'runner-0001/operations/000001.packet'
    $taskPacket=Packet-LClose $taskPacketPath
    $taskStatePath=Join-Path $taskOutput 'exit-state.devhost'
    $taskImagePath=Join-Path $taskOutput 'exit-frame.rgba'
    [IO.File]::WriteAllBytes($taskStatePath,[byte[]]$taskPacket.state)
    [IO.File]::WriteAllBytes($taskImagePath,[byte[]]$taskPacket.image)
    Check-LClose 'first-exit-packet-profile-runtime-pid' ($taskPacket.reply.sequence-eq1-and$taskPacket.reply.status-ceq'ok'-and$taskPacket.reply.profile-ceq'physics-mutable-ecs-authoring-v3'-and$taskPacket.reply.runtime-ceq'CoreCLR'-and$taskPacket.reply.processId-eq$taskReceipt.runnerProcessId-and$taskPacket.reply.tick-eq0-and$taskPacket.reply.runMode-ceq'paused')
    Check-LClose 'wire-state-image-hashes' ($taskPacket.reply.saveSha256-ceq(Hash-LClose $taskStatePath)-and$taskPacket.reply.rgbaSha256-ceq(Hash-LClose $taskImagePath))
    Bytes-LClose 'initial-exit-packet-save-exact' $taskStartupCopy $taskStatePath
    $taskDefinitions=@($taskPacket.reply.entities.fields|Where-Object name -ceq 'PhysicsAuthoring.definitions')
    Check-LClose 'authoring-inspector-readonly' ($taskDefinitions.Count-eq1-and$taskDefinitions[0].kind-ceq'Json'-and-not$taskDefinitions[0].writable)
    $taskAuthoring=$taskDefinitions[0].value|ConvertFrom-Json -Depth 100
    Check-LClose 'initial-authoring-three-bodies-no-terrain' (@($taskAuthoring.bodies).Count-eq3-and@($taskAuthoring.terrain).Count-eq0)
    Evidence-LClose $taskPacketPath
    Evidence-LClose $taskImagePath
    $taskConsoleReportPath=Join-Path $taskSession 'report.json'
    $taskConsoleReport=Get-Content -LiteralPath $taskConsoleReportPath -Raw|ConvertFrom-Json
    Check-LClose 'normal-console-report-no-actions' ($taskConsoleReport.status-ceq'passed'-and$taskConsoleReport.processId-eq$taskConsole.Id-and$taskConsoleReport.runtime-ceq'CoreCLR'-and$taskConsoleReport.controls-eq0-and@($taskConsoleReport.checks).Count-eq0-and$null-eq$taskConsoleReport.failure)
    Evidence-LClose $taskConsoleReportPath
    $taskExitPath=Join-Path $taskSession 'runner-0001/exit.json'
    $taskExit=Get-Content -LiteralPath $taskExitPath -Raw|ConvertFrom-Json -Depth 100
    Check-LClose 'normal-runner-report-identity' ($taskExit.status-ceq'passed'-and$taskExit.processId-eq$taskReceipt.runnerProcessId-and$taskExit.runtime-ceq'CoreCLR'-and$null-eq$taskExit.failure)
    Resources-LClose $taskExit.resources 'runner-native-resources-recovered'
    Check-LClose 'initial-accepted-capture-only' (@($taskExit.captures).Count-eq1-and$taskExit.captures[0].generation-eq1-and$taskExit.captures[0].accepted-and$taskExit.captures[0].assetHash-match'^[0-9a-f]{64}$')
    Resources-LClose $taskExit.captures[0].resources 'capture-native-resources-recovered'
    Check-LClose 'capture-is-owner-resource-constituent' ($taskExit.captures[0].resources.created-eq$taskExit.resources.created-and$taskExit.captures[0].resources.destroyed-eq$taskExit.resources.destroyed)
    Evidence-LClose $taskExitPath
    $taskUnloadPath=Join-Path $taskSession 'runner-0001/module-unload.json'
    $taskUnload=Get-Content -LiteralPath $taskUnloadPath -Raw|ConvertFrom-Json
    Check-LClose 'coreclr-alc-unloaded-no-registrations' ($taskUnload.unloaded-and-not$taskUnload.restartRequired-and@($taskUnload.registrationsAfter).Count-eq0-and@($taskUnload.retainedOwners).Count-eq0)
    Evidence-LClose $taskUnloadPath
    $taskRun=[ordered]@{runtime='CoreCLR';cliProcessId=$taskCliPid;consoleProcessId=$taskConsole.Id;runnerProcessId=$taskReceipt.runnerProcessId;consoleExitCode=$taskConsoleCode;runnerExitCode=$taskRunnerCode;exitCodeSource='Retained Win32 process handles';windowHandle=$taskHwnd.ToInt64();windowClass=$taskClass.ToString();windowThreadId=$taskThread;session=$taskSession;resources=$taskExit.resources;captures=$taskExit.captures;moduleUnload=$taskUnload;startupSaveSha256=Hash-LClose $taskStartupCopy;finalSaveSha256=Hash-LClose (Join-Path $taskSession 'final.devhost');rgbaSha256=Hash-LClose $taskImagePath;cliArguments=$taskArguments;dotnetSha256=Hash-LClose $taskDotnet}
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    if($taskConsole){
        try{
            if(-not$taskConsole.HasExited){
                $taskPosted=$false;$taskPostError=$null
                if($taskHwnd-ne[IntPtr]::Zero-and[LegacyControllerConsoleWindow]::IsWindow($taskHwnd)){$taskPosted=[LegacyControllerConsoleWindow]::PostMessageW($taskHwnd,0x10,[UIntPtr]::Zero,[IntPtr]::Zero);if(-not$taskPosted){$taskPostError=[Runtime.InteropServices.Marshal]::GetLastWin32Error()}}
                $taskExited=$taskConsole.WaitForExit(60000)
                $taskCleanup=[ordered]@{gracefulRetrySeconds=60;postSucceeded=$taskPosted;postError=$taskPostError;exited=$taskExited;forceKillUsed=$false;consoleProcessId=$taskConsole.Id;scope='Cleanup after failed case only; does not turn the original failed check into a pass.'}
            }
        }catch{if(-not$taskFailure){$taskFailure=$_.Exception.ToString()};$taskCleanup=[ordered]@{failure=$_.Exception.ToString();forceKillUsed=$false}}
        finally{$taskConsole.Dispose()}
    }
    if($taskConsoleHandle-ne[IntPtr]::Zero){$null=[LegacyControllerConsoleWindow]::CloseHandle($taskConsoleHandle)}
    if($taskRunnerHandle-ne[IntPtr]::Zero){$null=[LegacyControllerConsoleWindow]::CloseHandle($taskRunnerHandle)}
    if($taskCliProcess){$taskCliProcess.Dispose()}
}
try{
    $taskSourceAfter=@(Sources-LClose)
    Write-LClose (Join-Path $taskOutput 'source-after.json') $taskSourceAfter
    Check-LClose 'frontend-and-helper-sources-fixed' (SameInventory-LClose $taskSourceBefore $taskSourceAfter)
    if($taskSdkBefore.Count){$taskSdkAfter=@(Files-LClose $taskProject);Write-LClose (Join-Path $taskOutput 'sdk-after.json') $taskSdkAfter;Check-LClose 'copied-sdk-inputs-fixed' (SameInventory-LClose $taskSdkBefore $taskSdkAfter);Check-LClose 'original-sdk-inputs-fixed' (SameInventory-LClose $taskOriginalSdk @(Files-LClose $taskLegacy))}
    if($taskCliBefore.Count){$taskCliAfter=@(Files-LClose $taskCliDirectory);Write-LClose (Join-Path $taskOutput 'cli-after.json') $taskCliAfter;Check-LClose 'private-cli-products-fixed' (SameInventory-LClose $taskCliBefore $taskCliAfter)}
    foreach($e in $taskEvidence){if((Hash-LClose ([IO.Path]::GetFullPath($e.path,$taskOutput)))-cne$e.sha256){throw ('Evidence changed during run: '+$e.path)}}
}catch{if(-not$taskFailure){$taskFailure=$_.Exception.ToString()}}
[long]$taskComparedBytes=0
foreach($c in $taskComparisons){if($c.passed){$taskComparedBytes+=[long]$c.bytes}}
Write-LClose (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;inputDirectory=$taskInput;inputReportSha256=$(if(Test-Path -LiteralPath (Join-Path $taskInput 'report.json')){Hash-LClose (Join-Path $taskInput 'report.json')}else{$null});checks=$taskChecks.ToArray();checkCount=$taskChecks.Count;run=$taskRun;cleanup=$taskCleanup;sourceBefore=$taskSourceBefore;sourceAfter=$taskSourceAfter;sourceScope='Two shared Console frontend files plus this helper, copied/original SDK7 inputs and private CLI bundle before/after; this is not a full source freeze.';evidence=$taskEvidence.ToArray();byteComparisons=$taskComparisons.ToArray();comparisonCount=$taskComparisons.Count;comparedBytes=$taskComparedBytes;scope='One actual SDK7 authoring CoreCLR public project open without save, real receipt HWND WM_CLOSE, initial/final full DEVHOST1 and exit packet, read-only authoring inspection, normal Console/Runner exit and Vulkan/capture/ALC teardown. No Step, edit, Reload, NativeAOT legacy, CPU/Lab rerun, performance or full-old-suite claim. Capture resources are constituents of the owner and are not summed twice. Failed originals remain failed; cleanup never force-kills.'})
if($taskFailure){Write-Error $taskFailure;exit 1}
Write-Host ('Legacy public Console close passed: '+$taskOutput)

