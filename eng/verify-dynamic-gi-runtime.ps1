#Requires -Version 7.0
param(
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [Parameter(Mandatory=$true)][string]$ProbeProducts,
    [string]$Shaders,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
$taskProducts=[IO.Path]::GetFullPath($ProbeProducts)
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new runtime GI output directory.'}
$taskProbe=Join-Path $taskProducts 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskProbe -PathType Leaf)){throw 'Build the CoreCLR PipelineProbe first.'}
if($Gpu -and [string]::IsNullOrWhiteSpace($Shaders)){throw '-Gpu requires fixed -Shaders.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskArguments=@($taskProbe,'probe-dynamic-gi-runtime','--output',(Join-Path $taskOutput 'probe'))
if($Gpu){$taskArguments+=@('--gpu','--engine-root',$taskRoot,'--shaders',[IO.Path]::GetFullPath($Shaders))}
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') @taskArguments 2>&1 | Tee-Object -FilePath (Join-Path $taskOutput 'stdout.log')
if($LASTEXITCODE-ne0){throw 'Runtime GI representative verification failed; original report retained.'}
$taskReport=Get-Content -LiteralPath (Join-Path $taskOutput 'probe/report.json') -Raw | ConvertFrom-Json
if($taskReport.Status-cne'passed' -or ($Gpu -and $taskReport.GpuStatus-cne'passed')){throw 'Runtime GI report did not pass.'}
Write-Output ('Runtime GI passed: '+$taskOutput)
