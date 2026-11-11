#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Pipeline shaders require a new workspace directory.'}
# Existing helper verifies the installed fixed compiler and retains ordinary shader products.
& (Join-Path $PSScriptRoot 'build-p6-shaders.ps1') -OutputDirectory $taskOutput
$taskLock=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'shader-toolchain.json') -Raw|ConvertFrom-Json
$taskCompiler=Join-Path $taskRoot ('.tools/slang-'+$taskLock.version+'/bin/slangc.exe')
$taskProducts=[Collections.Generic.List[object]]::new()
foreach($taskShader in @(@{name='hdr-alpha.frag.spv';source='assets/shaders/pipeline/hdr-alpha.slang';entry='fragmentHdrMain';stage='fragment'},@{name='hdr.frag.spv';source='assets/shaders/pipeline/hdr.slang';entry='fragmentHdrMain';stage='fragment'},@{name='effects.comp.spv';source='assets/shaders/pipeline/effects.slang';entry='effectsMain';stage='compute'},@{name='forward-fxaa.comp.spv';source='assets/shaders/pipeline/forward-fxaa.slang';entry='forwardFxaaMain';stage='compute'},@{name='fsr1-upscale.comp.spv';source='src/Engine.Rendering.Vulkan/Shaders/fsr1-upscale.slang';entry='fsrMain';stage='compute'},@{name='nis-upscale.comp.spv';source='src/Engine.Rendering.Vulkan/Shaders/nis-upscale.slang';entry='nisMain';stage='compute'},@{name='neural.comp.spv';source='assets/shaders/pipeline/neural.slang';entry='neuralMain';stage='compute'},@{name='resource-pack.comp.spv';source='assets/shaders/pipeline/resource-pack.slang';entry='resourcePackMain';stage='compute'},@{name='finite-validation.comp.spv';source='assets/shaders/pipeline/finite-validation.slang';entry='finiteValidationMain';stage='compute'},@{name='geometry-validate.comp.spv';source='assets/shaders/w66-forward/geometry-validate.comp.slang';entry='geometryValidationMain';stage='compute'})){
    $taskPath=Join-Path $taskOutput ('a/'+$taskShader.name)
    $taskLines=@(& $taskCompiler (Join-Path $taskRoot $taskShader.source) -target $taskLock.target -profile $taskLock.profile -entry $taskShader.entry -stage $taskShader.stage -o $taskPath -reflection-json ($taskPath+'.reflection.json') 2>&1)
    $taskExit=$LASTEXITCODE;$taskLines|Set-Content -LiteralPath ($taskPath+'.log') -Encoding utf8
    if($taskExit-ne0){throw ('Pipeline shader failed: '+$taskShader.name)}
    $taskProducts.Add([ordered]@{path=('a/'+$taskShader.name);source=$taskShader.source;sourceSha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $taskShader.source)).Hash.ToLowerInvariant();sha256=(Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant();reflectionSha256=(Get-FileHash -LiteralPath ($taskPath+'.reflection.json')).Hash.ToLowerInvariant()})
}
[ordered]@{status='passed';toolchain=$taskLock;products=$taskProducts.ToArray()}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $taskOutput 'pipeline-report.json') -Encoding utf8
