#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ProgramPath,[Parameter(Mandatory)][string]$SnapshotPath,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output inside this checkout.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot);$taskSnapshot=[IO.Path]::GetFullPath($SnapshotPath,$taskRoot)
$taskSaved=[IO.File]::ReadAllBytes($taskSnapshot);$taskChecks=[Collections.Generic.List[string]]::new();$taskFailure=$null
function Read-SceneBytes($Stream,[int]$Length){
 if($Length-lt0-or$Length-gt(66*1024*1024)){throw 'Wire length.'}
 $taskBytes=[byte[]]::new($Length);$taskCancel=[Threading.CancellationTokenSource]::new(60000)
 try{$Stream.ReadExactlyAsync([Memory[byte]]::new($taskBytes),$taskCancel.Token).AsTask().GetAwaiter().GetResult()|Out-Null}finally{$taskCancel.Dispose()}
 return ,$taskBytes
}
function Read-ScenePacket($Stream){
 $taskHeader=Read-SceneBytes $Stream 24
 if([Text.Encoding]::ASCII.GetString($taskHeader,0,8)-cne'DPDEV002'){throw 'Wire magic.'}
 $taskMetaLength=[BitConverter]::ToInt32($taskHeader,12);$taskStateLength=[BitConverter]::ToInt32($taskHeader,16);$taskImageLength=[BitConverter]::ToInt32($taskHeader,20)
 if([BitConverter]::ToUInt32($taskHeader,8)-ne2-or$taskMetaLength-lt1-or$taskMetaLength-gt524288-or$taskImageLength-ne0){throw 'CPU wire shape.'}
 $taskMeta=Read-SceneBytes $Stream $taskMetaLength;$taskState=Read-SceneBytes $Stream $taskStateLength;$taskHash=Read-SceneBytes $Stream 32
 $taskHasher=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
 try{foreach($taskPart in @($taskHeader,$taskMeta,$taskState)){$taskHasher.AppendData($taskPart)};if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskHasher.GetHashAndReset(),$taskHash)){throw 'Wire hash.'}}finally{$taskHasher.Dispose()}
 return @{Reply=([Text.Encoding]::UTF8.GetString($taskMeta)|ConvertFrom-Json);State=$taskState}
}
function Write-SceneExit($Stream){
 $taskMeta=[Text.Encoding]::UTF8.GetBytes('{"sequence":1,"action":"exit","arguments":[],"source":null}')
 $taskHeader=[byte[]]::new(24);[Text.Encoding]::ASCII.GetBytes('DPDEV002').CopyTo($taskHeader,0);[BitConverter]::GetBytes([uint32]1).CopyTo($taskHeader,8);[BitConverter]::GetBytes($taskMeta.Length).CopyTo($taskHeader,12)
 $taskHasher=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
 try{foreach($taskPart in @($taskHeader,$taskMeta)){$taskHasher.AppendData($taskPart);$Stream.Write($taskPart)};$Stream.Write($taskHasher.GetHashAndReset());$Stream.Flush()}finally{$taskHasher.Dispose()}
}
function Start-SceneRunner([string]$Name,[string[]]$Extra){
 $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardInput=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
 foreach($taskArg in (@($taskProgram,'--development-runner','--cpu','--game-profile','joint18','--snapshot',$taskSnapshot,'--output',(Join-Path $taskOutput $Name),'--log-level','play')+$Extra)){$taskInfo.ArgumentList.Add($taskArg)}
 $taskInfo.Environment['DOTNET_MODIFIABLE_ASSEMBLIES']='debug'
 return [Diagnostics.Process]::Start($taskInfo)
}
try{
 $taskProcess=Start-SceneRunner 'infer' @();$taskErrors=$taskProcess.StandardError.ReadToEndAsync()
 try{
  $taskReady=Read-ScenePacket $taskProcess.StandardOutput.BaseStream
  if($taskReady.Reply.status-cne'ready'-or-not[Linq.Enumerable]::SequenceEqual[byte]($taskSaved,$taskReady.State)){throw 'Saved mode/Scene infer changed complete host.'}
  $taskState=($taskReady.Reply.entities.fields|Where-Object {$_.name -eq 'Controller.state'}).value|ConvertFrom-Json
  if(-not$taskState.sceneEditing-or$taskState.pendingCommands-ne1){throw 'Saved editable pending owner missing.'}
  $taskChecks.Add('omitted-scene-mode-infer-full-host');$taskChecks.Add('pending-fifo-owner-inspect')
  Write-SceneExit $taskProcess.StandardInput.BaseStream;$taskExit=Read-ScenePacket $taskProcess.StandardOutput.BaseStream
  if($taskExit.Reply.status-cne'ok'-or-not$taskProcess.WaitForExit(15000)-or$taskProcess.ExitCode-ne0){throw 'Runner close.'}
  $taskChecks.Add('separate-pid-normal-close');$taskSavedPid=$taskReady.Reply.processId
 }finally{if(-not$taskProcess.HasExited){$taskProcess.Kill($true)};$taskProcess.Dispose()}
 $taskProcess=Start-SceneRunner 'mismatch' @('--scene-editing','false');$taskErrors=$taskProcess.StandardError.ReadToEndAsync();$taskBytes=$taskProcess.StandardOutput.BaseStream.CopyToAsync([IO.Stream]::Null)
 try{if(-not$taskProcess.WaitForExit(15000)){throw 'Mismatch timeout.'};$taskBytes.GetAwaiter().GetResult()|Out-Null;$taskError=$taskErrors.GetAwaiter().GetResult();if($taskProcess.ExitCode-eq0-or-not$taskError.Contains('CONTROLLER_GAME_LAUNCH_SCENE_EDITING')){throw 'Explicit Scene mismatch was not rejected.'};$taskChecks.Add('explicit-scene-mismatch-before-ready')}
 finally{if(-not$taskProcess.HasExited){$taskProcess.Kill($true)};$taskProcess.Dispose()}
}catch{$taskFailure=$_.Exception.Message;[Console]::Error.WriteLine($taskFailure)}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=if($taskFailure){'failed'}else{'passed'};processId=$PID;restoredRunnerProcessId=$taskSavedPid;checks=$taskChecks.ToArray();failure=$taskFailure;scope='One CoreCLR SDK CPU restore and explicit Scene mismatch only. Does not repeat the numeric or GPU suites.'}|ConvertTo-Json -Depth 5)+[Environment]::NewLine)
if($taskFailure){exit 1}
Write-Output ('Scene Runner checks='+$taskChecks.Count)
