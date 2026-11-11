$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$stage="$root/artifacts/engine-build-speed/stage3";$sdk="$root/artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk";$dotnet="$root/artifacts/worktrees/engine-iteration/.tools/dotnet/dotnet.exe"
$control="$stage/restart-control";$run="$stage/restart-run";$fixture="$stage/restart-fixture.json";New-Item -ItemType Directory -Path $control|Out-Null
@{tick=40;yaw=-0.2;pitch=-0.1;eye=@(6,4,8);localLights=$false;castShadows=$false;polished=$false;forceDetail=$true;crossfadeLod=$false}|ConvertTo-Json -Compress|Set-Content -LiteralPath $fixture
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$dotnet;$start.UseShellExecute=$false
foreach($a in @("$stage/session-two/product-00001/StageThree.dll",'--window',"$sdk/shaders",$run,'--dev-control',$control,'--dev-generation',"$stage/session-two/product-00001.render",'--resume',$fixture)){$null=$start.ArgumentList.Add($a)}
$p=[Diagnostics.Process]::Start($start)
try{
  $req=@{id='stop';kind='stop';generation='';capture=''}|ConvertTo-Json -Compress;[IO.File]::WriteAllText("$control/request.tmp",$req);[IO.File]::Move("$control/request.tmp","$control/request.json")
  if(-not $p.WaitForExit(60000)){throw 'restart host timeout'};if($p.ExitCode -ne 0){throw "restart host exit $($p.ExitCode)"}
  $v=Get-Content -LiteralPath "$run/restart.json" -Raw|ConvertFrom-Json
  if($v.tick -lt 40 -or $v.yaw -ne -0.2 -or $v.pitch -ne -0.1 -or $v.localLights -ne $false -or $v.castShadows -ne $false -or $v.polished -ne $false -or $v.forceDetail -ne $true -or $v.crossfadeLod -ne $false){throw 'restart state differs'}
  @{status='passed';restored=$v}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath "$stage/restart-state-result.json"
}finally{if(-not $p.HasExited){Write-Warning 'waiting for host before GPU lock release';$p.WaitForExit()}}
