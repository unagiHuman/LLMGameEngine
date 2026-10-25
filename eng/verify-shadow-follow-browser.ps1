[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory,[int]$Port=8804,[int]$ExpectedChecks=52,[string]$GuiToolFailure='')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport))
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'-or(Test-Path -LiteralPath $OutputDirectory)){throw 'Verified consumer and new driver directory required'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskEvidence=Join-Path (Split-Path $OutputDirectory -Parent) 'browser'
if(Test-Path -LiteralPath $taskEvidence){throw 'Browser evidence directory exists'}
$taskRun=$taskReport.runs|Where-Object runtime -CEQ Wasm
$taskNode=(Get-Command node).Source;$taskChrome='C:/Program Files/Google/Chrome/Application/chrome.exe'
$taskProfile=Join-Path $OutputDirectory 'profile'
function Begin-TaskProcess([string]$Exe,[string[]]$Arguments){
 $start=[Diagnostics.ProcessStartInfo]::new($Exe);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in $Arguments){$start.ArgumentList.Add($arg)}
 $p=[Diagnostics.Process]::Start($start)
 return @{Process=$p;Out=$p.StandardOutput.ReadToEndAsync();Err=$p.StandardError.ReadToEndAsync()}
}
$taskServer=Begin-TaskProcess $taskNode @((Join-Path $taskReport.sdk 'tools/browser-host/preview.cjs'),(Join-Path $taskRun.product 'site'),$taskEvidence,[string]$Port)
$taskBrowser=$null;$taskPassed=$false
try{
 $ready=$false;for($i=0;$i-lt20;$i++){try{$null=Invoke-WebRequest ('http://127.0.0.1:'+$Port+'/publication.json') -TimeoutSec 1;$ready=$true;break}catch{Start-Sleep -Milliseconds 250}}
 if(-not$ready){throw 'Preview server unavailable'}
 $taskArguments=@('--headless=new',('--user-data-dir='+$taskProfile),'--no-first-run','--no-default-browser-check','--autoplay-policy=no-user-gesture-required','--window-size=1280,900',('http://127.0.0.1:'+$Port+'/?selfTest=1'))
 $taskBrowser=Begin-TaskProcess $taskChrome $taskArguments
 for($i=0;$i-lt120;$i++){
  $failure=@(Get-ChildItem -LiteralPath $taskEvidence -Filter '*browser-failure.json' -File);if($failure.Count){throw ([IO.File]::ReadAllText($failure[0].FullName))}
  $done=@(Get-ChildItem -LiteralPath $taskEvidence -Filter '*browser-disposed.json' -File)
  if($done.Count){$r=Get-Content -LiteralPath $done[0].FullName -Raw|ConvertFrom-Json;if($r.report.status-cne'passed'-or$r.report.scene.checks.Count-ne76-or$r.report.checks.Count-ne$ExpectedChecks-or$r.report.boundMaterial.sceneLightPixels.directional-lt10-or$r.report.boundMaterial.sceneLightPixels.point-lt10-or$r.report.boundMaterial.sceneLightPixels.spot-lt10-or$r.report.gpu.resources-ne0-or$r.report.audio.state-cne'closed'){throw 'Browser verification/disposal failed'};$taskPassed=$true;break}
  if($taskBrowser.Process.HasExited){throw 'Chrome exited before browser evidence'}
  Start-Sleep -Seconds 1
 }
 if(-not$taskPassed){throw 'Browser verification timeout'}
 [ordered]@{status='passed';browser='real Chrome headless';isolatedProfile=$true;physicalInput=$false;audioAutoplayPolicy='no-user-gesture-required (test profile only)';checks=$r.report.checks.Count;sceneChecks=$r.report.scene.checks.Count;chromeArguments=$taskArguments;gpuFinal=0;audioFinal='closed';toolFailure=$GuiToolFailure}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
}finally{
 # Only stop the processes started by this verifier. Never enumerate or close other Chrome sessions.
 foreach($taskJob in @($taskBrowser,$taskServer)){
  if($null-ne$taskJob){try{if(-not$taskJob.Process.HasExited){$taskJob.Process.Kill($true)};$taskJob.Process.WaitForExit();$taskStem=if($taskJob-eq$taskBrowser){'chrome'}else{'server'};[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskStem+'.stdout.log')),$taskJob.Out.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskStem+'.stderr.log')),$taskJob.Err.GetAwaiter().GetResult())}finally{$taskJob.Process.Dispose()}}
 }
}
