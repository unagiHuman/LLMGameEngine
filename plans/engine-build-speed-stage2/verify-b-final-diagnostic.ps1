#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$out=Join-Path $stage 'b';$tool=Join-Path $out 'final-diagnostic-tool'
Copy-Item -LiteralPath (Join-Path $out 'logic-tool') -Destination $tool -Recurse
Copy-Item -LiteralPath (Join-Path $stage 'tool-timings-products/bin/Engine.Rendering.Vulkan/release/Engine.Rendering.Vulkan.dll') -Destination (Join-Path $tool 'Engine.Rendering.Vulkan.dll') -Force
$env:COAST_SLANG_CACHE=Join-Path $out 'default-cache';Remove-Item Env:B_SHADER_CACHE_FILE_BYTES -ErrorAction SilentlyContinue
With-Gpu 'b-final-diagnostic' {Measure-Process 'b-final-diagnostic' $dotnet @((Join-Path $tool 'CoastalShallows.dll'),'--cook',$privateSdk,(Join-Path $out 'final-diagnostic/coast.dpv'))}
$log=Get-Content (Join-Path $stage 'b-final-diagnostic.log') -Raw;if($log -notmatch 'AUTHORING_PERSISTENT_CACHE_FILE_LIMIT:.*1173236' -or $log -notmatch 'source=cook-\d+/post.slang'){throw 'final diagnostic missing file size or compiler product path'}
if((Get-FileHash (Join-Path $out 'final-diagnostic/coast.dpv')).Hash -ne (Get-FileHash (Join-Path $out 'budget-change/coast.dpv')).Hash){throw 'final diagnostic changed package'}
