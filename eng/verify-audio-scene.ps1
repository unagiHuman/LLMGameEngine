[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineProductRoot,[Parameter(Mandatory)][string]$ShadersRoot,
    [Parameter(Mandatory)][string]$OverlayShadersRoot,[string]$OutputDirectory,[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR')
$ErrorActionPreference='Stop';$PSNativeCommandUseErrorActionPreference=$false
$taskRoot=Split-Path -Parent $PSScriptRoot;$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot=[IO.Path]::GetFullPath($EngineProductRoot);$ShadersRoot=[IO.Path]::GetFullPath($ShadersRoot);$OverlayShadersRoot=[IO.Path]::GetFullPath($OverlayShadersRoot)
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/audio-scene/'+[Guid]::NewGuid().ToString('N'))}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskProject=Join-Path $taskRoot 'examples/AudioSceneStarter/AudioSceneStarter.csproj';$taskAot=if($Runtime-eq'NativeAOT'){'true'}else{'false'}
$taskProps=@('-p:EnableGameDevelopment=true',"-p:PublishAot=$taskAot","-p:EngineProductRoot=$EngineProductRoot")
& $taskDotnet restore $taskProject -r win-x64 @taskProps -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1|Tee-Object (Join-Path $OutputDirectory 'restore.log')
if($LASTEXITCODE-ne 0){throw 'Audio scene restore failed'}
$taskItems=& $taskDotnet msbuild $taskProject @taskProps -getItem:Compile,ProjectReference
if($LASTEXITCODE-ne 0){throw 'Compile graph query failed'}
$taskItems|Set-Content -LiteralPath (Join-Path $OutputDirectory 'items.json') -Encoding utf8
$taskGraph=($taskItems-join[Environment]::NewLine)|ConvertFrom-Json
if(@($taskGraph.Items.ProjectReference).Count-ne 0-or@($taskGraph.Items.Compile).Count-ne 4){throw 'Audio scene source boundary changed'}
$taskProduct=Join-Path $OutputDirectory 'product';$taskState=Join-Path $OutputDirectory 'gpu'
if($Runtime-eq'NativeAOT'){
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskBuild=Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments (
        @('publish',$taskProject,'--no-restore','-c','Release','-r','win-x64','--self-contained','true')+$taskProps+@('-m:1','-o',$taskProduct))
    $taskBuild.StandardOutput+$taskBuild.StandardError|Tee-Object (Join-Path $OutputDirectory 'build.log');if($taskBuild.ExitCode-ne 0){throw 'Audio scene NativeAOT publish failed'}
    & (Join-Path $taskProduct 'AudioSceneStarter.exe') $ShadersRoot $OverlayShadersRoot $taskState --self-test 2>&1|Tee-Object (Join-Path $OutputDirectory 'run.log')
}else{
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false @taskProps -m:1 -o $taskProduct 2>&1|Tee-Object (Join-Path $OutputDirectory 'build.log');if($LASTEXITCODE-ne 0){throw 'Audio scene build failed'}
    & $taskDotnet (Join-Path $taskProduct 'AudioSceneStarter.dll') $ShadersRoot $OverlayShadersRoot $taskState --self-test 2>&1|Tee-Object (Join-Path $OutputDirectory 'run.log')
}
if($LASTEXITCODE-ne 0){throw 'Audio scene runtime checks failed'}
$taskGpu=Get-Content -LiteralPath (Join-Path $taskState 'widgets.json') -Raw|ConvertFrom-Json
if($taskGpu.status-cne'passed'-or$taskGpu.frames-ne 40-or$taskGpu.score-ne 3-or$taskGpu.uiActivations-ne 5-or$taskGpu.worldClicks-ne 1-or-not$taskGpu.anchorRetained){throw 'Audio scene result incomplete'}
$taskSound=Get-Content -LiteralPath (Join-Path $taskState 'audio.json') -Raw|ConvertFrom-Json
[ordered]@{audio=$taskSound;status='passed';runtime=$Runtime;engineProjectReferences=0;gameCompileItems=4;gpu=$taskGpu;
    inputProducts=@(Get-ChildItem -LiteralPath $EngineProductRoot -Filter '*.dll'|ForEach-Object{[ordered]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory

