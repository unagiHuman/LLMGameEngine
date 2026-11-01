[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EngineProductRoot,
    [Parameter(Mandatory)][string]$VulkanProductRoot,
    [Parameter(Mandatory)][string]$ShadersRoot,
    [string]$OutputDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR'
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot=[IO.Path]::GetFullPath($EngineProductRoot)
$VulkanProductRoot=[IO.Path]::GetFullPath($VulkanProductRoot)
$ShadersRoot=[IO.Path]::GetFullPath($ShadersRoot)
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/window-scene/'+[Guid]::NewGuid().ToString('N'))}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw "OUTPUT_EXISTS: $OutputDirectory"}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskProject=Join-Path $taskRoot 'examples/PointerPickingStarter/PointerPickingStarter.csproj'
$taskAot=if($Runtime -eq 'NativeAOT'){'true'}else{'false'}
$taskProperties=@('-p:EnableGameDevelopment=true',"-p:PublishAot=$taskAot","-p:EngineProductRoot=$EngineProductRoot","-p:VulkanProductRoot=$VulkanProductRoot")
& $taskDotnet restore $taskProject -r win-x64 @taskProperties -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1 | Tee-Object (Join-Path $OutputDirectory 'restore.log')
if($LASTEXITCODE -ne 0){throw 'Pointer picking restore failed.'}
$taskItems=& $taskDotnet msbuild $taskProject @taskProperties -getItem:Compile,ProjectReference
if($LASTEXITCODE -ne 0){throw 'Pointer picking compile item query failed.'}
$taskItems | Set-Content -LiteralPath (Join-Path $OutputDirectory 'items.json') -Encoding utf8
$taskParsed=($taskItems -join [Environment]::NewLine)|ConvertFrom-Json
if(@($taskParsed.Items.ProjectReference).Count -ne 0 -or @($taskParsed.Items.Compile).Count -ne 3){throw 'Pointer picking example engine source boundary changed.'}
$taskProduct=Join-Path $OutputDirectory 'product'
if($Runtime -eq 'NativeAOT'){
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskPublishArguments=@('publish',$taskProject,'--no-restore','-c','Release','-r','win-x64','--self-contained','true')+$taskProperties+@('-m:1','-o',$taskProduct)
    $taskResult=Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments $taskPublishArguments
    $taskResult.StandardOutput+$taskResult.StandardError | Tee-Object (Join-Path $OutputDirectory 'build.log')
    if($taskResult.ExitCode -ne 0){throw 'Pointer picking NativeAOT publish failed.'}
    & (Join-Path $taskProduct 'PointerPickingStarter.exe') $ShadersRoot (Join-Path $OutputDirectory 'gpu') --self-test 2>&1 | Tee-Object (Join-Path $OutputDirectory 'run.log')
}else{
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false @taskProperties -m:1 -o $taskProduct 2>&1 | Tee-Object (Join-Path $OutputDirectory 'build.log')
    if($LASTEXITCODE -ne 0){throw 'Pointer picking build failed.'}
    & $taskDotnet (Join-Path $taskProduct 'PointerPickingStarter.dll') $ShadersRoot (Join-Path $OutputDirectory 'gpu') --self-test 2>&1 | Tee-Object (Join-Path $OutputDirectory 'run.log')
}
if($LASTEXITCODE -ne 0){throw 'Pointer picking checks failed.'}
$taskGpu=Get-Content -LiteralPath (Join-Path $OutputDirectory 'gpu/picking.json') -Raw | ConvertFrom-Json
if($taskGpu.status -ne 'passed' -or $taskGpu.frames -ne 28){throw 'Window result incomplete.'}
$taskInputs=@(Get-ChildItem -LiteralPath $EngineProductRoot -Filter 'Engine.*.dll')+@(Get-ChildItem -LiteralPath $VulkanProductRoot -Filter '*.dll')
$taskInputs=$taskInputs | Group-Object Name | ForEach-Object {$_.Group | Select-Object -First 1}
[ordered]@{status='passed';scope='windows-render-picking-click-drag';runtime=$Runtime;engineProjectReferences=0;gameCompileItems=3;gpu=$taskGpu;
    inputProducts=@($taskInputs | ForEach-Object {[ordered]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
