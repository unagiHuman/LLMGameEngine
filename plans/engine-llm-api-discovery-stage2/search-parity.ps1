#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk';$fallback=Join-Path $work 'artifacts/api-stage2-full-index'
if(Test-Path $fallback){throw 'Use a new fallback directory'}
[IO.Directory]::CreateDirectory("$fallback/docs")|Out-Null
Copy-Item "$sdk/find-api.ps1" "$fallback/find-api.ps1"
Copy-Item "$sdk/docs/api-index.json" "$fallback/docs/api-index.json"
$cases=@(
 @('-Type','Engine.Rendering.ForwardCamera','-Member','Create','-Json'),
 @('-Type','Engine.Rendering.ForwardCamera','-Member','RenderDirectionalShadow','-Json'),
 @('-Type','.*Camera.*','-Regex','-Limit','4','-MaxMembers','10','-Json'),
 @('-Member','Capture','-Limit','4','-MaxMembers','10','-Json'),
 @('-Category','Templates','-Json'),
 @('-Code','GAME_RUN_KEYS','-Limit','4','-MaxMembers','10','-Json')
)
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage2'
$i=0;foreach($query in $cases){
 $i++;$before="$out/parity-$i-full.json";$after="$out/parity-$i-split.json"
 & pwsh -NoProfile -File "$fallback/find-api.ps1" @query > $before;$beforeCode=$LASTEXITCODE
 & pwsh -NoProfile -File "$sdk/find-api.ps1" @query > $after;$afterCode=$LASTEXITCODE
 if($beforeCode -ne $afterCode){throw "Exit code mismatch for case $i"}
 $a=Get-Content $before -Raw|ConvertFrom-Json;$b=Get-Content $after -Raw|ConvertFrom-Json
 if((ConvertTo-Json -InputObject $a -Depth 30 -Compress) -cne (ConvertTo-Json -InputObject $b -Depth 30 -Compress)){throw "Result mismatch for case $i"}
 Write-Output "PASS parity $i exit=$beforeCode $($query -join ' ')"
}
