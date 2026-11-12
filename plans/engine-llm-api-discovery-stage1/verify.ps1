#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/api-discovery-sdk';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage1';$index=Get-Content "$sdk/docs/api-index.json" -Raw|ConvertFrom-Json
& node eng/api-discovery-inventory.cjs verify;if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs sdk-check $sdk;if($LASTEXITCODE){exit $LASTEXITCODE}
$allow=@(Get-Content eng/api-discovery-existing-unindexed.json -Raw|ConvertFrom-Json);if($allow.Count -lt 2){throw 'Expected existing unindexed candidates'}
$negative=Join-Path $out 'negative-allowlist.json';[IO.File]::WriteAllText($negative,(ConvertTo-Json -InputObject @($allow|Select-Object -Skip 1)))
$negativeLog=Join-Path $out 'coverage-negative.log';& node eng/api-discovery-inventory.cjs verify $negative *> $negativeLog
if($LASTEXITCODE -eq 0 -or (Get-Content $negativeLog -Raw) -notmatch [regex]::Escape($allow[0])){throw 'Coverage negative did not identify the existing code'}
Write-Output "PASS coverage negative: $($allow[0])"
$payload=@(Get-ChildItem $sdk -Filter 'Engine.*.dll' -File -Recurse|Select-Object -ExpandProperty BaseName -Unique|Sort-Object)
$projects=@(Get-Content eng/api-discovery-sdk-projects.json -Raw|ConvertFrom-Json|Sort-Object)
$difference=@(Compare-Object $payload $projects);if($difference.Count){$difference|Format-Table;throw 'SDK payload project list differs from inventory classification'}
$newCodes=@('CAMERA_LIGHT_INVALID','CAMERA_JITTER_INPUT','RENDER_SHADOW_LIGHT','RENDER_SHADOW_SIZE','RENDER_SHADOW_SAMPLING','RENDER_SHADOW_FILTER','RENDER_SHADOW_DIRECTION','RENDER_SHADOW_PROJECTION','RENDER_SHADOW_PROJECTION_DIRECTION','RENDER_SHADOW_VALUES_MODE','RENDER_SHADOW_VALUES_LAYOUT','RENDER_SHADOW_VALUES_BINDINGS','TEXT_STRING','TEXT_FONT_FAMILY_NOT_FOUND','TEXT_LINE_LIMIT','MATERIAL_UNIFORM_TYPE','MATERIAL_UNIFORM_CAPACITY','MATERIAL_RESOURCE_UNSUPPORTED','MATERIAL_TEXTURE_COLOR_SPACE','SCENE_NODE_DUPLICATE','SCENE_NODE_MISSING','SCENE_PARENT_SINGULAR')
$inventory=Get-Content "$out/codes.json" -Raw|ConvertFrom-Json
$types=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);foreach($entry in $index.entries){[void]$types.Add([string]$entry.type)}
foreach($code in $newCodes){
 $source=@($inventory.codes|Where-Object {$_.code -ceq $code -and $_.category -ceq 'author'});if($source.Count-ne1){throw "No source emission: $code"}
 $guides=@($index.guides|Where-Object {$code -cin $_.codes});if(!$guides.Count){throw "Index lacks $code"}
 foreach($guide in $guides){if([string]::IsNullOrWhiteSpace($guide.note)){throw "Missing explanation: $code"};$document=($guide.example -split '#')[0];if(-not(Test-Path (Join-Path $sdk $document))){throw "Missing example: $document"};foreach($type in $guide.types){if(-not $types.Contains([string]$type)){throw "Missing public type: $type"}}}
}
Write-Output "PASS $($newCodes.Count) registered source codes, public type metadata and guide links"
foreach($query in @(@('-Type','Engine.Rendering.ForwardCamera'),@('-Code','RENDER_SHADOW_PROJECTION_DIRECTION'),@('-Code','TEXT_FONT_FAMILY_NOT_FOUND'),@('-Code','MATERIAL_UNIFORM_TYPE'))){
 $raw=& pwsh -NoProfile -File "$sdk/find-api.ps1" @query -Limit 100 -MaxMembers 1 -Json;if($LASTEXITCODE){throw "Find API failed: $query"};$result=$raw|ConvertFrom-Json
 if($result.matchedTypes -lt 1){throw "No API match: $query"};Write-Output "PASS find-api $($query -join ' ')"
 if($query[0] -ceq '-Type' -and 'examples/moving-forward-shadow/README.md' -cnotin @($result.types[0].examples)){throw 'Example is not reachable from find-api'}
}
if(-not(Select-String -Quiet -LiteralPath "$sdk/docs/examples-by-purpose.md" -SimpleMatch 'examples/moving-forward-shadow/README.md')){throw 'Purpose page lacks the example'}
$quick=(Get-Item "$sdk/QUICKSTART.md").Length;$start=(Get-Item "$sdk/docs/getting-started.md").Length
if($quick -gt 6144 -or $start -gt 16558){throw 'Documentation byte budget exceeded'}
Write-Output "PASS documentation byte limits: QUICKSTART=$quick/6144 getting-started=$start/16558"
& pwsh -NoProfile -File eng/verify-sdk-entry-doc-codes.ps1 -SdkRoot $sdk;if($LASTEXITCODE){exit $LASTEXITCODE}
