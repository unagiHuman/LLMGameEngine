#Requires -Version 7
$ErrorActionPreference='Stop';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage2';[IO.Directory]::CreateDirectory($out)|Out-Null
& node plans/engine-llm-api-discovery-stage2/analyze-codes.cjs | Set-Content -Encoding utf8 "$out/code-mentions.json"
if($LASTEXITCODE){exit $LASTEXITCODE};$r=Get-Content "$out/code-mentions.json" -Raw|ConvertFrom-Json;$r.ranking|Select-Object -First 30 code,count|Format-Table
