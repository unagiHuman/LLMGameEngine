$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$stage="$root/artifacts/engine-build-speed/stage3";$AuthoringDirectory="$stage/live-owned-fixture";New-Item -ItemType Directory -Path $AuthoringDirectory|Out-Null
$tokens=$null;$errors=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile("$work/eng/binary-sdk/dev-game.ps1",[ref]$tokens,[ref]$errors);if($errors.Count){throw ($errors|Out-String)}
$f=$ast.FindAll({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst]},$true)|Where-Object Name -CEQ 'Get-LiveOwnedScene';Invoke-Expression $f.Extent.Text
$p=Join-Path $AuthoringDirectory 'scene.json';$scene='{"camera":{"eye":[6,4,8]},"instances":[{"sourceEntityId":"sphere","meshId":"sphere","lodCrossfade":null}],"materials":[{"roughness":0.35}]}'
[IO.File]::WriteAllText($p,$scene);$a=Get-LiveOwnedScene;[IO.File]::WriteAllText($p,$scene.Replace('0.35','0.45'));$b=Get-LiveOwnedScene;if($a -cne $b){throw 'material incorrectly treated as live owned'}
[IO.File]::WriteAllText($p,$scene.Replace('[6,4,8]','[7,4,8]'));$c=Get-LiveOwnedScene;if($a -ceq $c){throw 'camera change not detected'}
[IO.File]::WriteAllText($p,$scene.Replace('"meshId":"sphere"','"meshId":"sphere-low"'));$d=Get-LiveOwnedScene;if($a -ceq $d){throw 'sphere LOD change not detected'}
@{material='candidate';camera='rebuild-required';sphereLod='rebuild-required'}|ConvertTo-Json|Set-Content "$stage/live-owned-result.json"
