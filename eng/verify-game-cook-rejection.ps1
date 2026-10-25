[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$taskRun=$taskReport.runs|Where-Object runtime -CEQ 'CoreCLR'
if(Test-Path -LiteralPath $OutputDirectory){throw 'Output exists'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskOriginal=Join-Path $taskRun.product 'render/reload.json';$taskBefore=(Get-FileHash -LiteralPath $taskOriginal).Hash
$taskInput=Join-Path $OutputDirectory 'unsupported';$null=[IO.Directory]::CreateDirectory($taskInput)
$taskPlan=Get-Content -LiteralPath (Join-Path $taskRun.product 'render/plan.json') -Raw|ConvertFrom-Json;$taskPlan.passes[1].kind='not-a-pass'
$taskPlan|ConvertTo-Json -Depth 100 -Compress|Set-Content -LiteralPath (Join-Path $taskInput 'plan.json') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $taskRun.product 'render/scene.json') -Destination $taskInput
$taskStart=[Diagnostics.ProcessStartInfo]::new((Get-Command pwsh).Source);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
foreach($taskArg in @('-NoProfile','-File',(Join-Path $taskReport.sdk 'cook-game.ps1'),'-Project',$taskRun.game,'-AuthoringDirectory',$taskInput,'-OutputDirectory',(Join-Path $OutputDirectory 'rejected-products'),'-Dotnet',(Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))){$taskStart.ArgumentList.Add($taskArg)}
$taskProcess=[Diagnostics.Process]::Start($taskStart)
try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $OutputDirectory 'stdout.log'),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $OutputDirectory 'stderr.log'),$taskErr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
if($taskCode-eq0-or(Test-Path -LiteralPath (Join-Path $OutputDirectory 'rejected-products/reload.json'))-or(Get-FileHash -LiteralPath $taskOriginal).Hash-cne$taskBefore){throw 'Cook rejection did not preserve accepted products'}
[ordered]@{status='passed';exitCode=$taskCode;publishedRejectedGeneration=$false;acceptedReceiptUnchanged=$true;acceptedReceiptSha256=$taskBefore.ToLowerInvariant();scope='Actual source-free SDK Cook rejects an invalid public Plan before publishing a generation; previous accepted products stay unchanged.'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
