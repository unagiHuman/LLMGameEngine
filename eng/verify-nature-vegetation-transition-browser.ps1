[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory,[int]$Port=8847,[int]$ExpectedChecks=18,[string]$GuiToolFailure='',[string]$PreviewScript='',[string]$DiagnosticSiteDirectory='')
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
if(-not$PreviewScript){$PreviewScript=Join-Path $PSScriptRoot 'preview-ssgi-mesh-probe.cjs'}
$taskSite=if($DiagnosticSiteDirectory){[IO.Path]::GetFullPath($DiagnosticSiteDirectory)}else{Join-Path $taskRun.product 'site'}
$taskServer=Begin-TaskProcess $taskNode @($PreviewScript,$taskSite,$taskEvidence,[string]$Port)
$taskBrowser=$null;$taskPassed=$false
try{
 $taskExpectedSdk=(Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()
 $ready=$false;for($i=0;$i-lt20;$i++){try{$taskPublication=Invoke-RestMethod ('http://127.0.0.1:'+$Port+'/publication.json') -TimeoutSec 1;if($taskPublication.sdkManifestSha256-cne$taskExpectedSdk-or$taskPublication.gameName-cne'SurfaceGame'){throw 'Preview product mismatch'};$ready=$true;break}catch{Start-Sleep -Milliseconds 250}}
 if(-not$ready){throw 'Preview server unavailable'}
 $taskUrl='http://127.0.0.1:'+$Port+'/'
 $taskArguments=@('--headless=new','--remote-debugging-port=0',('--user-data-dir='+$taskProfile),'--no-first-run','--no-default-browser-check','--autoplay-policy=no-user-gesture-required','--window-size=1280,900',$taskUrl)
 $taskBrowser=Begin-TaskProcess $taskChrome $taskArguments
 for($i=0;$i-lt40-and-not(Test-Path -LiteralPath (Join-Path $taskProfile 'DevToolsActivePort'));$i++){Start-Sleep -Milliseconds 250}
 & $taskNode (Join-Path $PSScriptRoot 'probe-lod-browser-gpu.cjs') $taskProfile $taskUrl (Join-Path $OutputDirectory 'gpu-adapter.json')
 if($LASTEXITCODE-ne0){throw 'Actual browser GPU probe failed'}
 & $taskNode (Join-Path $PSScriptRoot 'start-nature-vegetation-transition-browser-checks.cjs') $taskProfile $taskUrl (Join-Path $OutputDirectory 'trusted-startup.json')
 if($LASTEXITCODE-ne0){throw 'Trusted browser startup / verification failed'}
 for($i=0;$i-lt300;$i++){
  if($i%15-eq0){$taskState=& $taskNode (Join-Path $PSScriptRoot 'probe-ssgi-mesh-probe-browser-state.cjs') $taskProfile $taskUrl (Join-Path $OutputDirectory 'initialization-failure.json');if($LASTEXITCODE-eq0-and$taskState-ceq'failed'){throw 'Browser reported initialization/draw failure; see initialization-failure.json'}}
  $failure=@(Get-ChildItem -LiteralPath $taskEvidence -Filter '*browser-failure.json' -File);if($failure.Count){throw ([IO.File]::ReadAllText($failure[0].FullName))}
  $done=@(Get-ChildItem -LiteralPath $taskEvidence -Filter '*browser-disposed.json' -File)
  if($done.Count){$r=Get-Content -LiteralPath $done[0].FullName -Raw|ConvertFrom-Json;if($r.report.status-cne'passed'-or$r.report.scene.checks.Count-ne53-or$r.report.checks.Count-ne$ExpectedChecks-or$r.report.gpu.resources-ne0-or$r.report.audio.state-cne'closed'){throw 'Browser verification/disposal failed'};$taskPassed=$true;break}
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
