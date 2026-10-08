#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ConsoleDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][string]$InputFile,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$AlternatePipeline,
    [Parameter(Mandatory)][string]$WaterConfiguration
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-Water([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-Water $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new workspace output directory.'
}
$taskConsole=Resolve-Water $ConsoleDirectory
$taskDll=Join-Path $taskConsole 'Engine.DebugConsole.dll'
foreach($taskFile in @($taskDll,(Resolve-Water $InputFile),(Resolve-Water $Pipeline),(Resolve-Water $AlternatePipeline),(Resolve-Water $WaterConfiguration))){
    if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}
}
$taskShaders=Resolve-Water $ShaderDirectory
foreach($taskName in @('forward.vert.spv','forward.frag.spv','forward.frag.spv.reflection.json','shadow.vert.spv','ui.vert.spv','ui.frag.spv',
    'effects.comp.spv','finite-validation.comp.spv','resource-pack.comp.spv','geometry-validate.comp.spv')){
    $taskShader=Join-Path $taskShaders $taskName
    if(-not(Test-Path -LiteralPath $taskShader -PathType Leaf)-or(Get-Item -LiteralPath $taskShader).Length-le0-or(Get-Item -LiteralPath $taskShader).Length-gt524288){
        throw ('Current fixed Shader required: '+$taskName)
    }
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskConsoleOutput=Join-Path $taskOutput 'console'
$taskInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true;$taskInfo.WorkingDirectory=$taskRoot
foreach($taskArgument in @($taskDll,'--game-development','--water-probe','--water',(Resolve-Water $WaterConfiguration),
    '--pipeline',(Resolve-Water $Pipeline),'--pipeline-settings-probe',(Resolve-Water $AlternatePipeline),
    '--root',$taskRoot,'--dotnet',(Join-Path $taskRoot '.tools/dotnet/dotnet.exe'),'--project',(Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'),
    '--runtime','CoreCLR','--input',(Resolve-Water $InputFile),'--shaders',$taskShaders,'--development-shaders',(Resolve-Water $DevelopmentShaderDirectory),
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
    if($taskProcess.ExitCode-ne0){throw 'Water Console verification failed; original evidence retained.'}
    $taskReport=Get-Content -LiteralPath (Join-Path $taskConsoleOutput 'report.json') -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'-or@($taskReport.checks|Where-Object passed -ne $true).Count-ne0){throw 'Water Console checks did not pass.'}
    $taskNativeObservations=0
    foreach($taskFile in Get-ChildItem -LiteralPath $taskConsoleOutput -Recurse -Filter 'renderer-retirements.json'){
        foreach($taskReceipt in (Get-Content -LiteralPath $taskFile.FullName -Raw|ConvertFrom-Json)){
            $taskResource=$taskReceipt.resources
            if($taskResource.live-ne0-or$taskResource.allocationBytes-ne0-or$taskResource.created-ne$taskResource.destroyed-or$taskResource.poisoned-or-not$taskReceipt.deviceDestroyed-or$taskReceipt.deviceWaitIdleResult-ne0){
                throw ('Producer native recovery failed: '+$taskFile.FullName)
            }
            $taskNativeObservations++
        }
    }
    if($taskNativeObservations-le0){throw 'Producer retirement evidence is missing.'}
    $taskHandleObservations=0
    foreach($taskFile in Get-ChildItem -LiteralPath $taskConsoleOutput -Recurse -Filter 'gpu-producer-handles-*.json'){
        $taskReceipt=Get-Content -LiteralPath $taskFile.FullName -Raw|ConvertFrom-Json
        if($taskReceipt.outstandingSlots-ne0-or$taskReceipt.exportHandlesOpened-ne$taskReceipt.exportHandlesClosed-or$taskReceipt.processHandlesOpened-ne$taskReceipt.processHandlesClosed){
            throw ('Producer shared handle recovery failed: '+$taskFile.FullName)
        }
        $taskHandleObservations++
    }
    if($taskHandleObservations-le0){throw 'Producer shared handle evidence is missing.'}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'completion.json'),([ordered]@{status='passed';checks=@($taskReport.checks).Count;producerRetirementObservations=$taskNativeObservations;producerHandleObservations=$taskHandleObservations;scope='Windows CoreCLR focused water Console; native observations may overlap background ledgers, no unique lifetime sum'}|ConvertTo-Json))
    Write-Output ('Water Console passed: '+$taskOutput)
}finally{$taskProcess.Dispose()}
