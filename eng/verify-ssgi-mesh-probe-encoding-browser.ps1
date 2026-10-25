[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$EncodingDirectory,[int]$Port=8833)
$ErrorActionPreference='Stop';. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$taskOutput=[IO.Path]::GetFullPath($EncodingDirectory)
$taskWasm=$taskReport.runs|Where-Object runtime -CEQ Wasm;$taskSite=Join-Path $taskOutput 'site';if(Test-Path $taskSite){throw 'New encoding site required'};$null=[IO.Directory]::CreateDirectory($taskSite)
foreach($name in @('engine','shaders')){Copy-Item -LiteralPath (Join-Path $taskWasm.product ('site/'+$name)) -Destination (Join-Path $taskSite $name) -Recurse}
foreach($name in @('Radiance','DiffuseIrradianceOverPi')){$null=[IO.Directory]::CreateDirectory((Join-Path $taskSite $name));Copy-Item -LiteralPath (Join-Path $taskOutput ($name+'/cooked')) -Destination (Join-Path $taskSite ($name+'/cooked')) -Recurse}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-ssgi-mesh-probe-encoding.mjs') -Destination (Join-Path $taskSite 'main.mjs')
[IO.File]::WriteAllText((Join-Path $taskSite 'index.html'),'<!doctype html><meta charset="utf-8"><canvas width="256" height="144"></canvas><pre id="report"></pre><script type="module" src="main.mjs"></script>')
[IO.File]::WriteAllText((Join-Path $taskSite 'publication.json'),'{"contract":"ssgi-probe-encoding-gpu-fixture"}')
function Start-Own([string]$exe,[string[]]$arguments){$s=[Diagnostics.ProcessStartInfo]::new($exe);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($a in $arguments){$s.ArgumentList.Add($a)};$p=[Diagnostics.Process]::Start($s);return @{Process=$p;Out=$p.StandardOutput.ReadToEndAsync();Err=$p.StandardError.ReadToEndAsync()}}
$server=$null;$browser=$null;$taskProfile=Join-Path $taskOutput 'browser-profile';$url='http://127.0.0.1:'+$Port+'/'
try{
 $server=Start-Own (Get-Command node).Source @((Join-Path $PSScriptRoot 'preview-ssgi-mesh-probe.cjs'),$taskSite,(Join-Path $taskOutput 'browser-evidence'),[string]$Port)
 for($i=0;$i-lt30;$i++){try{$null=Invoke-RestMethod ($url+'publication.json') -TimeoutSec 1;break}catch{Start-Sleep -Milliseconds 200}}
 $browser=Start-Own 'C:/Program Files/Google/Chrome/Application/chrome.exe' @('--headless=new','--remote-debugging-port=0',('--user-data-dir='+$taskProfile),'--no-first-run','--no-default-browser-check',$url)
 for($i=0;$i-lt40-and-not(Test-Path (Join-Path $taskProfile 'DevToolsActivePort'));$i++){Start-Sleep -Milliseconds 250}
 & node (Join-Path $PSScriptRoot 'verify-ssgi-mesh-probe-encoding-browser.cjs') $taskProfile $url (Join-Path $taskOutput 'browser.json')
 if($LASTEXITCODE-ne0){throw 'Encoding browser GPU verification failed'}
}finally{foreach($job in @($browser,$server)){if($job){try{if(-not$job.Process.HasExited){$job.Process.Kill($true)};$job.Process.WaitForExit();$name=if($job-eq$browser){'chrome'}else{'server'};[IO.File]::WriteAllText((Join-Path $taskOutput ($name+'.stdout.log')),$job.Out.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($name+'.stderr.log')),$job.Err.GetAwaiter().GetResult())}finally{$job.Process.Dispose()}}}}
