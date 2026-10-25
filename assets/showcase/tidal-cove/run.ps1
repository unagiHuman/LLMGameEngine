#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [ValidateSet('Surface','Underwater')][string]$Mode = 'Surface',
    [ValidateSet('Beach','Shore','Offshore','Runup','Shallows','CoastSun')][string]$View = 'Beach',
    [ValidateSet('None','AirSideMask','GeometricFacing','RefractionConfidence','FallbackValidity','OpticalPath')][string]$WaterDiagnostic = 'None',
    [ValidateSet('None','Layers','Fresh','Transported','Edge')][string]$ShoreLayerDiagnostic = 'None',
    [ValidateRange(0,4096)][int]$Frames = 0,
    [ValidateRange(-1,1000000)][float]$FixedTime = -1,
    [ValidateRange(0,.1)][float]$AnimationStep = 0,
    [ValidateRange(0,4096)][int]$CaptureEvery = 0,
    [ValidateCount(0,2)][string[]]$CaptureTensors = @(),
    [switch]$SavePipeline,
    [switch]$FreeCamera,
    [ValidateSet('CompilerJson','CompactJson')][string]$ReflectionEncoding = 'CompilerJson',
    [string]$CookCacheDirectory,
    [string]$PipelineCacheDirectory,
    [switch]$NoFrameTimings,
    [switch]$Profile,
    [switch]$ShadowDiagnostic,
    [ValidateSet('Off','Physical','Coastal')][string]$AirMode = 'Coastal',
    [ValidateSet('Direct','Half','Quarter')][string]$AirQuality = 'Half',
    [ValidateSet('Nearest','Interpolated')][string]$ShadowFilter = 'Interpolated',
    [ValidateSet('Balanced','VisibleHigh','High')][string]$CloudQuality = 'Balanced',
    [ValidateSet('Auto','Legacy','Cumulus')][string]$CloudAppearance = 'Auto',
    [ValidateSet('Auto','Linear','Smooth')][string]$CloudReconstruction = 'Auto',
    [ValidateSet('Auto','Legacy','Microfacet')][string]$SolarReflection = 'Auto',
    [ValidateSet('Off','Curved','Breaking','Continuous')][string]$SurfPacket = 'Off',
    [ValidateSet('Auto','On','Off')][string]$WaterlineClumps = 'Auto',
    [ValidateSet('Cohort','Legacy')][string]$FoamLifecycle = 'Cohort',
    [ValidateSet('Legacy','Coherent','Bands')][string]$FineWaveQuality = 'Bands',
    [ValidateSet('Auto','Virtual','Grid')][string]$GeometryDetail = 'Auto',
    [ValidateSet('Fixed','CameraHeightfield','CameraLod','CoastalParametric')][string]$GeometryGrid = 'Fixed',
    [ValidateSet('Auto','Snapped','SmoothCell')][string]$GeometryTracking = 'Auto',
    [ValidateSet('Auto','Proxy','Spectral')][string]$SurfaceTimeModel = 'Auto',
    [ValidateSet('Auto','Legacy','Material')][string]$FoamTransport = 'Auto',
    [ValidateSet('Auto','Mean','Gradient')][string]$FoamDeformation = 'Auto',
    [ValidateSet('Legacy','Psf')][string]$LensMode = 'Psf',
    [ValidateSet('Low','Balanced','High')][string]$LensQuality = 'Low',
    [ValidateSet('Static','Moving','DistanceReview')][string]$CameraMotion = 'Moving',
    [ValidateSet('Clearwater','Scene')][string]$ReferenceView = 'Scene',
    [ValidateSet('ClearDay','GoldenHour','CoastalDay')][string]$LightingPreset = 'ClearDay',
    [ValidateSet('Reference','Legacy')][string]$CoastalQuality = 'Reference',
    [ValidateSet('Auto','Legacy','SunSky')][string]$FoamLighting = 'Auto',
    [ValidateSet('Auto','Legacy','SunSky')][string]$WaterLighting = 'Auto',
    [ValidateSet('Auto','Raster','Legacy')][string]$FoamSubmersion = 'Auto',
    [ValidateSet('Legacy','Shared')][string]$OpticalReuse = 'Legacy',
    [ValidateSet('Legacy','Shared')][string]$GridCoordinateReuse = 'Legacy',
    [ValidateSet('Exact','Baked')][string]$RefractionHeight = 'Exact',
    [ValidateSet('Legacy','Sharp','Near')][string]$CausticQuality = 'Legacy',
    [ValidateSet('Legacy','Rendered')][string]$CausticSurface = 'Rendered',
    [ValidateSet('Legacy','FunctionCalls')][string]$CausticNativeOutlining = 'FunctionCalls',
    [ValidateSet('Legacy','SurfaceMatched','DonorOnly','WorldOnly')][string]$RefractionBoundary = 'Legacy',
    [ValidateSet('Legacy','FineWave','Reflection')][string]$WaterTemporal = 'Legacy',
    [string]$ProductDirectory,
    [string]$ShaderDirectory,
    [string]$SourceDirectory
)
$ErrorActionPreference = 'Stop'
if ($WaterlineClumps -eq 'On' -and ($SurfPacket -ne 'Continuous' -or $Mode -ne 'Surface')) { throw 'WaterlineClumps On requires Continuous Surface.' }
if ($SurfPacket -eq 'Continuous' -and -not $PSBoundParameters.ContainsKey('GeometryGrid')) { $GeometryGrid = 'CoastalParametric' }
if ($GeometryDetail -eq 'Auto') {
    $GeometryDetail = if ($SurfPacket -ne 'Continuous' -and $Mode -eq 'Surface' -and $FineWaveQuality -eq 'Bands' -and $CausticSurface -eq 'Rendered') { 'Grid' } else { 'Virtual' }
}
if ($SurfPacket -eq 'Continuous' -and $GeometryDetail -ne 'Virtual') { throw 'Continuous requires Virtual fine waves until folded-surface detail transport is implemented.' }
if ($GeometryDetail -eq 'Grid' -and ($Mode -ne 'Surface' -or $FineWaveQuality -ne 'Bands' -or $CausticSurface -ne 'Rendered')) {
    throw 'GeometryDetail Grid requires Surface, FineWaveQuality Bands and CausticSurface Rendered.'
}
if ($SurfaceTimeModel -eq 'Spectral' -and ($Mode -ne 'Surface' -or $CausticSurface -ne 'Rendered')) {
    throw 'SurfaceTimeModel Spectral requires Surface mode and CausticSurface Rendered.'
}
if ($GeometryGrid -eq 'CameraHeightfield' -and ($Mode -ne 'Surface' -or $CoastalQuality -ne 'Reference' -or $GeometryDetail -ne 'Grid' -or $SurfaceTimeModel -ne 'Spectral')) {
    throw 'CameraHeightfield requires Reference Surface, GeometryDetail Grid and SurfaceTimeModel Spectral.'
}
if ($GeometryGrid -eq 'CameraLod' -and ($Mode -ne 'Surface' -or $CoastalQuality -ne 'Reference' -or $SurfaceTimeModel -ne 'Spectral')) {
    throw 'CameraLod requires Reference Surface and Spectral time.'
}
if ($GeometryTracking -ne 'Auto' -and $GeometryGrid -eq 'CoastalParametric') { throw 'CoastalParametric has a fixed rest grid; camera tracking is not used.' }
if (($SurfPacket -eq 'Continuous') -ne ($GeometryGrid -eq 'CoastalParametric')) { throw 'Continuous and CoastalParametric must be selected together.' }
if ($GeometryTracking -eq 'SmoothCell' -and $GeometryGrid -eq 'Fixed') { throw 'SmoothCell requires a camera lattice.' }
if ($SurfPacket -in @('Curved','Breaking','Continuous') -and ($Mode -ne 'Surface' -or $CoastalQuality -ne 'Reference' -or $SurfaceTimeModel -ne 'Spectral' -or $FoamTransport -ne 'Material' -or $WaterDiagnostic -ne 'None' -or $ShadowDiagnostic -or ($ShoreLayerDiagnostic -ne 'None' -and $SurfPacket -ne 'Continuous'))) {
    throw 'Surf packets require Reference Surface, Spectral time, Material foam and normal display; Continuous also exposes Shore Layers/Fresh/Transported/Edge.'
}
if ($ShoreLayerDiagnostic -in @('Fresh','Transported','Edge') -and ($SurfPacket -ne 'Continuous' -or $Mode -ne 'Surface' -or $CoastalQuality -ne 'Reference' -or $SurfaceTimeModel -ne 'Spectral' -or $FoamTransport -ne 'Material')) {
    throw 'Fresh/Transported/Edge contribution diagnostics require Continuous, Reference Surface, Spectral time and Material foam.'
}
if ($Mode -eq 'Surface' -and $View -eq 'Shallows' -and $WaterDiagnostic -eq 'None' -and -not $ShadowDiagnostic) {
    # Select the verified shallow-water recipe; explicit selections retain their meaning.
    if (-not $PSBoundParameters.ContainsKey('CausticQuality')) { $CausticQuality = 'Sharp' }
    if (-not $PSBoundParameters.ContainsKey('RefractionBoundary')) { $RefractionBoundary = 'SurfaceMatched' }
    if (-not $PSBoundParameters.ContainsKey('WaterTemporal')) { $WaterTemporal = 'FineWave' }
}
$tidalRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $tidalRoot ('artifacts/tidal-cove/live-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
if ($Profile -and $Frames -eq 0) { $Frames = 180 }
if ($Mode -eq 'Underwater' -and $View -ne 'Beach') { throw 'Underwater has its own camera; select the default Beach view.' }
if ($Mode -eq 'Underwater' -and $ReferenceView -eq 'Clearwater') { throw 'Clearwater reference framing requires Surface mode.' }
if ($Mode -eq 'Underwater' -and $RefractionHeight -ne 'Exact') { throw 'Baked refraction height applies to Surface fallback rays.' }
if ($ShadowDiagnostic -and $WaterDiagnostic -ne 'None') { throw 'Select one of shadow visibility or water optics diagnostics.' }
if ($ShoreLayerDiagnostic -ne 'None' -and ($Mode -ne 'Surface' -or $ShadowDiagnostic -or $WaterDiagnostic -ne 'None')) { throw 'Shore Layers/Fresh/Transported/Edge requires Surface without another diagnostic.' }
$tidalManifestName = if ($Mode -eq 'Underwater') { 'live-underwater.json' }
    elseif ($View -eq 'Shore') { 'live-shore.json' }
    elseif ($View -eq 'Offshore') { 'live-offshore.json' }
    elseif ($View -eq 'Runup') { 'live-runup.json' }
    elseif ($View -eq 'Shallows') { 'live-shallows.json' }
    elseif ($View -eq 'CoastSun') { 'live-coastsun.json' }
    else { 'live-source.json' }
$tidalSource = if ($SourceDirectory) { [IO.Path]::GetFullPath($SourceDirectory) } else { $PSScriptRoot }
$tidalManifest = Join-Path $tidalSource $tidalManifestName
if (-not (Test-Path -LiteralPath $tidalManifest -PathType Leaf)) { throw 'The selected source directory must contain the view manifest.' }
$tidalArgs = @('--watch','--live-source',$tidalManifest,'--output',$OutputDirectory)
if ($FreeCamera) { $tidalArgs += @('--free-camera','true') }
if ($CookCacheDirectory) { $tidalArgs += @('--cook-cache',[IO.Path]::GetFullPath($CookCacheDirectory)) }
if ($PipelineCacheDirectory) { $tidalArgs += @('--pipeline-cache',[IO.Path]::GetFullPath($PipelineCacheDirectory)) }
if ($SavePipeline) { $tidalArgs += @('--save-pipeline','true','--save-size','256x144') }
if ($ReflectionEncoding -eq 'CompactJson') { $tidalArgs += @('--reflection-encoding','compact') }
if ($Frames -gt 0) { $tidalArgs += @('--frames',[string]$Frames) }
if ($FixedTime -ge 0) { $tidalArgs += @('--fixed-time',$FixedTime.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($AnimationStep -gt 0) { $tidalArgs += @('--animation-step',$AnimationStep.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($CaptureEvery -gt 0) { $tidalArgs += @('--capture-every',[string]$CaptureEvery) }
if ($CaptureTensors.Count -gt 0) { $tidalArgs += @('--capture-tensors',($CaptureTensors -join ',')) }
$tidalOptions = @('ENGINE_SHOWCASE_PIPELINED_PRESENT','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_GPU_PROFILE_DIRECTORY',
    'TIDAL_CLOUD_RECONSTRUCTION','TIDAL_CLOUD_APPEARANCE','TIDAL_SHORE_LAYER_DIAGNOSTIC','TIDAL_WATER_DIAGNOSTIC','TIDAL_SHADOW_DIAGNOSTIC','TIDAL_AIR_MODE','TIDAL_AIR_QUALITY','TIDAL_SHADOW_FILTER','TIDAL_CLOUD_QUALITY',
    'TIDAL_SURF_PACKET','TIDAL_WATERLINE_CLUMPS','TIDAL_FOAM_LIFECYCLE','TIDAL_SOLAR_REFLECTION','TIDAL_FINE_WAVE_QUALITY','TIDAL_GEOMETRY_DETAIL','TIDAL_GEOMETRY_GRID','TIDAL_GEOMETRY_TRACKING','TIDAL_SURFACE_TIME_MODEL','TIDAL_FOAM_TRANSPORT','TIDAL_FOAM_DEFORMATION','TIDAL_LENS_MODE','TIDAL_LENS_QUALITY','TIDAL_CAMERA_MOTION','TIDAL_REFERENCE_VIEW',
    'TIDAL_LIGHTING_PRESET','TIDAL_COAST_QUALITY','TIDAL_FOAM_LIGHTING','TIDAL_WATER_LIGHTING','TIDAL_FOAM_SUBMERSION','TIDAL_OPTICAL_REUSE','TIDAL_GRID_COORDINATE_REUSE','TIDAL_REFRACTION_HEIGHT',
    'TIDAL_CAUSTIC_QUALITY','TIDAL_CAUSTIC_SURFACE','TIDAL_CAUSTIC_NATIVE_OUTLINING','TIDAL_REFRACTION_BOUNDARY','TIDAL_WATER_TEMPORAL','DOTNET_CLI_HOME','NUGET_PACKAGES')
$tidalPrevious = @{}
foreach ($tidalOption in $tidalOptions) { $tidalPrevious[$tidalOption] = [Environment]::GetEnvironmentVariable($tidalOption,'Process') }
Push-Location -LiteralPath $tidalRoot
try {
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT','1','Process')
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_FRAME_TIMINGS',$(if($NoFrameTimings){'0'}else{'1'}),'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_WATER_DIAGNOSTIC',$WaterDiagnostic,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SHORE_LAYER_DIAGNOSTIC',$ShoreLayerDiagnostic,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SHADOW_DIAGNOSTIC',$(if ($ShadowDiagnostic) { '1' } else { [NullString]::Value }),'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_AIR_MODE',$AirMode,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_AIR_QUALITY',$AirQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SHADOW_FILTER',$ShadowFilter,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CLOUD_QUALITY',$CloudQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CLOUD_APPEARANCE',$CloudAppearance,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CLOUD_RECONSTRUCTION',$CloudReconstruction,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SOLAR_REFLECTION',$SolarReflection,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SURF_PACKET',$SurfPacket,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_WATERLINE_CLUMPS',$WaterlineClumps,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FOAM_LIFECYCLE',$FoamLifecycle,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FINE_WAVE_QUALITY',$FineWaveQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_GEOMETRY_GRID',$GeometryGrid,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_GEOMETRY_TRACKING',$GeometryTracking,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_GEOMETRY_DETAIL',$GeometryDetail,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SURFACE_TIME_MODEL',$SurfaceTimeModel,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FOAM_TRANSPORT',$FoamTransport,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FOAM_DEFORMATION',$FoamDeformation,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_LENS_MODE',$LensMode,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_LENS_QUALITY',$LensQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CAMERA_MOTION',$CameraMotion,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_REFERENCE_VIEW',$ReferenceView,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_LIGHTING_PRESET',$LightingPreset,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_COAST_QUALITY',$CoastalQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FOAM_LIGHTING',$FoamLighting,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_WATER_LIGHTING',$WaterLighting,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_FOAM_SUBMERSION',$FoamSubmersion,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_OPTICAL_REUSE',$(if ($OpticalReuse -eq 'Shared') { '1' } else { '0' }),'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_GRID_COORDINATE_REUSE',$(if ($GridCoordinateReuse -eq 'Shared') { '1' } else { '0' }),'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_REFRACTION_HEIGHT',$RefractionHeight,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CAUSTIC_QUALITY',$CausticQuality,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CAUSTIC_SURFACE',$CausticSurface,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_CAUSTIC_NATIVE_OUTLINING',$CausticNativeOutlining,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_REFRACTION_BOUNDARY',$RefractionBoundary,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_WATER_TEMPORAL',$WaterTemporal,'Process')
    [Environment]::SetEnvironmentVariable('ENGINE_GPU_PROFILE_DIRECTORY',$(if ($Profile) { Join-Path $OutputDirectory 'profiles' } else { [NullString]::Value }),'Process')
    if ($ProductDirectory) {
        if (-not $ShaderDirectory) { throw 'A supplied product requires its explicit fixed ShaderDirectory.' }
        $tidalProduct = [IO.Path]::GetFullPath($ProductDirectory)
        $env:DOTNET_CLI_HOME = Join-Path $tidalRoot '.cache/dotnet-home'
        $env:NUGET_PACKAGES = Join-Path $tidalRoot '.cache/nuget/packages'
        # A supplied product is used exactly; the default path prepares the current workspace engine.
        & (Join-Path $tidalRoot '.tools/dotnet/dotnet.exe') (Join-Path $tidalProduct 'Engine.GraphicsShowcase.Live.dll') graphics-showcase --engine-root $tidalRoot --shaders ([IO.Path]::GetFullPath($ShaderDirectory)) @tidalArgs
    } else {
        & (Join-Path $tidalRoot 'eng/engine.ps1') render showcase @tidalArgs
    }
    $tidalExitCode = $LASTEXITCODE
    if (Test-Path -LiteralPath $OutputDirectory) {
        [ordered]@{ schemaVersion=3; mode=$Mode; view=$View; waterDiagnostic=$WaterDiagnostic; shoreLayerDiagnostic=$ShoreLayerDiagnostic;
            shoreLayerDiagnosticScope='Layers preserves combined final foam/Film/reflection channels. Fresh/Transported/Edge select one post-gate optical coverage into Signal.w; R=that selected coverage, G=raw geometric Film coverage, B=max(G,R). B is the selected diagnostic blend, not normal combined coverage or the exact-ID Raster override. Same clock and Camera are required for comparisons. Air/Temporal/Lens and CPU deformation correspondence are omitted in the diagnostic candidate; no stored cohort or normal-display setting is changed.';
            fixedTime=$FixedTime; animationStep=$AnimationStep; frames=$Frames; captureEvery=$CaptureEvery;
            profilingRequested=[bool]$Profile; shadowDiagnostic=[bool]$ShadowDiagnostic; airMode=$AirMode; airQuality=$AirQuality; shadowFilter=$ShadowFilter; cloudQuality=$CloudQuality; productDirectory=$ProductDirectory; shaderDirectory=$ShaderDirectory; sourceDirectory=$tidalSource;
            cloudReconstructionRequested=$CloudReconstruction;
            cloudReconstructionResolved=$(if ($CloudReconstruction -eq 'Auto') { if ($CloudAppearance -eq 'Cumulus' -or ($CloudAppearance -eq 'Auto' -and $CoastalQuality -eq 'Reference' -and $Mode -eq 'Surface')) { 'Smooth' } else { 'Linear' } } else { $CloudReconstruction });
            cloudAppearanceRequested=$CloudAppearance; cloudAppearanceResolved=$(if ($CloudAppearance -eq 'Auto') { if ($CoastalQuality -eq 'Reference' -and $Mode -eq 'Surface') { 'Cumulus' } else { 'Legacy' } } else { $CloudAppearance });
            surfPacket=$SurfPacket; waterlineClumpsRequested=$WaterlineClumps; waterlineClumpsResolved=$null;
            waterlineClumpsLegacyInference=($WaterlineClumps -ne 'Off' -and $SurfPacket -eq 'Continuous' -and $Mode -eq 'Surface');
            breakerFoamEnvironment=[Environment]::GetEnvironmentVariable('TIDAL_BREAKER_FOAM','Process');
            foamLayerEnvironment=[Environment]::GetEnvironmentVariable('TIDAL_FOAM_LAYER','Process');
            waterlineClumpsResolutionScope='The supplied C# Scene selects Auto. Legacy shell inference is not confirmation of rendered mesh presence; null resolved means the live report does not export that Scene property.';
            runWrapperSha256=(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant();
            cookCacheDirectory=$(if($CookCacheDirectory){[IO.Path]::GetFullPath($CookCacheDirectory)}else{Join-Path $tidalRoot '.cache/shader-authoring-v1'}); solarReflectionRequested=$SolarReflection; solarReflectionResolved=$(if ($SolarReflection -eq 'Auto') { if ($CoastalQuality -eq 'Reference' -and $Mode -eq 'Surface') { 'Microfacet' } else { 'Legacy' } } else { $SolarReflection });
            fineWaveQuality=$FineWaveQuality; geometryDetail=$GeometryDetail; surfaceTimeModelRequested=$SurfaceTimeModel;
            foamTransportRequested=$FoamTransport;
            foamDeformationRequested=$FoamDeformation;
            foamLifecycle=$FoamLifecycle;
            surfaceTimeModelResolved=$(if ($SurfaceTimeModel -eq 'Auto') { if ($Mode -eq 'Surface' -and $CausticSurface -eq 'Rendered') { 'Spectral' } else { 'Proxy' } } else { $SurfaceTimeModel });
            lensMode=$LensMode; lensQuality=$LensQuality; cameraMotion=$CameraMotion; freeCameraRequested=[bool]$FreeCamera; referenceView=$ReferenceView;
            lightingPresetRequested=$LightingPreset; lightingPresetResolved=$(if ($ReferenceView -eq 'Clearwater') { 'ClearwaterReference' } else { $LightingPreset });
            coastalQualityRequested=$CoastalQuality; coastalQualityScope='Reference adds an explicit distant background ocean, smooth asymmetric coastal crests and localized crest foam; Legacy retains the previous recipe. Underwater keeps the existing mean-plane composition.';
            foamLightingRequested=$FoamLighting; foamLightingScope='SunSky authors unpremultiplied foam radiance from the same solar irradiance, geometry Shadow and positive six-axis baked Sky approximation. Coverage is applied once. Auto selects this for Reference Surface; Legacy keeps fixed RGB.';
            waterLightingRequested=$WaterLighting; waterLightingScope='SunSky authors the Beer-Lambert scattering source and a bounded local crest-slab single-scattering contribution before Fresnel/foam. Uses the same Sun, baked Sky and geometry Shadow; not an underside intersection or multiple-scattering solver.';
            foamSubmersion=$FoamSubmersion; foamSubmersionScope='Raster recognizes the same-frame water-excluded background foam by its exact ObjectId at the snapped donor Depth texel. It skips only the static seabed match for that donor, retaining water-front visibility, strict ray/depth confidence and the existing donor-distance Beer-Lambert path. Camera submersion, underside exit and TIR are separate work.';
            geometryGrid=$GeometryGrid; opticalReuse=$OpticalReuse; gridCoordinateReuse=$GridCoordinateReuse; refractionHeight=$RefractionHeight;
            causticQuality=$CausticQuality; causticSurface=$CausticSurface; causticNativeOutlining=$CausticNativeOutlining; refractionBoundary=$RefractionBoundary; waterTemporal=$WaterTemporal; captureTensors=$CaptureTensors;
            opticalReuseEnvironment=$(if ($OpticalReuse -eq 'Shared') { '1' } else { '0' }); gridCoordinateReuseEnvironment=$(if ($GridCoordinateReuse -eq 'Shared') { '1' } else { '0' });
            cameraTimePolicy='Static freezes the Camera only. Wave/event/foam/caustic clocks continue unless FixedTime overrides animation.';
            referenceRequested=$(if ($ReferenceView -eq 'Clearwater') { [ordered]@{
                sunElevationDegrees=31; sunAzimuthDegrees=6; azimuthConvention='Zero=-Z; positive=+X';
                cameraHeightMetres=1.55; yawRadians=0; pitchRadians=-.72; verticalFieldOfViewDegrees=64; centreGroundDepthTargetMetres=1.6;
                depthDefinition='Terrain triangle depth at the centre Camera ray intersection with mean-water Y=0. Excludes stone tops, wave displacement and refracted endpoints.';
                placement='Camera only is moved offshore at X=-3.3 on the existing terrain; actual initial Eye is in live.json; centre/depth scalars are available through --inspect-source.';
                differences='Existing sloping terrain, 53 stones, FFT/view amplitude, IBL/atmosphere, optics, materials and exposure remain Tidal Cove assets, not a Clearwater scene reproduction.'
            } } else { $null });
            pipelineCacheDirectory=$(if($PipelineCacheDirectory){[IO.Path]::GetFullPath($PipelineCacheDirectory)}else{$null});
            frameTimingsEnabled=(-not $NoFrameTimings);
            scope='Explicit wrapper configuration; actual Present, profiling, source hashes and recovery are in live.json';
            geometryTracking=$GeometryTracking;
            reflectionEncoding=$ReflectionEncoding; exitCode=$tidalExitCode } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'run-conditions.json') -Encoding utf8
    }
    exit $tidalExitCode
} finally {
    foreach ($tidalOption in $tidalOptions) { [Environment]::SetEnvironmentVariable($tidalOption,$tidalPrevious[$tidalOption],'Process') }
    Pop-Location
}
