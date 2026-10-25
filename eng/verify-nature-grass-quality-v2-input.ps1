[CmdletBinding()]param([Parameter(Mandatory)][string]$OutputDirectory,[int]$Port=8858,[string]$ConsumerReport='artifacts/instant-game-nature-grass-quality-v2-20261025/consumer-webfix/report.json',[string]$DiagnosticSiteDirectory='')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(-not$OutputDirectory.StartsWith((Join-Path $taskRoot 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $OutputDirectory)){throw 'New workspace artifact directory required'}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskReportPath=if([IO.Path]::IsPathRooted($ConsumerReport)){[IO.Path]::GetFullPath($ConsumerReport)}else{Join-Path $taskRoot $ConsumerReport};$taskReport=Read-SdkConsumerReport $taskReportPath
if($taskReport.status-cne'passed'){throw 'Verified consumer required'}
$taskWasm=$taskReport.runs|Where-Object runtime -CEQ Wasm;$taskNode=(Get-Command node).Source;$taskProfile=Join-Path $OutputDirectory 'profile';$taskEvidence=Join-Path $OutputDirectory 'evidence'
function Begin-TaskProcess([string]$Exe,[string[]]$Arguments){$start=[Diagnostics.ProcessStartInfo]::new($Exe);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true;foreach($arg in $Arguments){$start.ArgumentList.Add($arg)};$p=[Diagnostics.Process]::Start($start);@{Process=$p;Out=$p.StandardOutput.ReadToEndAsync();Err=$p.StandardError.ReadToEndAsync()}}
$taskServer=$null;$taskBrowser=$null
try{
 $taskSite=if($DiagnosticSiteDirectory){[IO.Path]::GetFullPath($DiagnosticSiteDirectory)}else{Join-Path $taskWasm.product 'site'}
 $taskServer=Begin-TaskProcess $taskNode @((Join-Path $taskReport.sdk 'tools/browser-host/preview.cjs'),$taskSite,$taskEvidence,[string]$Port)
 $taskReady=$false;$taskExpected=(Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()
 for($i=0;$i-lt20;$i++){try{$taskPub=Invoke-RestMethod ('http://127.0.0.1:'+$Port+'/publication.json') -TimeoutSec 1;if($taskPub.sdkManifestSha256-cne$taskExpected){throw 'SDK pin mismatch'};$taskReady=$true;break}catch{Start-Sleep -Milliseconds 250}}
 if(-not$taskReady){throw 'Own preview did not start'}
 $taskUrl='http://127.0.0.1:'+$Port+'/'
 $taskBrowser=Begin-TaskProcess 'C:/Program Files/Google/Chrome/Application/chrome.exe' @('--headless=new','--remote-debugging-port=0',('--user-data-dir='+$taskProfile),'--no-first-run','--no-default-browser-check','--window-size=1280,1300',$taskUrl)
 for($i=0;$i-lt40-and-not(Test-Path -LiteralPath (Join-Path $taskProfile 'DevToolsActivePort'));$i++){Start-Sleep -Milliseconds 250}
 & $taskNode (Join-Path $PSScriptRoot 'verify-nature-grass-quality-v2-input.cjs') $taskProfile $taskUrl $OutputDirectory $taskEvidence
 if($LASTEXITCODE-ne0){throw 'Trusted browser input check failed'}
 [ordered]@{status='passed';sdkManifestSha256=$taskExpected;sdk=$taskReport.sdk;site=$taskSite;url=$taskUrl;sourcesAbsent=(-not(Test-Path -LiteralPath (Join-Path $taskReport.sdk 'sources')));engineAndGameCodeChanged=[bool]$DiagnosticSiteDirectory;input='Chrome DevTools Input / browser-generated isTrusted events';physicalDevice=$false}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'run.json') -Encoding utf8
}finally{
 foreach($taskJob in @($taskBrowser,$taskServer)){if($null-ne$taskJob){try{if(-not$taskJob.Process.HasExited){$taskJob.Process.Kill($true)};$taskJob.Process.WaitForExit();$taskStem=if($taskJob-eq$taskBrowser){'chrome'}else{'server'};[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskStem+'.stdout.log')),$taskJob.Out.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskStem+'.stderr.log')),$taskJob.Err.GetAwaiter().GetResult())}finally{$taskJob.Process.Dispose()}}}
 if(Test-Path -LiteralPath $taskProfile){
  $taskPath=[IO.Path]::GetFullPath($taskProfile);if(-not$taskPath.StartsWith($OutputDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Profile cleanup scope changed'}
  for($taskAncestor=$taskPath;$taskAncestor-and$taskAncestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected cleanup ancestor'}}
  $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force);if(@($taskItems|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected profile child'}
  for($taskClosing=0;$taskClosing-lt20;$taskClosing++){$taskHolders=@(Get-CimInstance Win32_Process|Where-Object { $_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0 });if(-not$taskHolders.Count){break};Start-Sleep -Milliseconds 250};if($taskHolders.Count){throw 'Own profile still in use after bounded process exit wait'}
  $taskBytes=($taskItems|Where-Object {-not$_.PSIsContainer}|Measure-Object Length -Sum).Sum;Remove-Item -LiteralPath $taskPath -Recurse -Force
  [ordered]@{status='deleted';path=$taskPath;logicalBytes=$taskBytes}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'profile-cleanup.json') -Encoding utf8
 }
}
