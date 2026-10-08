#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ConsoleDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$Configuration,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][string]$InputFile,
    [switch]$RecreateConsumer
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-Gi([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-Gi $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskConfig=Resolve-Gi $Configuration
$taskCapture=[IO.Path]::GetFullPath((Get-Content -LiteralPath $taskConfig -Raw|ConvertFrom-Json).capturePackage,(Split-Path $taskConfig -Parent))
$taskConsole=Resolve-Gi $ConsoleDirectory;$taskPipeline=Resolve-Gi $Pipeline
$taskFiles=@($taskConfig,$taskCapture,$taskPipeline,(Join-Path $taskConsole 'Engine.DebugConsole.dll'))
function Get-GiInputs{foreach($taskFile in $taskFiles){[ordered]@{path=$taskFile;bytes=(Get-Item -LiteralPath $taskFile).Length;sha256=(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant()}}}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskBefore=@(Get-GiInputs);$taskBefore|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'inputs-before.json') -Encoding utf8
$taskInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true;$taskInfo.WorkingDirectory=$taskRoot
foreach($taskArgument in @((Join-Path $taskConsole 'Engine.DebugConsole.dll'),'--game-development','--automatic-gi-probe','--automatic-gi',$taskConfig,'--pipeline',$taskPipeline,
    '--root',$taskRoot,'--dotnet',(Join-Path $taskRoot '.tools/dotnet/dotnet.exe'),'--project',(Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'),
    '--runtime','CoreCLR','--input',(Resolve-Gi $InputFile),'--shaders',(Resolve-Gi $ShaderDirectory),'--development-shaders',(Resolve-Gi $DevelopmentShaderDirectory),'--output',(Join-Path $taskOutput 'console'))){$taskInfo.ArgumentList.Add($taskArgument)}
if($RecreateConsumer){$taskInfo.ArgumentList.Add('--gpu-recreate-consumer')}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home';$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
# Verification-only: restricted hosts cannot obtain audit metadata. Locked dependency versions remain unchanged.
$taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary'
foreach($taskName in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS')){$taskInfo.Environment.Remove($taskName)|Out-Null}
$taskProcess=[Diagnostics.Process]::Start($taskInfo)
try{
    $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
    $taskProcess.WaitForExit()
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stdout.log'),$taskStdout.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stderr.log'),$taskStderr.GetAwaiter().GetResult())
    $taskAfter=@(Get-GiInputs);$taskAfter|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'inputs-after.json') -Encoding utf8
    if(($taskBefore|ConvertTo-Json -Compress)-cne($taskAfter|ConvertTo-Json -Compress)){throw 'Fixed inputs changed during verification.'}
    if($taskProcess.ExitCode-ne0){throw 'Automatic GI verification failed; original evidence retained.'}
    $taskReport=Get-Content -LiteralPath (Join-Path $taskOutput 'console/report.json') -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'-or@($taskReport.checks|Where-Object passed -ne $true).Count-ne0){throw 'Automatic GI checks did not pass.'}
    Write-Output ('Automatic GI passed: '+$taskOutput)
}finally{$taskProcess.Dispose()}
