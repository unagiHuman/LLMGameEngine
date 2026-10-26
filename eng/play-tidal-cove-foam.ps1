#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [string]$ShaderDirectory,
    [string]$SourceDirectory,
    [ValidateSet('Close','Overview','Breaker','Scene')][string]$Camera='Scene',
    [ValidateRange(0,4096)][int]$Frames=375,
    [ValidateRange(0,4096)][int]$CaptureEvery=1,
    [ValidateRange(.001,.1)][double]$AnimationStep=.04,
    [switch]$CompileOnly,
    [switch]$FreeCamera,
    [switch]$Profile
)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
$taskProducts=[IO.Path]::GetFullPath($ProductDirectory)
$taskSource=if($SourceDirectory){[IO.Path]::GetFullPath($SourceDirectory)}else{Join-Path $taskRoot 'assets/showcase/tidal-cove'}
$taskEntry=Join-Path $taskProducts 'Engine.GraphicsShowcase.Live.dll'
$taskGate=Join-Path $taskRoot 'artifacts/engine-limits-phase2b-last-message.md'
if(Test-Path -LiteralPath $taskOutput){throw '新しい出力先を指定してください。'}
if(-not $CompileOnly -and -not(Test-Path -LiteralPath $taskGate -PathType Leaf)){throw 'GPU排他待ち：engine-limits-phase2b-last-message.md が必要です。'}
if(-not $CompileOnly -and -not $ShaderDirectory){throw '固定Shaderの出力先を指定してください。'}
if(-not(Test-Path -LiteralPath $taskEntry)){throw '指定されたLive製品がありません。'}
$taskEnv=@{
    TIDAL_SHORE_VIEW=$Camera;TIDAL_SHORE_FOAM_INTEGRATION='1';ENGINE_SHOWCASE_RENDER_THREAD='1'
    ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT='1';ENGINE_SHOWCASE_PIPELINED_PRESENT='1'
    ENGINE_RENDER_LIVE_OPTIMIZATION='release';ENGINE_RENDER_GPU_PROFILE='0'
    ENGINE_SHOWCASE_FRAME_TIMINGS=$(if($Profile){'1'}else{'0'})
    TIDAL_SURF_PACKET='Continuous';TIDAL_WATERLINE_CLUMPS='Auto';TIDAL_FOAM_LIFECYCLE='Cohort'
    TIDAL_LIGHTING_PRESET='CoastalDay';TIDAL_COAST_QUALITY='Reference';TIDAL_SOLAR_REFLECTION='Microfacet'
    TIDAL_FINE_WAVE_QUALITY='Bands';TIDAL_CLOUD_APPEARANCE='Cumulus';TIDAL_CLOUD_QUALITY='Balanced'
    TIDAL_CLOUD_RECONSTRUCTION='Smooth';TIDAL_GEOMETRY_DETAIL='Virtual';TIDAL_GEOMETRY_GRID='CoastalParametric'
    TIDAL_GEOMETRY_TRACKING='Auto';TIDAL_SURFACE_TIME_MODEL='Spectral';TIDAL_FOAM_TRANSPORT='Material'
    TIDAL_FOAM_DEFORMATION='Gradient';TIDAL_FOAM_LIGHTING='SunSky';TIDAL_WATER_LIGHTING='SunSky'
    TIDAL_FOAM_SUBMERSION='Raster';TIDAL_CAUSTIC_QUALITY='Sharp';TIDAL_CAUSTIC_SURFACE='Rendered'
    TIDAL_CAUSTIC_NATIVE_OUTLINING='FunctionCalls';TIDAL_REFRACTION_BOUNDARY='SurfaceMatched'
    TIDAL_REFRACTION_HEIGHT='Baked';TIDAL_WATER_TEMPORAL='Reflection';TIDAL_AIR_MODE='Coastal'
    TIDAL_AIR_QUALITY='Half';TIDAL_SHADOW_FILTER='Interpolated';TIDAL_LENS_MODE='Psf';TIDAL_LENS_QUALITY='Low'
    TIDAL_CAMERA_MOTION='Static';TIDAL_REFERENCE_VIEW='Scene';TIDAL_WATER_DIAGNOSTIC='None'
    TIDAL_SHORE_LAYER_DIAGNOSTIC='None';TIDAL_SHADOW_DIAGNOSTIC='0';TIDAL_OPTICAL_REUSE='0'
    TIDAL_GRID_COORDINATE_REUSE='0';TIDAL_BREAKER_FOAM='Auto';TIDAL_FOAM_LAYER='Density'
    DOTNET_CLI_HOME=(Join-Path (Split-Path $taskProducts -Parent) 'dotnet-home')
    NUGET_PACKAGES=(Join-Path (Split-Path $taskProducts -Parent) 'packages')
    ENGINE_GPU_PROFILE_DIRECTORY=$(if($Profile){Join-Path $taskOutput 'profiles'}else{$null})
}
$taskPrevious=@{}
try{
    foreach($key in $taskEnv.Keys){$taskPrevious[$key]=[Environment]::GetEnvironmentVariable($key,'Process');[Environment]::SetEnvironmentVariable($key,$taskEnv[$key],'Process')}
    $taskArguments=@($taskEntry,'graphics-showcase','--engine-root',$taskRoot,'--live-source',(Join-Path $taskSource 'live-coastsun.json'),'--output',$taskOutput)
    if($CompileOnly){$taskArguments+='--inspect-source'}else{
        $taskArguments+=@('--shaders',([IO.Path]::GetFullPath($ShaderDirectory)),'--frames',"$Frames",'--capture-every',"$CaptureEvery",'--animation-step',$AnimationStep.ToString('R',[Globalization.CultureInfo]::InvariantCulture),'--free-camera',([bool]$FreeCamera).ToString().ToLowerInvariant(),
            '--cook-cache',(Join-Path (Split-Path $taskProducts -Parent) 'cook-cache'),'--pipeline-cache',(Join-Path (Split-Path $taskProducts -Parent) 'pipeline-cache'))
        New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null
    }
    & (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') @taskArguments
    $taskExit=$LASTEXITCODE
    if(-not $CompileOnly -and (Test-Path -LiteralPath $taskOutput)){
        [ordered]@{camera=$Camera;frames=$Frames;captureEvery=$CaptureEvery;animationStep=$AnimationStep;freeCamera=[bool]$FreeCamera;profile=[bool]$Profile;source=$taskSource;products=$taskProducts;shaders=$ShaderDirectory;gpuGate=$taskGate;gpuGateSha256=(Get-FileHash $taskGate).Hash;environment=$taskEnv;exitCode=$taskExit}|
            ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'conditions.json') -Encoding utf8
    }
    if($taskExit-ne0){throw "Live確認に失敗しました：$taskExit（原本を保持）。"}
}finally{
    foreach($key in $taskPrevious.Keys){[Environment]::SetEnvironmentVariable($key,$taskPrevious[$key],'Process')}
}
