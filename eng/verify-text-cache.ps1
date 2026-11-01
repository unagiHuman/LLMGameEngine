[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineProductRoot,[string]$OutputDirectory,[string]$LegacyCacheDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR')
$ErrorActionPreference='Stop';$PSNativeCommandUseErrorActionPreference=$false
$taskRoot=Split-Path -Parent $PSScriptRoot;$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot=[IO.Path]::GetFullPath($EngineProductRoot)
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/text-cache/'+[Guid]::NewGuid().ToString('N'))}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskProject=Join-Path $taskRoot 'tests/TextCache/TextCache.Tests.csproj';$taskAot=if($Runtime-eq'NativeAOT'){'true'}else{'false'}
$taskProps=@('-p:EnableGameDevelopment=true',"-p:PublishAot=$taskAot","-p:EngineProductRoot=$EngineProductRoot",'-p:TextCacheLegacy=false')
& $taskDotnet restore $taskProject -r win-x64 @taskProps -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1|Tee-Object (Join-Path $OutputDirectory 'restore.log')
if($LASTEXITCODE-ne 0){throw 'Text cache restore failed'}
$taskItems=& $taskDotnet msbuild $taskProject @taskProps -getItem:Compile,ProjectReference,Reference
if($LASTEXITCODE-ne 0){throw 'Text cache reference query failed'}
$taskItems|Set-Content -LiteralPath (Join-Path $OutputDirectory 'items.json') -Encoding utf8
$taskGraph=($taskItems-join[Environment]::NewLine)|ConvertFrom-Json
if(@($taskGraph.Items.ProjectReference).Count-ne 0-or@($taskGraph.Items.Compile).Count-ne 2-or@($taskGraph.Items.Reference).Count-ne 4){throw 'Text cache source boundary changed'}
$taskProduct=Join-Path $OutputDirectory 'product';$taskArgs=@((Join-Path $OutputDirectory 'state'))
if($LegacyCacheDirectory){$taskArgs+=@([IO.Path]::GetFullPath($LegacyCacheDirectory))}
if($Runtime-eq'NativeAOT'){
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskBuild=Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments (
        @('publish',$taskProject,'--no-restore','-c','Release','-r','win-x64','--self-contained','true')+$taskProps+@('-m:1','-o',$taskProduct))
    $taskBuild.StandardOutput+$taskBuild.StandardError|Tee-Object (Join-Path $OutputDirectory 'build.log');if($taskBuild.ExitCode-ne 0){throw 'Text cache NativeAOT publish failed'}
    & (Join-Path $taskProduct 'TextCache.Tests.exe') @taskArgs 2>&1|Tee-Object (Join-Path $OutputDirectory 'tests.log')
}else{
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false @taskProps -m:1 -o $taskProduct 2>&1|Tee-Object (Join-Path $OutputDirectory 'build.log')
    if($LASTEXITCODE-ne 0){throw 'Text cache build failed'}
    & $taskDotnet (Join-Path $taskProduct 'TextCache.Tests.dll') @taskArgs 2>&1|Tee-Object (Join-Path $OutputDirectory 'tests.log')
}
if($LASTEXITCODE-ne 0){throw 'Text cache runtime checks failed'}
[ordered]@{status='passed';runtime=$Runtime;engineProjectReferences=0;fixtureCompileItems=2;legacyCacheDirectory=$LegacyCacheDirectory;
    assetsSha256=(Get-FileHash -LiteralPath (Join-Path $EngineProductRoot 'Engine.Assets.dll')).Hash.ToLowerInvariant();
    gameplaySha256=(Get-FileHash -LiteralPath (Join-Path $EngineProductRoot 'Engine.Gameplay.dll')).Hash.ToLowerInvariant()
}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
