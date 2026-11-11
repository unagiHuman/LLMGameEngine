#Requires -Version 7
$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$stage=Join-Path $root 'artifacts/engine-build-speed/stage1'
$sdk=Join-Path $root 'artifacts/engine-sdk/builds/20261110-195252-e4fba5d/EngineSdk';$dotnet=Join-Path $root 'artifacts/worktrees/engine-iteration/.tools/dotnet/dotnet.exe'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$p=Start-Process -FilePath 'pwsh' -ArgumentList @('-NoProfile','-File',(Join-Path $sdk 'cook-game.ps1'),'-Project',(Join-Path $root 'artifacts/bs1-new'),'-OutputDirectory',(Join-Path $stage 'new-run/slang-trace'),'-AuthoringDirectory',(Join-Path $stage 'new-run/shader.render.work/authoring'),'-Dotnet',$dotnet,'-NoShaderCache') -NoNewWindow -RedirectStandardOutput (Join-Path $stage 'trace-new-cook.stdout.log') -RedirectStandardError (Join-Path $stage 'trace-new-cook.stderr.log') -PassThru
$seen=@{};$active=@{}
while(-not $p.HasExited){
  $now=[DateTime]::UtcNow.ToString('o');$live=@(Get-Process -Name 'slangc' -ErrorAction SilentlyContinue);$ids=@{}
  foreach($proc in $live){$ids[$proc.Id]=$true;if(-not $seen.ContainsKey($proc.Id)){$info=Get-CimInstance Win32_Process -Filter "ProcessId=$($proc.Id)" -ErrorAction SilentlyContinue;$seen[$proc.Id]=$true;$active[$proc.Id]=[ordered]@{pid=$proc.Id;observedStartUtc=$now;observedEndUtc=$now;command=if($info){$info.CommandLine}else{$null}}}elseif($active.ContainsKey($proc.Id)){$active[$proc.Id].observedEndUtc=$now}}
  foreach($id in @($active.Keys)){if(-not $ids.ContainsKey($id)){$active[$id]|ConvertTo-Json -Compress|Add-Content (Join-Path $stage 'new-slang-processes.jsonl') -Encoding utf8;$active.Remove($id)}}
  Start-Sleep -Milliseconds 200;$p.Refresh()
}
foreach($id in @($active.Keys)){$active[$id]|ConvertTo-Json -Compress|Add-Content (Join-Path $stage 'new-slang-processes.jsonl') -Encoding utf8}
$p.WaitForExit();exit $p.ExitCode
