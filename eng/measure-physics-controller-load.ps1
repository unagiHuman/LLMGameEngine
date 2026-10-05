#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Program,[Parameter(Mandatory)][string]$SavePath,[Parameter(Mandatory)][string]$OutputDirectory,[string]$ShadersDirectory,[ValidateRange(1,10)][int]$Iterations=3)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskProgram=[IO.Path]::GetFullPath($Program,$taskRoot);$taskSave=[IO.Path]::GetFullPath($SavePath,$taskRoot);$taskInput=[IO.File]::ReadAllBytes($taskSave)
$taskChecks=[Collections.Generic.List[object]]::new();$taskMeasurements=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskProcess=$null;$taskResources=$null
function Check-LoadMeasure([string]$Name,[bool]$Value){$taskChecks.Add([ordered]@{name=$Name;passed=$Value});if(-not$Value){throw $Name}}
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Threading.Tasks; using System.Security.Cryptography;
public static class ControllerLoadWire {
 public static async Task<byte[]> Read(Stream s) {
  byte[] h=new byte[24]; await s.ReadExactlyAsync(h); int m=BitConverter.ToInt32(h,12), n=BitConverter.ToInt32(h,16), i=BitConverter.ToInt32(h,20);
  if(System.Text.Encoding.ASCII.GetString(h,0,8)!="DPDEV002"||BitConverter.ToUInt32(h,8)!=2||m<1||n<1||i!=262144||24L+m+n+i+32>66L*1024*1024)throw new InvalidDataException("Reply wire bounds");
  byte[] b=new byte[checked(24+m+n+i+32)];h.CopyTo(b,0);await s.ReadExactlyAsync(b.AsMemory(24));
  if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(b.AsSpan(0,b.Length-32)),b.AsSpan(b.Length-32)))throw new InvalidDataException("Reply SHA");return b;
 }
 public static void Write(Stream s,byte[] metadata,byte[] state) {
  byte[] h=new byte[24];System.Text.Encoding.ASCII.GetBytes("DPDEV002").CopyTo(h,0);BitConverter.GetBytes(1u).CopyTo(h,8);BitConverter.GetBytes(metadata.Length).CopyTo(h,12);BitConverter.GetBytes(state.Length).CopyTo(h,16);
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);foreach(var b in new[]{h,metadata,state}){hash.AppendData(b);s.Write(b);}s.Write(hash.GetHashAndReset());s.Flush();
 }
}
'@
function Read-LoadMeasure([string]$Name){
 $taskRead=[ControllerLoadWire]::Read($taskProcess.StandardOutput.BaseStream);$taskPacket=$taskRead.WaitAsync([TimeSpan]::FromMinutes(10)).GetAwaiter().GetResult()
 [IO.File]::WriteAllBytes((Join-Path $taskOutput ($Name+'.packet')),$taskPacket)
 $taskMeta=[BitConverter]::ToInt32($taskPacket,12);$taskState=[BitConverter]::ToInt32($taskPacket,16);$taskImage=[BitConverter]::ToInt32($taskPacket,20)
 [pscustomobject]@{reply=([Text.Encoding]::UTF8.GetString($taskPacket,24,$taskMeta)|ConvertFrom-Json -Depth 100);state=[byte[]]$taskPacket[(24+$taskMeta)..(23+$taskMeta+$taskState)];image=[byte[]]$taskPacket[(24+$taskMeta+$taskState)..(23+$taskMeta+$taskState+$taskImage)]}
}
try{
 Check-LoadMeasure 'fixed-stage-original-bytes' ($taskInput.Length-eq109820-and(Get-FileHash $taskSave).Hash.ToLowerInvariant()-ceq'50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3')
 if(-not$ShadersDirectory){throw 'Use actual GPU shaders; CPU-only measurement belongs to the in-process probe.'}
 $taskStart=[Diagnostics.ProcessStartInfo]::new();$taskStart.FileName=if($taskProgram.EndsWith('.dll')){Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}else{$taskProgram}
 $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardInput=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true;$taskStart.WorkingDirectory=$taskRoot
 $taskStart.Environment['DOTNET_MODIFIABLE_ASSEMBLIES']='debug'
 if($taskProgram.EndsWith('.dll')){$taskStart.ArgumentList.Add($taskProgram)};foreach($taskA in @('--development-runner','--output',(Join-Path $taskOutput 'runner'),'--shaders',[IO.Path]::GetFullPath($ShadersDirectory,$taskRoot))){$taskStart.ArgumentList.Add($taskA)}
 $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskReady=Read-LoadMeasure 'ready'
 Check-LoadMeasure 'ready-runtime-profile-pid' ($taskReady.reply.sequence-eq0-and$taskReady.reply.status-ceq'ready'-and$taskReady.reply.profile-ceq'physics-mutable-controller-v1'-and$taskReady.reply.processId-eq$taskProcess.Id)
 $taskFirstImage=$null
 for($taskI=1;$taskI-le$Iterations;$taskI++){
  $taskRequest=[Text.Encoding]::UTF8.GetBytes(([ordered]@{sequence=$taskI;action='restore';arguments=@();source=$null}|ConvertTo-Json -Compress));$taskClock=[Diagnostics.Stopwatch]::StartNew()
  [ControllerLoadWire]::Write($taskProcess.StandardInput.BaseStream,$taskRequest,$taskInput);$taskReply=Read-LoadMeasure ('restore-'+$taskI);$taskClock.Stop()
  Check-LoadMeasure ('restore-status-'+$taskI) ($taskReply.reply.sequence-eq$taskI-and$taskReply.reply.status-ceq'ok'-and$taskReply.reply.processId-eq$taskProcess.Id-and$taskReply.reply.tick-eq228)
  Check-LoadMeasure ('restore-full-state-'+$taskI) ([Linq.Enumerable]::SequenceEqual[byte]($taskInput,$taskReply.state))
  if($taskFirstImage){Check-LoadMeasure ('repeat-full-image-'+$taskI) ([Linq.Enumerable]::SequenceEqual[byte]($taskFirstImage,$taskReply.image))}else{$taskFirstImage=$taskReply.image;[IO.File]::WriteAllBytes((Join-Path $taskOutput 'restore.rgba'),$taskFirstImage)}
  $taskMeasurements.Add([ordered]@{iteration=$taskI;milliseconds=$taskClock.Elapsed.TotalMilliseconds;cpuMilliseconds=$taskProcess.TotalProcessorTime.TotalMilliseconds;saveSha256=$taskReply.reply.saveSha256;imageSha256=$taskReply.reply.rgbaSha256})
  Write-Output ('restore '+$taskI+': '+$taskClock.Elapsed.TotalMilliseconds.ToString('F3',[Globalization.CultureInfo]::InvariantCulture)+'ms')
 }
 $taskSequence=$Iterations+1;$taskRequest=[Text.Encoding]::UTF8.GetBytes(([ordered]@{sequence=$taskSequence;action='exit';arguments=@();source=$null}|ConvertTo-Json -Compress));[ControllerLoadWire]::Write($taskProcess.StandardInput.BaseStream,$taskRequest,[byte[]]@());$taskExitReply=Read-LoadMeasure 'exit'
 Check-LoadMeasure 'exit-exact-state' ($taskExitReply.reply.status-ceq'ok'-and[Linq.Enumerable]::SequenceEqual[byte]($taskInput,$taskExitReply.state))
 Check-LoadMeasure 'runner-normal-exit' ($taskProcess.WaitForExit(15000)-and$taskProcess.ExitCode-eq0)
 [IO.File]::WriteAllText((Join-Path $taskOutput 'stderr.txt'),$taskStderr.GetAwaiter().GetResult())
 $taskExit=Get-Content (Join-Path $taskOutput 'runner/exit.json') -Raw|ConvertFrom-Json -Depth 100;$taskResources=$taskExit.resources
 Check-LoadMeasure 'normal-gpu-owner-zero' ($taskExit.status-ceq'passed'-and$taskResources.created-eq$taskResources.destroyed-and$taskResources.live-eq0-and$taskResources.allocationBytes-eq0)
}catch{$taskFailure=$_.Exception.ToString()}
finally{if($taskProcess){if(-not$taskProcess.HasExited){$taskProcess.Kill($true);$null=$taskProcess.WaitForExit(15000)};if($taskStderr){[IO.File]::WriteAllText((Join-Path $taskOutput 'stderr.txt'),$taskStderr.GetAwaiter().GetResult())};$taskRuntime=$taskReady.reply.runtime;$taskRunnerPid=$taskProcess.Id;$taskProcess.Dispose()}}
$taskProductHashes=foreach($taskFile in Get-ChildItem -LiteralPath (Split-Path $taskProgram -Parent) -File|Sort-Object Name){[ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Get-FileHash -LiteralPath $taskFile.FullName).Hash.ToLowerInvariant()}}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;runtime=$taskRuntime;runnerPid=$taskRunnerPid;inputSha256=(Get-FileHash $taskSave).Hash.ToLowerInvariant();inputBytes=$taskInput.Length;scope='Actual Runner binary wire restore, full strict replay, checkpoint, Vulkan Capture and complete reply. Initial startup/Build excluded. Stopwatch includes request write/read and packet persistence; no Win32 GUI update.';measurements=$taskMeasurements.ToArray();checks=$taskChecks.ToArray();resources=$taskResources;products=$taskProductHashes;helperSha256=(Get-FileHash $PSCommandPath).Hash.ToLowerInvariant()}|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
if($taskFailure){throw $taskFailure}
