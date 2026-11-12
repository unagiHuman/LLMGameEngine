#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk-v2'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/sdk-verify-v2-evidence'
if(Test-Path $out){throw 'Use a new verification directory.'}
[IO.Directory]::CreateDirectory($out)|Out-Null
& node plans/engine-llm-api-discovery-stage2/verify-shards.cjs $sdk
if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs verify
if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs sdk-check $sdk
if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs > "$out/codes.json"
if($LASTEXITCODE){exit $LASTEXITCODE}
$inventory=Get-Content "$out/codes.json" -Raw|ConvertFrom-Json
$allow=@(Get-Content eng/api-discovery-existing-unindexed.json -Raw|ConvertFrom-Json)
[IO.File]::WriteAllText("$out/negative-allowlist.json",(ConvertTo-Json -InputObject @($allow|Select-Object -Skip 1)))
& node eng/api-discovery-inventory.cjs verify "$out/negative-allowlist.json" *> "$out/coverage-negative.log"
if($LASTEXITCODE -eq 0 -or (Get-Content "$out/coverage-negative.log" -Raw) -notmatch [regex]::Escape($allow[0])){throw 'Coverage negative did not identify the removed allowance'}
Write-Output "PASS coverage negative: $($allow[0])"
$payload=@(Get-ChildItem $sdk -Filter 'Engine.*.dll' -File -Recurse|Select-Object -ExpandProperty BaseName -Unique|Sort-Object)
$projects=@(Get-Content eng/api-discovery-sdk-projects.json -Raw|ConvertFrom-Json|Sort-Object)
if(@(Compare-Object $payload $projects).Count){throw 'SDK payload project list differs from classification'}
$lookup=Get-Content "$sdk/docs/api-search/lookup.json" -Raw|ConvertFrom-Json
$types=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);foreach($item in $lookup.types){[void]$types.Add([string]$item.type)}
$codes=@('BAD_RESTORE_ACCEPTED','FAILED_RESTORE_MUTATED','GAME_RUN_BINDING','GAME_RUN_DOTNET','GAME_RUN_KEYS','GAME_RUN_NAME','GAME_RUN_OUTPUT','GAME_RUN_PRODUCT','GAME_RUN_PROFILE','HOST_GAME_CLOCKS','HOST_GAME_TICK','HOST_LAB_SAVE','MOUSE_LOOK_DID_NOT_ROTATE','OFFSCREEN_RESOURCES_RETAINED','ORDINARY_IMAGE_TRANSFER','OUTPUT_EXISTS','RESOURCE_RETAINED','SCENE_BUILDER_OBJECT_ID','SCENE_GAME_CHECK','API_FIND_EMPTY','F10_EXIT_NOT_BOUND','INSTANCE_INVALID','STATE_EXAMPLE_RESOURCES_RETAINED')
foreach($code in $codes){
 if(@($inventory.codes|Where-Object {$_.code -ceq $code -and $_.category -ceq 'author' -and $_.indexed}).Count -ne 1){throw "No indexed source emission: $code"}
 $guides=@($lookup.guides|Where-Object {$code -cin $_.codes});if(!$guides.Count){throw "Index lacks $code"}
 foreach($guide in $guides){if([string]::IsNullOrWhiteSpace($guide.note)){throw "Missing explanation: $code"};$document=($guide.example -split '#')[0];if(-not(Test-Path (Join-Path $sdk $document))){throw "Missing example: $document"};foreach($type in $guide.types){if(-not $types.Contains([string]$type)){throw "Missing public type: $type"}}}
}
Write-Output "PASS $($codes.Count) newly indexed source codes, public types and guide links"
$quick=(Get-Item "$sdk/QUICKSTART.md").Length;$start=(Get-Item "$sdk/docs/getting-started.md").Length
if($quick -gt 6144 -or $start -gt 16558){throw 'Documentation byte budget exceeded'}
Write-Output "PASS documentation byte limits: QUICKSTART=$quick/6144 getting-started=$start/16558"
foreach($type in @('Engine.Rendering.Vulkan.AtmosphereSkyAuthoring','Engine.Rendering.Vulkan.VolumeFogAuthoring','Engine.Rendering.Vulkan.RenderAuthoringComposer')){
 $result=(& pwsh -NoProfile -File "$sdk/find-api.ps1" -Type $type -Limit 1 -MaxMembers 1 -Json)|ConvertFrom-Json
 if($LASTEXITCODE -or 'examples/outdoor-sky-fog/README.md' -cnotin @($result.types[0].examples)){throw "Outdoor example unreachable for $type"}
}
if(-not(Select-String -Quiet -LiteralPath "$sdk/docs/examples-by-purpose.md" -SimpleMatch 'examples/outdoor-sky-fog/README.md')){throw 'Outdoor example absent from purpose page'}
if(-not(Select-String -Quiet -LiteralPath "$sdk/docs/examples-by-purpose.md" -SimpleMatch 'templates/scene-camera/README.md')){throw 'Camera template absent from purpose page'}
Write-Output 'PASS outdoor and camera example links'
& pwsh -NoProfile -File eng/verify-sdk-entry-doc-codes.ps1 -SdkRoot $sdk
if($LASTEXITCODE){exit $LASTEXITCODE}
& pwsh -NoProfile -File plans/engine-moving-sun-stage2/verify-new-api.ps1 -SdkRoot $sdk
exit $LASTEXITCODE
