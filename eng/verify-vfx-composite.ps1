#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$ToolchainRoot,[switch]$Gpu,[string]$ShaderDirectory,[string]$FrozenSourceRoot)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskTools=if($ToolchainRoot){[IO.Path]::GetFullPath($ToolchainRoot)}else{$taskRoot}
$taskRun=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $taskRun){throw 'Choose a new verification directory.'}
if($Gpu -and -not $ShaderDirectory){throw 'Supply the fixed shader directory including geometry-validate.comp.spv.'}
$taskDotnet=Join-Path $taskTools '.tools/dotnet/dotnet.exe'
if(-not(Test-Path -LiteralPath $taskDotnet)){throw 'The fixed .NET toolchain is required.'}
$null=New-Item -ItemType Directory -Path $taskRun
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskTools '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskTools '.cache/nuget/packages'
$taskProject=if($FrozenSourceRoot){Join-Path ([IO.Path]::GetFullPath($FrozenSourceRoot)) 'Probe/Engine.Rendering.PipelineProbe.csproj'}else{Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'}
if(-not(Test-Path -LiteralPath $taskProject)){throw 'The selected Probe source project is missing.'}
if($FrozenSourceRoot){
    & $taskDotnet restore $taskProject -r win-x64 --disable-parallel --disable-build-servers -m:1 -nodeReuse:false -p:PublishAot=false -p:NuGetAudit=false *> (Join-Path $taskRun 'restore.log')
}else{
    & $taskDotnet restore $taskProject -r win-x64 --locked-mode --disable-parallel -p:PublishAot=true -p:NuGetAudit=false *> (Join-Path $taskRun 'restore.log')
}
if($LASTEXITCODE -ne 0){throw 'Selected source restore failed; see restore.log.'}
$taskProduct=Join-Path $taskRun 'products'
& $taskDotnet build $taskProject -c Release -r win-x64 --no-restore --disable-build-servers -m:1 -nodeReuse:false -p:PublishAot=false -p:NuGetAudit=false -o $taskProduct *> (Join-Path $taskRun 'build.log')
if($LASTEXITCODE -ne 0){throw 'Focused build failed; see build.log.'}
$taskArgs=@((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'),'vfx-composite','--output',(Join-Path $taskRun 'checks'),'--engine-root',$taskTools)
if($Gpu){$taskArgs+=@('--gpu','--shaders',[IO.Path]::GetFullPath($ShaderDirectory))}
& $taskDotnet @taskArgs *> (Join-Path $taskRun 'verify.log')
$taskExit=$LASTEXITCODE
Get-Content -LiteralPath (Join-Path $taskRun 'verify.log') -Tail 12
if($taskExit -ne 0){throw 'Composite verification failed; see checks/report.json.'}
