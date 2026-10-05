#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$InputDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskInput=[IO.Path]::GetFullPath($InputDirectory,$taskRoot);$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskChecks=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskRuns=[Collections.Generic.List[object]]::new()
function Check-COpen([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw $Name}}
function Packet-COpen([string]$Path){$b=[IO.File]::ReadAllBytes($Path);if([Text.Encoding]::ASCII.GetString($b,0,8)-cne'DPDEV002'){throw 'Packet magic'};$m=[BitConverter]::ToInt32($b,12);$s=[BitConverter]::ToInt32($b,16);$i=[BitConverter]::ToInt32($b,20);if([long]$m+$s+$i+56-ne$b.Length){throw 'Packet lengths'};[pscustomobject]@{reply=([Text.Encoding]::UTF8.GetString($b,24,$m)|ConvertFrom-Json -Depth 100);state=$b[ (24+$m)..(23+$m+$s) ];image=$b[ (24+$m+$s)..(23+$m+$s+$i) ]}}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ControllerProjectWindow {
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h,System.Text.StringBuilder name,int capacity);
 [DllImport("user32.dll",SetLastError=true)] public static extern bool PostMessageW(IntPtr h,uint m,UIntPtr w,IntPtr l);
 [DllImport("user32.dll",SetLastError=true)] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint a,bool i,uint p);
 [DllImport("kernel32.dll")] public static extern bool GetExitCodeProcess(IntPtr h,out uint code);
 [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
'@
try{
 $inputReport=Get-Content (Join-Path $taskInput 'report.json') -Raw|ConvertFrom-Json -Depth 100;Check-COpen 'accepted-integration-gpu' ($inputReport.status-ceq'passed'-and$inputReport.gpu)
 $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskCli=Join-Path $taskInput 'products-cli/Engine.Cli.dll'
 $taskProducer=$(if($inputReport.parentInputDirectory){[IO.Path]::GetFullPath($inputReport.parentInputDirectory,$taskRoot)}else{$taskInput})
 $taskSdk=$(if($inputReport.sdkDirectory){[IO.Path]::GetFullPath($inputReport.sdkDirectory,$taskRoot)}else{Join-Path $taskInput 'ControllerSdk'})
 foreach($taskPath in @($taskProducer,$taskSdk)){if(-not$taskPath.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Input reference escapes the workspace'}}
 # Modify only a copied user's SDK project so its compiled source matches the supplied saved code.
 $taskProject=Join-Path $taskOutput 'ControllerSdk';Copy-Item -LiteralPath $taskSdk -Destination $taskProject -Recurse
 $savePath=Join-Path $taskProducer 'Sample-CoreCLR/pending.devhost';$saved=[IO.File]::ReadAllBytes($savePath);$metadata=[Text.Encoding]::UTF8.GetString($saved,24,[BitConverter]::ToInt32($saved,12))|ConvertFrom-Json -Depth 100
 [IO.File]::WriteAllText((Join-Path $taskProject 'PhysicsMutableControllerLogic.cs'),$metadata.branches[-1].source,[Text.UTF8Encoding]::new($false))
 foreach($runtime in @('CoreCLR','NativeAOT')){
  $start=[Diagnostics.ProcessStartInfo]::new($taskDotnet);$start.WorkingDirectory=$taskRoot;$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
  foreach($a in @($taskCli,'project','open','--path',$taskProject,'--runtime',$runtime,'--console','--save',$savePath)){$start.ArgumentList.Add($a)}
  $p=[Diagnostics.Process]::Start($start);$stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync();$p.WaitForExit();$text=$stdout.GetAwaiter().GetResult();[IO.File]::WriteAllText((Join-Path $taskOutput ($runtime+'-launch.log')),$text+$stderr.GetAwaiter().GetResult());Check-COpen ($runtime+'-public-open-exit') ($p.ExitCode-eq0);$p.Dispose()
  $opened=$text|ConvertFrom-Json;$console=[Diagnostics.Process]::GetProcessById($opened.processId);$consoleHandle=[ControllerProjectWindow]::OpenProcess(0x1000,$false,$console.Id);$session=$opened.session
  try{
   $taskReceipt=Get-Content ($session+'.launch.json') -Raw|ConvertFrom-Json;$taskHwnd=[IntPtr][long]$taskReceipt.windowHandle;$taskClass=[Text.StringBuilder]::new(256);$null=[ControllerProjectWindow]::GetClassNameW($taskHwnd,$taskClass,256)
   Check-COpen ($runtime+'-real-visible-console') ($opened.status-ceq'opened'-and$taskReceipt.processId-eq$console.Id-and[ControllerProjectWindow]::IsWindow($taskHwnd)-and[ControllerProjectWindow]::IsWindowVisible($taskHwnd)-and$taskClass.ToString()-ceq'Engine.PhysicsDevelopment.Console')
   $checkpoint=[IO.File]::ReadAllBytes((Join-Path $session 'runner-0001/last-checkpoint.devhost'));Check-COpen ($runtime+'-startup-full-save-exact') ([Linq.Enumerable]::SequenceEqual[byte]($saved,$checkpoint))
   [uint32]$taskOwnerPid=0;$taskThread=[ControllerProjectWindow]::GetWindowThreadProcessId($taskHwnd,[ref]$taskOwnerPid);Check-COpen ($runtime+'-window-owner-exact') ($taskThread-ne0-and$taskOwnerPid-eq$console.Id)
   if(-not[ControllerProjectWindow]::PostMessageW($taskHwnd,0x10,[UIntPtr]::Zero,[IntPtr]::Zero)){throw ('WM_CLOSE refused; Win32 error '+[Runtime.InteropServices.Marshal]::GetLastWin32Error())};if(-not$console.WaitForExit(30000)){throw 'Normal close timed out'}
   [uint32]$code=999;$observed=[ControllerProjectWindow]::GetExitCodeProcess($consoleHandle,[ref]$code);Check-COpen ($runtime+'-normal-console-exit-zero') ($observed-and$code-eq0)
   $taskLife=Get-Content (Join-Path $session 'window-lifecycle.txt');Check-COpen ($runtime+'-window-destroy-run-close-complete') (($taskLife -contains 'run')-and($taskLife -contains 'close')-and($taskLife -contains 'destroy')-and($taskLife -contains 'run-complete')-and(Get-Content (Join-Path $session 'phase.txt') -Raw)-ceq'controller-complete')
   Check-COpen ($runtime+'-final-full-save-exact') ([Linq.Enumerable]::SequenceEqual[byte]($saved,[IO.File]::ReadAllBytes((Join-Path $session 'final.devhost'))))
   $ready=Packet-COpen (Join-Path $session 'runner-0001/operations/000001.packet');Check-COpen ($runtime+'-sdk8-profile-state-image') ($ready.reply.profile-ceq'physics-mutable-controller-v1'-and$ready.reply.runtime-ceq$runtime-and[Linq.Enumerable]::SequenceEqual[byte]([byte[]]$saved,[byte[]]$ready.state)-and$ready.image.Count-eq262144)
   $supports=@($ready.reply.entities.fields|Where-Object name -ceq 'Controller.supports');Check-COpen ($runtime+'-support-inspector') ($supports.Count-eq1-and-not$supports[0].writable)
   $exit=Get-Content (Join-Path $session 'runner-0001/exit.json') -Raw|ConvertFrom-Json -Depth 100;Check-COpen ($runtime+'-runner-normal-gpu-zero') ($exit.status-ceq'passed'-and$exit.resources.created-eq$exit.resources.destroyed-and$exit.resources.live-eq0-and$exit.resources.allocationBytes-eq0)
   $taskRuns.Add([ordered]@{runtime=$runtime;consolePid=$opened.processId;runnerPid=$ready.reply.processId;session=$session;resources=$exit.resources})
  }finally{if(-not$console.HasExited){$null=[ControllerProjectWindow]::PostMessageW($console.MainWindowHandle,0x10,[UIntPtr]::Zero,[IntPtr]::Zero);$null=$console.WaitForExit(30000)};if($consoleHandle-ne0){$null=[ControllerProjectWindow]::CloseHandle($consoleHandle)};$console.Dispose()}
 }
}catch{$taskFailure=$_.Exception.ToString()}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;checks=$taskChecks.ToArray();runs=$taskRuns.ToArray();scope='SDK8 public project open, saved code/full DEVHOST1, real visible Console and normal GPU lifecycle. Copied author SDK source changed to saved accepted logic; no Step/Reload or performance claim.'}|ConvertTo-Json -Depth 40))
if($taskFailure){throw $taskFailure}
