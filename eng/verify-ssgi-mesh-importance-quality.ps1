[CmdletBinding()]param([Parameter(Mandatory)][string]$FixtureDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[int]$Port=8836)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskBaseline=Read-SdkConsumerReport (Join-Path $taskRoot 'artifacts/instant-game-ssgi-mesh-probe-20261023/consumer-v2/report.json');$taskWasm=$taskBaseline.runs|Where-Object runtime -CEQ Wasm
$FixtureDirectory=[IO.Path]::GetFullPath($FixtureDirectory);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path $OutputDirectory){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskSite=Join-Path $OutputDirectory 'site';$null=[IO.Directory]::CreateDirectory($taskSite)
foreach($taskName in @('engine','shaders')){Copy-Item -LiteralPath (Join-Path $taskWasm.product ('site/'+$taskName)) -Destination (Join-Path $taskSite $taskName) -Recurse}
foreach($taskName in @('reference','candidate','reference-proof','candidate-proof','overlap-proof')){$null=[IO.Directory]::CreateDirectory((Join-Path $taskSite $taskName));Copy-Item -LiteralPath (Join-Path $FixtureDirectory ($taskName+'/cooked')) -Destination (Join-Path $taskSite ($taskName+'/cooked')) -Recurse}
foreach($taskName in @('oracle.json','views.json')){Copy-Item -LiteralPath (Join-Path $FixtureDirectory $taskName) -Destination $taskSite}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-ssgi-mesh-importance-quality.mjs') -Destination (Join-Path $taskSite 'main.mjs')
[IO.File]::WriteAllText((Join-Path $taskSite 'index.html'),'<!doctype html><canvas width="640" height="360"></canvas><pre id="report"></pre><script type="module" src="main.mjs"></script>');[IO.File]::WriteAllText((Join-Path $taskSite 'publication.json'),'{"contract":"ssgi-mesh-importance-quality"}')
function Start-Own([string]$exe,[string[]]$arguments){$s=[Diagnostics.ProcessStartInfo]::new($exe);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($a in $arguments){$s.ArgumentList.Add($a)};$p=[Diagnostics.Process]::Start($s);return @{Process=$p;Out=$p.StandardOutput.ReadToEndAsync();Err=$p.StandardError.ReadToEndAsync()}}
$server=$null;$browser=$null;$taskProfile=Join-Path $OutputDirectory 'profile';$url='http://127.0.0.1:'+$Port+'/'
try{
 $server=Start-Own (Get-Command node).Source @((Join-Path $PSScriptRoot 'preview-ssgi-mesh-probe.cjs'),$taskSite,(Join-Path $OutputDirectory 'evidence'),[string]$Port)
 for($i=0;$i-lt30;$i++){try{$null=Invoke-RestMethod ($url+'publication.json') -TimeoutSec 1;break}catch{Start-Sleep -Milliseconds 200}}
 $browser=Start-Own 'C:/Program Files/Google/Chrome/Application/chrome.exe' @('--headless=new','--remote-debugging-port=0',('--user-data-dir='+$taskProfile),'--no-first-run','--no-default-browser-check',$url)
 for($i=0;$i-lt40-and-not(Test-Path (Join-Path $taskProfile 'DevToolsActivePort'));$i++){Start-Sleep -Milliseconds 250}
 & node (Join-Path $PSScriptRoot 'verify-ssgi-mesh-importance-quality.cjs') $taskProfile $url (Join-Path $OutputDirectory 'report.json');if($LASTEXITCODE-ne0){throw 'Quality browser GPU verification failed'}
}finally{foreach($job in @($browser,$server)){if($job){try{if(-not$job.Process.HasExited){$job.Process.Kill($true)};$job.Process.WaitForExit();$name=if($job-eq$browser){'chrome'}else{'server'};[IO.File]::WriteAllText((Join-Path $OutputDirectory ($name+'.stdout.log')),$job.Out.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $OutputDirectory ($name+'.stderr.log')),$job.Err.GetAwaiter().GetResult())}finally{$job.Process.Dispose()}}}}
