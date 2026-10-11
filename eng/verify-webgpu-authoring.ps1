#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory,[ValidateSet('scene','view-material','motion','motion-history','gbuffer','gbuffer-uv','geometry-motion','layer','lighting','cube','shadow','ibl')][string]$Recipe='scene')
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new verification directory.'}
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskWatch=[Diagnostics.Stopwatch]::StartNew()
& (Join-Path $PSScriptRoot 'engine.ps1') render example-webgpu --output (Join-Path $taskOutput 'input') --recipe $Recipe 2>&1 | Tee-Object -FilePath (Join-Path $taskOutput 'build.log')
if($LASTEXITCODE-ne0){throw 'Common authoring tool build failed.'}
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
$taskDotnet=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe'
$taskCompiler=Find-WebGpuTool $taskRoot '.tools/slang-2026.19/bin/slangc.exe'
Set-WebGpuBuildHostEnvironment $taskRoot
$taskVerificationScope=if($Recipe-cin@('gbuffer','gbuffer-uv','geometry-motion','layer','lighting','cube','shadow','ibl')){$Recipe}else{'true'}
& $taskDotnet (Join-Path $taskRoot '.cache/webgpu-authoring-build/bin/Engine.Rendering.WebGpu.Tool/release/Engine.Rendering.WebGpu.Tool.dll') publish --plan (Join-Path $taskOutput 'input/plan.json') --scene (Join-Path $taskOutput 'input/scene.json') --output (Join-Path $taskOutput 'site') --repository $taskRoot --compiler $taskCompiler --cache (Join-Path $taskRoot '.cache/webgpu-shader-cook') --verify $taskVerificationScope 2>&1 | Tee-Object -FilePath (Join-Path $taskOutput 'publish.log')
if($LASTEXITCODE-ne0){throw 'Common WebGPU build-host verification failed.'}
$taskWatch.Stop()
@{status='build-host-passed';recipe=$Recipe;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds;browserGpu='pending';scope='Typed C# Scene and common Plan build-host checks. Browser GPU validation and its report are separate.'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'preparation.json') -Encoding utf8
Write-Output ('Preview: node eng/webgpu-preview.cjs "'+(Join-Path $taskOutput 'site')+'"')
