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
$pbrSource = 'assets/shaders/pipeline/standard-pbr-maps.slang'
$colorSource = 'assets/shaders/pipeline/standard-pbr-vertex-colors.slang'
$pbrShaders = @(
    @{name='standard-pbr.vert.spv';source=$pbrSource;entry='pbrVertex';stage='vertex'},
    @{name='standard-pbr-tangent.vert.spv';source=$pbrSource;entry='pbrTangentVertex';stage='vertex'},
    @{name='standard-pbr-hdr.frag.spv';source=$pbrSource;entry='pbrHdrFragment';stage='fragment'},
    @{name='standard-pbr-ldr.frag.spv';source=$pbrSource;entry='pbrLdrFragment';stage='fragment'},
    @{name='standard-pbr-hdr-facing.frag.spv';source=$pbrSource;entry='pbrHdrFacingFragment';stage='fragment';defines=@('-DENGINE_FORWARD_FACING=1')},
    @{name='standard-pbr-ldr-facing.frag.spv';source=$pbrSource;entry='pbrLdrFacingFragment';stage='fragment';defines=@('-DENGINE_FORWARD_FACING=1')},
    @{name='standard-pbr-mask.frag.spv';source=$pbrSource;entry='pbrMaskShadowFragment';stage='fragment'},
    @{name='standard-pbr-color.vert.spv';source=$colorSource;entry='pbrColorVertex';stage='vertex'},
    @{name='standard-pbr-color-tangent.vert.spv';source=$colorSource;entry='pbrColorTangentVertex';stage='vertex'},
    @{name='standard-pbr-color-mask.vert.spv';source=$colorSource;entry='pbrColorMaskVertex';stage='vertex'},
    @{name='standard-pbr-color-mask.frag.spv';source=$colorSource;entry='pbrColorMaskFragment';stage='fragment'}
)
$transmission = @('-DENGINE_STANDARD_TRANSMISSION=1')
$pbrShaders += @(
    @{name='standard-transmission.vert.spv';source=$pbrSource;entry='pbrVertex';stage='vertex';defines=$transmission},
    @{name='standard-transmission-tangent.vert.spv';source=$pbrSource;entry='pbrTangentVertex';stage='vertex';defines=$transmission},
    @{name='standard-transmission-color.vert.spv';source=$colorSource;entry='pbrColorVertex';stage='vertex';defines=$transmission},
    @{name='standard-transmission-color-tangent.vert.spv';source=$colorSource;entry='pbrColorTangentVertex';stage='vertex';defines=$transmission},
    @{name='standard-transmission-hdr.frag.spv';source=$pbrSource;entry='pbrHdrFragment';stage='fragment';defines=$transmission},
    @{name='standard-transmission-hdr-facing.frag.spv';source=$pbrSource;entry='pbrHdrFacingFragment';stage='fragment';defines=$transmission + '-DENGINE_FORWARD_FACING=1'}
)
$facingSource = 'assets/shaders/pipeline/forward-facing.slang'
$pbrShaders += @(
    @{name='forward-facing.frag.spv';source=$facingSource;entry='forwardFacingFragment';stage='fragment'},
    @{name='hdr-facing.frag.spv';source=$facingSource;entry='forwardFacingFragment';stage='fragment';defines=@('-DENGINE_FORWARD_HDR=1')},
    @{name='hdr-alpha-facing.frag.spv';source=$facingSource;entry='forwardFacingFragment';stage='fragment';defines=@('-DENGINE_FORWARD_HDR_ALPHA=1')},
    @{name='scene-environment-facing.frag.spv';source='assets/shaders/pipeline/scene-environment.slang';entry='sceneEnvironmentFacingFragment';stage='fragment'}
)
$lightSource = 'assets/shaders/pipeline/forward-scene-lights-fragment.slang'
foreach ($mode in @(@{name='forward';defines=@()},@{name='hdr';defines=@('-DENGINE_FORWARD_HDR=1')},@{name='hdr-alpha';defines=@('-DENGINE_FORWARD_HDR_ALPHA=1')})) {
    $pbrShaders += @(
        @{name=($mode.name+'-lights.frag.spv');source=$lightSource;entry='sceneLightsFragment';stage='fragment';defines=$mode.defines},
        @{name=($mode.name+'-facing-lights.frag.spv');source=$lightSource;entry='sceneLightsFacingFragment';stage='fragment';defines=$mode.defines}
    )
}
$lightDefines = @('-DENGINE_FORWARD_SCENE_LIGHTS=1')
$facingLightDefines = $lightDefines + '-DENGINE_FORWARD_FACING=1'
$environmentSource = 'assets/shaders/pipeline/scene-environment.slang'
$cubeFilterSource = 'assets/shaders/pipeline/render-cube-prefilter.slang'
$cubeFilterShaders = @(
    @{name='render-cube-downsample.comp.spv';source=$cubeFilterSource;entry='cubeDownsample';stage='compute'},
    @{name='render-cube-prefilter.comp.spv';source=$cubeFilterSource;entry='cubePrefilter';stage='compute'}
)
$pbrShaders += @(
    @{name='scene-environment-lights.frag.spv';source=$environmentSource;entry='sceneEnvironmentFragment';stage='fragment';defines=$lightDefines},
    @{name='scene-environment-facing-lights.frag.spv';source=$environmentSource;entry='sceneEnvironmentFacingFragment';stage='fragment';defines=$lightDefines},
    @{name='standard-pbr-hdr-lights.frag.spv';source=$pbrSource;entry='pbrHdrFragment';stage='fragment';defines=$lightDefines},
    @{name='standard-pbr-ldr-lights.frag.spv';source=$pbrSource;entry='pbrLdrFragment';stage='fragment';defines=$lightDefines},
    @{name='standard-pbr-hdr-facing-lights.frag.spv';source=$pbrSource;entry='pbrHdrFacingFragment';stage='fragment';defines=$facingLightDefines},
    @{name='standard-pbr-ldr-facing-lights.frag.spv';source=$pbrSource;entry='pbrLdrFacingFragment';stage='fragment';defines=$facingLightDefines}
)
$catcher = @('-DENGINE_STANDARD_SHADOW_CATCHER=1')
foreach ($tag in 'Hdr','Ldr') {
    $stem = 'standard-pbr-shadow-' + $tag.ToLowerInvariant()
    $pbrShaders += @(
        @{name=($stem+'.frag.spv');source=$pbrSource;entry=('pbr'+$tag+'ShadowCatcherFragment');stage='fragment';defines=$catcher},
        @{name=($stem+'-facing.frag.spv');source=$pbrSource;entry=('pbr'+$tag+'ShadowCatcherFacingFragment');stage='fragment';defines=$catcher},
        @{name=($stem+'-lights.frag.spv');source=$pbrSource;entry=('pbr'+$tag+'ShadowCatcherFragment');stage='fragment';defines=$catcher + $lightDefines},
        @{name=($stem+'-facing-lights.frag.spv');source=$pbrSource;entry=('pbr'+$tag+'ShadowCatcherFacingFragment');stage='fragment';defines=$catcher + $lightDefines}
    )
}
$pbrShaders += @(
    @{name='standard-transmission-hdr-lights.frag.spv';source=$pbrSource;entry='pbrHdrFragment';stage='fragment';defines=$transmission + $lightDefines},
    @{name='standard-transmission-hdr-facing-lights.frag.spv';source=$pbrSource;entry='pbrHdrFacingFragment';stage='fragment';defines=$transmission + $facingLightDefines}
)
foreach ($physical in @(
    @{prefix='standard-pbr-sheen-hdr';tag='Hdr';defines=@()},
    @{prefix='standard-pbr-sheen-ldr';tag='Ldr';defines=@()},
    @{prefix='standard-transmission-sheen-hdr';tag='Hdr';defines=$transmission},
    @{prefix='standard-pbr-extras-hdr';tag='Hdr';defines=@('-DENGINE_STANDARD_EXTRAS=1')},
    @{prefix='standard-pbr-extras-ldr';tag='Ldr';defines=@('-DENGINE_STANDARD_EXTRAS=1')},
    @{prefix='standard-transmission-extras-hdr';tag='Hdr';defines=$transmission + '-DENGINE_STANDARD_EXTRAS=1'}
)) {
    $sf = @('-DENGINE_STANDARD_SHEEN=1') + $physical.defines
    foreach ($variant in @(
        @{suffix='';facing=$false;defines=@()},
        @{suffix='-facing';facing=$true;defines=@('-DENGINE_FORWARD_FACING=1')},
        @{suffix='-lights';facing=$false;defines=$lightDefines},
        @{suffix='-facing-lights';facing=$true;defines=$facingLightDefines}
    )) {
        $entry = 'pbr' + $physical.tag + $(if ($variant.facing) { 'Facing' }) + 'Fragment'
        $pbrShaders += @{name=($physical.prefix+$variant.suffix+'.frag.spv');source=$pbrSource;entry=$entry;stage='fragment';defines=$sf+$variant.defines}
    }
}
$pbrShaders += $cubeFilterShaders
$shadowShaders = foreach ($shader in $pbrShaders | Where-Object { $_.name.EndsWith('-lights.frag.spv') }) {
    $shadow = $shader.Clone()
    $shadow.name = $shader.name.Replace('-lights.frag.spv', '-local-shadows.frag.spv')
    $shadow.defines = @($shader.defines) + '-DENGINE_FORWARD_LOCAL_SHADOWS=1'
    $shadow
}
$surfaceLightDefines = @('-DENGINE_FORWARD_HDR=1', '-DENGINE_FORWARD_SURFACE_DATA=1')
$pbrShaders += @(
    @{name='hdr-surface-lights.frag.spv';source=$lightSource;entry='sceneLightsFragment';stage='fragment';defines=$surfaceLightDefines},
    @{name='hdr-surface-facing-lights.frag.spv';source=$lightSource;entry='sceneLightsFacingFragment';stage='fragment';defines=$surfaceLightDefines}
)
$resolveSource = 'assets/shaders/pipeline/forward-msaa-guides.slang'
$pbrShaders += @(
    @{name='fused-output-pack.comp.spv';source='assets/shaders/pipeline/effects.slang';entry='fusedOutputPackMain';stage='compute';defines=@('-DENGINE_FUSED_OUTPUT_PACK=1')},
    @{name='fused-tone-fxaa.comp.spv';source='assets/shaders/pipeline/effects.slang';entry='fusedToneFxaaMain';stage='compute';defines=@('-DENGINE_FUSED_TONE_FXAA=1')},
    @{name='fused-extract-bloom.comp.spv';source='assets/shaders/pipeline/effects.slang';entry='fusedExtractBloomMain';stage='compute';defines=@('-DENGINE_FUSED_EXTRACT_BLOOM=1')},
    @{name='gpu-skinning.comp.spv';source='assets/shaders/w66-forward/gpu-skinning.comp.slang';entry='skinMain';stage='compute'},
    @{name='forward-msaa-guides.vert.spv';source=$resolveSource;entry='resolveVertex';stage='vertex'},
    @{name='forward-msaa-id.frag.spv';source=$resolveSource;entry='resolveGuides';stage='fragment'},
    @{name='forward-msaa-surface.frag.spv';source=$resolveSource;entry='resolveGuides';stage='fragment';defines=@('-DENGINE_MSAA_SURFACE=1')}
)
foreach($taskShader in @(@{name='scene-environment.frag.spv';source='assets/shaders/pipeline/scene-environment.slang';entry='sceneEnvironmentFragment';stage='fragment'},@{name='scene-environment-background.vert.spv';source='assets/shaders/pipeline/scene-environment-background.slang';entry='environmentBackgroundVertex';stage='vertex'},@{name='scene-environment-background.frag.spv';source='assets/shaders/pipeline/scene-environment-background.slang';entry='environmentBackgroundFragment';stage='fragment'},@{name='scene-environment-mask-shadow.vert.spv';source='assets/shaders/pipeline/scene-environment-mask-shadow.slang';entry='sceneEnvironmentMaskShadowVertex';stage='vertex'},@{name='scene-environment-mask-shadow.frag.spv';source='assets/shaders/pipeline/scene-environment-mask-shadow.slang';entry='sceneEnvironmentMaskShadowFragment';stage='fragment'},@{name='hdr-alpha.frag.spv';source='assets/shaders/pipeline/hdr-alpha.slang';entry='fragmentHdrMain';stage='fragment'},@{name='hdr.frag.spv';source='assets/shaders/pipeline/hdr.slang';entry='fragmentHdrMain';stage='fragment'},@{name='effects.comp.spv';source='assets/shaders/pipeline/effects.slang';entry='effectsMain';stage='compute'},@{name='forward-fxaa.comp.spv';source='assets/shaders/pipeline/forward-fxaa.slang';entry='forwardFxaaMain';stage='compute'},@{name='fsr1-upscale.comp.spv';source='src/Engine.Rendering.Vulkan/Shaders/fsr1-upscale.slang';entry='fsrMain';stage='compute'},@{name='fsr1-compact.comp.spv';source='src/Engine.Rendering.Vulkan/Shaders/fsr1-upscale.slang';entry='fsrCompactMain';stage='compute';defines=@('-DENGINE_COMPACT_UPSCALE=1')},@{name='nis-upscale.comp.spv';source='src/Engine.Rendering.Vulkan/Shaders/nis-upscale.slang';entry='nisMain';stage='compute'},@{name='neural.comp.spv';source='assets/shaders/pipeline/neural.slang';entry='neuralMain';stage='compute'},@{name='resource-pack.comp.spv';source='assets/shaders/pipeline/resource-pack.slang';entry='resourcePackMain';stage='compute'},@{name='finite-validation.comp.spv';source='assets/shaders/pipeline/finite-validation.slang';entry='finiteValidationMain';stage='compute'},@{name='development-nonfinite.comp.spv';source='assets/shaders/pipeline/development-nonfinite.slang';entry='developmentNonfiniteMain';stage='compute'},@{name='geometry-validate.comp.spv';source='assets/shaders/w66-forward/geometry-validate.comp.slang';entry='geometryValidationMain';stage='compute'}) + $pbrShaders + $shadowShaders){
    $taskPath=Join-Path $taskOutput ('a/'+$taskShader.name)
    $taskDefines = $taskShader.defines
    $taskLines=@(& $taskCompiler (Join-Path $taskRoot $taskShader.source) @taskDefines -target $taskLock.target -profile $taskLock.profile -entry $taskShader.entry -stage $taskShader.stage -o $taskPath -reflection-json ($taskPath+'.reflection.json') 2>&1)
    $taskExit=$LASTEXITCODE;$taskLines|Set-Content -LiteralPath ($taskPath+'.log') -Encoding utf8
    if($taskExit-ne0){throw ('Pipeline shader failed: '+$taskShader.name)}
    $taskProducts.Add([ordered]@{path=('a/'+$taskShader.name);source=$taskShader.source;sourceSha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $taskShader.source)).Hash.ToLowerInvariant();sha256=(Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant();reflectionSha256=(Get-FileHash -LiteralPath ($taskPath+'.reflection.json')).Hash.ToLowerInvariant()})
}
[ordered]@{status='passed';toolchain=$taskLock;products=$taskProducts.ToArray()}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $taskOutput 'pipeline-report.json') -Encoding utf8
