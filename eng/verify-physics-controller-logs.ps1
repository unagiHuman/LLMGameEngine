#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ProgramPath,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not(Test-Path -LiteralPath $taskProgram)-or-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a built Sample/SDK9 program and a new output directory inside this checkout.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskChecks=[Collections.Generic.List[object]]::new()
$taskRuns=[Collections.Generic.List[object]]::new()
$taskFailure=$null
function Check-Log([string]$Name,[bool]$Condition){$taskChecks.Add([ordered]@{name=$Name;passed=$Condition});if(-not$Condition){throw $Name}}
function Read-LogBytes([IO.Stream]$Stream,[int]$Length){
 $taskBytes=[byte[]]::new($Length);$taskOffset=0
 while($taskOffset-lt$Length){$taskRead=$Stream.Read($taskBytes,$taskOffset,$Length-$taskOffset);if($taskRead-le0){throw 'Unexpected runner EOF.'};$taskOffset+=$taskRead}
 return ,$taskBytes
}
function Read-LogPacket([IO.Stream]$Stream){
 $taskHeader=Read-LogBytes $Stream 24
 if([Text.Encoding]::ASCII.GetString($taskHeader,0,8)-cne'DPDEV002'-or[BitConverter]::ToUInt32($taskHeader,8)-ne2){throw 'Invalid runner packet.'}
 $taskMetaLength=[BitConverter]::ToInt32($taskHeader,12);$taskStateLength=[BitConverter]::ToInt32($taskHeader,16);$taskImageLength=[BitConverter]::ToInt32($taskHeader,20)
 if($taskMetaLength-lt1-or$taskMetaLength-gt524288-or$taskStateLength-lt0-or$taskStateLength-gt67108864-or$taskImageLength-ne0){throw 'Invalid CPU packet size.'}
 $taskMetadata=Read-LogBytes $Stream $taskMetaLength;$taskState=Read-LogBytes $Stream $taskStateLength;$taskHash=Read-LogBytes $Stream 32
 $taskMemory=[IO.MemoryStream]::new()
 try{$taskMemory.Write($taskHeader,0,$taskHeader.Length);$taskMemory.Write($taskMetadata,0,$taskMetadata.Length);$taskMemory.Write($taskState,0,$taskState.Length);$taskActual=[Security.Cryptography.SHA256]::HashData($taskMemory.ToArray())}finally{$taskMemory.Dispose()}
 if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskActual,$taskHash)){throw 'Runner packet hash mismatch.'}
 $taskReply=[Text.Encoding]::UTF8.GetString($taskMetadata)|ConvertFrom-Json
 $taskStateHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskState))
 if($taskStateHash-cne$taskReply.saveSha256){throw 'Runner checkpoint hash mismatch.'}
 return [pscustomobject]@{reply=$taskReply;state=$taskState;hash=$taskStateHash}
}
function Send-LogPacket([Diagnostics.Process]$Process,[int]$Sequence,[string]$Action,[string[]]$Arguments){
 $taskRequestArguments=[string[]]@();if($null-ne$Arguments){$taskRequestArguments=$Arguments}
 $taskMetadata=[Text.Encoding]::UTF8.GetBytes(([ordered]@{sequence=$Sequence;action=$Action;arguments=$taskRequestArguments;source=$null}|ConvertTo-Json -Compress))
 $taskHeader=[byte[]]::new(24);[Text.Encoding]::ASCII.GetBytes('DPDEV002').CopyTo($taskHeader,0);[BitConverter]::GetBytes([uint32]1).CopyTo($taskHeader,8);[BitConverter]::GetBytes($taskMetadata.Length).CopyTo($taskHeader,12)
 $taskMemory=[IO.MemoryStream]::new()
 try{$taskMemory.Write($taskHeader,0,$taskHeader.Length);$taskMemory.Write($taskMetadata,0,$taskMetadata.Length);$taskPayload=$taskMemory.ToArray()}finally{$taskMemory.Dispose()}
 $taskHash=[Security.Cryptography.SHA256]::HashData($taskPayload)
 $Process.StandardInput.BaseStream.Write($taskPayload,0,$taskPayload.Length);$Process.StandardInput.BaseStream.Write($taskHash,0,$taskHash.Length);$Process.StandardInput.BaseStream.Flush()
 $taskPacket=Read-LogPacket $Process.StandardOutput.BaseStream
 Check-Log ('reply-sequence-'+$Action+'-'+$Sequence) ($taskPacket.reply.sequence-eq$Sequence-and$taskPacket.reply.processId-eq$Process.Id)
 return $taskPacket
}
function Run-Log([string]$Name,[string]$Level,[string]$Snapshot){
 $taskRunOutput=Join-Path $taskOutput $Name
 $taskStart=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
 $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot;$taskStart.RedirectStandardInput=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
 $taskStart.Environment['DOTNET_MODIFIABLE_ASSEMBLIES']='debug'
 foreach($taskArgument in @($taskProgram,'--development-runner','--cpu','--game-profile','joint18','--stabilized','true','--output',$taskRunOutput)){$taskStart.ArgumentList.Add($taskArgument)}
 if($Level){$taskStart.ArgumentList.Add('--log-level');$taskStart.ArgumentList.Add($Level)}
 if($Snapshot){$taskStart.ArgumentList.Add('--snapshot');$taskStart.ArgumentList.Add($Snapshot)}
 $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskError=$taskProcess.StandardError.ReadToEndAsync()
 try{
  $taskPacket=Read-LogPacket $taskProcess.StandardOutput.BaseStream
  Check-Log ($Name+'-ready') ($taskPacket.reply.status-ceq'ready'-and$taskPacket.reply.processId-eq$taskProcess.Id)
  $taskSequence=0
  if(-not$Snapshot){
   foreach($taskAction in @('right','step','input','step','pause')){
    $taskBefore=$taskPacket.hash;$taskSequence++;$taskArguments=if($taskAction-ceq'input'){@('invalid')}else{@()}
    $taskPacket=Send-LogPacket $taskProcess $taskSequence $taskAction $taskArguments
    if($taskAction-ceq'input'){Check-Log ($Name+'-rejected-held') ($taskPacket.reply.status-ceq'rejected'-and$taskPacket.hash-ceq$taskBefore)}
    else{Check-Log ($Name+'-'+$taskAction+'-accepted-'+$taskSequence) ($taskPacket.reply.status-ceq'ok')}
   }
  }
  $taskSequence++;$taskPacket=Send-LogPacket $taskProcess $taskSequence 'exit' @()
  Check-Log ($Name+'-exit-accepted') ($taskPacket.reply.status-ceq'ok')
  $taskProcess.StandardInput.Close()
  if(-not$taskProcess.WaitForExit(15000)){throw 'Runner exit timeout.'}
  $taskStderr=$taskError.GetAwaiter().GetResult()
  Check-Log ($Name+'-normal-exit') ($taskProcess.ExitCode-eq0-and$taskStderr.Length-eq0)
  $taskExit=Get-Content -LiteralPath (Join-Path $taskRunOutput 'exit.json') -Raw|ConvertFrom-Json
  Check-Log ($Name+'-exit-report') ($taskExit.status-ceq'passed')
  $taskCheckpoint=Join-Path $taskRunOutput 'last-checkpoint.devhost'
  Check-Log ($Name+'-checkpoint') ([Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($taskCheckpoint),$taskPacket.state))
  $taskExpected=if($Level){$Level}else{'test'};$taskOperations=Join-Path $taskRunOutput 'operations'
  if($taskExpected-ceq'play'){Check-Log ($Name+'-no-operation-log') (-not(Test-Path -LiteralPath $taskOperations))}
  elseif($taskExpected-ceq'test'){
   $taskLines=@(Get-Content -LiteralPath (Join-Path $taskOperations 'test.ndjson'))
   Check-Log ($Name+'-compact-only') (@(Get-ChildItem -LiteralPath $taskOperations -File).Count-eq1-and$taskLines.Count-eq$taskSequence)
  }else{Check-Log ($Name+'-complete-packets') (@(Get-ChildItem -LiteralPath $taskOperations -Filter '*.packet' -File).Count-eq$taskSequence)}
  $taskRuns.Add([ordered]@{name=$Name;logLevel=$taskExpected;processId=$taskProcess.Id;tick=$taskPacket.reply.tick;saveSha256=$taskPacket.hash;checkpointBytes=$taskPacket.state.Length})
  return [pscustomobject]@{state=$taskPacket.state;checkpoint=$taskCheckpoint;processId=$taskProcess.Id}
 }finally{if(-not$taskProcess.HasExited){$taskProcess.Kill($true);$taskProcess.WaitForExit(10000)|Out-Null};$taskProcess.Dispose()}
}
try{
 $taskBaseline=$null
 foreach($taskLevel in @('play','test','detailed','')){
  $taskName=if($taskLevel){$taskLevel}else{'default'};$taskResult=Run-Log $taskName $taskLevel ''
  if($null-eq$taskBaseline){$taskBaseline=$taskResult}else{Check-Log ($taskName+'-complete-save-equal') ([Linq.Enumerable]::SequenceEqual[byte]($taskBaseline.state,$taskResult.state))}
 }
 $taskRestart=Run-Log 'restart-play' 'play' $taskBaseline.checkpoint
 Check-Log 'restart-new-pid' ($taskRestart.processId-ne$taskBaseline.processId)
 Check-Log 'restart-complete-save-equal' ([Linq.Enumerable]::SequenceEqual[byte]($taskBaseline.state,$taskRestart.state))
}catch{$taskFailure=$_.Exception.ToString();Write-Error -Message $taskFailure -ErrorAction Continue}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});checks=$taskChecks.Count;runs=$taskRuns;results=$taskChecks;failure=$taskFailure;scope='CoreCLR Sample or generated SDK9 real CPU Runner; no GPU, Console UI, Native game or full physics matrix.'}|ConvertTo-Json -Depth 8))
if($taskFailure){exit 1}
Write-Output ('Controller logging passed: '+$taskChecks.Count+' checks.')
