#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ConsoleDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][string]$InputFile,
    [string]$Pipeline='artifacts/physical-atmosphere/runtime-gpu-v1/runtime-second.dpv'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-Atmosphere([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-Atmosphere $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskConsole=Resolve-Atmosphere $ConsoleDirectory
$taskPipeline=Resolve-Atmosphere $Pipeline
$taskConsoleOutput=Join-Path $taskOutput 'console'
$taskConfiguration=Join-Path $taskOutput 'atmosphere.json'
$taskDll=Join-Path $taskConsole 'Engine.DebugConsole.dll'
foreach($taskFile in @($taskPipeline,$taskDll,(Resolve-Atmosphere $InputFile))){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}}
# The representative low-resolution S/T plan owns FrameTransient buffers. Use the current complete
# fixed product from eng/build-pipeline-shaders.ps1 or the render CLI cache, rather than a historical
# forward-only folder. Presence/byte bounds are a preflight; runtime still checks SPIR-V and bindings.
$taskShaders=Resolve-Atmosphere $ShaderDirectory
foreach($taskShaderName in @('forward.vert.spv','forward.frag.spv','forward.frag.spv.reflection.json','shadow.vert.spv','ui.vert.spv','ui.frag.spv',
    'effects.comp.spv','finite-validation.comp.spv','resource-pack.comp.spv')){
    $taskShader=Join-Path $taskShaders $taskShaderName
    if(-not(Test-Path -LiteralPath $taskShader -PathType Leaf)-or(Get-Item -LiteralPath $taskShader).Length-le0-or(Get-Item -LiteralPath $taskShader).Length-gt524288){
        throw ('Current complete fixed Shader product required; missing/invalid '+$taskShaderName+'. Rebuild with eng/build-pipeline-shaders.ps1 or use the current render CLI cache.')
    }
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskConfig=[ordered]@{
    engineRoot=$taskRoot
    # Explicit complete source: source-generated init-only records do not inherit omitted JSON
    # property's C# initializer. Keep zero opt-ins, radii, coefficients and quality all declared.
    parameters=[ordered]@{
        metresPerWorldUnit=100;planetRadiusMetres=6360000;atmosphereRadiusMetres=6460000;observerAltitudeMetres=1000
        sunDirection=[ordered]@{x=0;y=1;z=0};solarIrradiance=[ordered]@{x=3;y=3;z=3};solarAngularRadiusRadians=0.004675
        rayleighScatteringPerMetre=[ordered]@{x=0.000005802;y=0.000013558;z=0.0000331};rayleighScaleHeightMetres=8000
        mieScatteringPerMetre=[ordered]@{x=0.000003996;y=0.000003996;z=0.000003996}
        mieAbsorptionPerMetre=[ordered]@{x=0.000000444;y=0.000000444;z=0.000000444};mieScaleHeightMetres=1200;mieAnisotropy=0.8
        ozoneAbsorptionPerMetre=[ordered]@{x=0.000000650;y=0.000001881;z=0.000000085};ozoneCentreAltitudeMetres=25000;ozoneHalfWidthMetres=15000
        groundAlbedo=[ordered]@{x=0;y=0;z=0};multipleScatteringScale=0
    }
    settings=[ordered]@{viewSamples=16;sunSamples=8;multipleScattering=[ordered]@{altitudeSamples=4;sunZenithSamples=8;directionSamples=16;groundHemisphereSamples=8}}
    options=[ordered]@{skyFaceSize=4;diffuseSize=1;specularSize=2;environmentSamples=8;minimumIntervalTicks=1;maximumPreparedPayloadBytes=65536}
    revision=1
    sourceRequestFile=(Join-Path $taskConsoleOutput 'source-request.json')
}
[IO.File]::WriteAllText($taskConfiguration,($taskConfig|ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
$taskInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true;$taskInfo.WorkingDirectory=$taskRoot
foreach($taskArgument in @($taskDll,'--game-development','--atmosphere-probe','--atmosphere',$taskConfiguration,'--pipeline',$taskPipeline,
    '--root',$taskRoot,'--dotnet',(Join-Path $taskRoot '.tools/dotnet/dotnet.exe'),'--project',(Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'),
    '--runtime','CoreCLR','--input',(Resolve-Atmosphere $InputFile),'--shaders',(Resolve-Atmosphere $ShaderDirectory),'--development-shaders',(Resolve-Atmosphere $DevelopmentShaderDirectory),
    '--output',$taskConsoleOutput)){$taskInfo.ArgumentList.Add($taskArgument)}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home'
$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
$taskInfo.Environment['NuGetAudit']='false'
$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary'
foreach($taskName in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS')){$taskInfo.Environment.Remove($taskName)|Out-Null}
$taskProcess=[Diagnostics.Process]::Start($taskInfo)
try{
    $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
    $taskProcess.WaitForExit()
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stdout.log'),$taskStdout.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stderr.log'),$taskStderr.GetAwaiter().GetResult())
    if($taskProcess.ExitCode-ne0){throw 'Atmosphere Console verification failed; original evidence retained.'}
    $taskReport=Get-Content -LiteralPath (Join-Path $taskConsoleOutput 'report.json') -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'-or@($taskReport.checks|Where-Object passed -ne $true).Count-ne0){throw 'Atmosphere Console checks did not pass.'}
    Write-Output ('Atmosphere Console passed: '+$taskOutput)
}finally{$taskProcess.Dispose()}
