#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateRange(1,128)][int]$Ragdolls=16,
    [ValidateRange(0,1024)][int]$Boxes=128,
    [ValidateRange(1,32)][int]$Workers=4,
    [ValidateSet(1,2,4,8)][int]$Substeps=1,
    [string]$OutputDirectory='',
    [string]$Shaders='',
    [string]$Product='',
    [ValidateRange(0,30)][double]$CaptureSeconds=0,
    [ValidateRange(0,4096)][int]$CheckTicks=0,
    [switch]$Paused,
    [switch]$ExitAfterCapture,
    [switch]$BuildOnly
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$taskStamp=Get-Date -Format 'yyyyMMdd-HHmmss'
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/physics-crowd-lab/run-'+$taskStamp)}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
function Invoke-Crowd([string[]]$Arguments){
    & $taskDotnet @Arguments
    if($LASTEXITCODE-ne0){throw 'Crowd Lab command failed.'}
}
if(-not$Product){
    $taskPrivate=Join-Path $taskRoot ('.cache/physics-crowd-lab/build-'+[Guid]::NewGuid().ToString('N'))
    $Product=Join-Path $taskRoot ('artifacts/physics-crowd-lab/product-'+$taskStamp)
    $taskProject=Join-Path $taskRoot 'src/Engine.Physics.CrowdLab/Engine.Physics.CrowdLab.csproj'
    $taskPrivateArgs=@('-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskPrivate 'unused-private.lock.json')))
    try{
        Invoke-Crowd (@('restore',$taskProject,'-r','win-x64','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskPrivate)+$taskPrivateArgs)
        Invoke-Crowd (@('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','--artifacts-path',$taskPrivate,'-o',$Product)+$taskPrivateArgs)
    }finally{
        # Delete only this invocation's private MSBuild cache; keep the runnable product.
        $taskResolved=[IO.Path]::GetFullPath($taskPrivate)
        $taskAllowed=[IO.Path]::GetFullPath((Join-Path $taskRoot '.cache/physics-crowd-lab'))+[IO.Path]::DirectorySeparatorChar
        if(-not$taskResolved.StartsWith($taskAllowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Private build cleanup escaped workspace.'}
        if(Test-Path -LiteralPath $taskResolved){
            if(@(Get-Item -LiteralPath $taskResolved;Get-ChildItem -LiteralPath $taskResolved -Force -Recurse)|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}){throw 'Private build cleanup refuses reparse points.'}
            Remove-Item -LiteralPath $taskResolved -Recurse -Force
        }
    }
}
$Product=[IO.Path]::GetFullPath($Product)
if(-not(Test-Path -LiteralPath (Join-Path $Product 'Engine.Physics.CrowdLab.dll'))){throw 'Crowd Lab product is missing.'}
if($BuildOnly){Write-Host ('Product: '+$Product);return}
if($CheckTicks-eq0-and-not$Shaders-and(Test-Path -LiteralPath (Join-Path $Product 'shaders/forward.frag.spv.reflection.json'))){$Shaders=Join-Path $Product 'shaders'}
if($CheckTicks-eq0-and-not$Shaders){
    $taskShaderInputs=@('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang')
    $taskKey=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskShaderInputs|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash})-join"`n")))
    $taskShaderCache=Join-Path $taskRoot ('.cache/physics-crowd-lab/shaders-'+$taskKey.Substring(0,16))
    if(-not(Test-Path -LiteralPath (Join-Path $taskShaderCache 'report.json'))){
        & (Join-Path $PSScriptRoot 'build-p6-shaders.ps1') -OutputDirectory $taskShaderCache
        if($LASTEXITCODE-ne0){throw 'Crowd Lab shader build failed.'}
    }
    $Shaders=Join-Path $taskShaderCache 'a'
}
$taskRunArgs=@((Join-Path $Product 'Engine.Physics.CrowdLab.dll'),'--ragdolls',"$Ragdolls",'--boxes',"$Boxes",'--workers',"$Workers",'--substeps',"$Substeps",'--output',$OutputDirectory,'--capture-seconds',$CaptureSeconds.ToString([Globalization.CultureInfo]::InvariantCulture),'--check-ticks',"$CheckTicks")
if($Shaders){$taskRunArgs+=@('--shaders',[IO.Path]::GetFullPath($Shaders))}
if($Paused){$taskRunArgs+='--paused'}
if($ExitAfterCapture){$taskRunArgs+='--exit-after-capture'}
Invoke-Crowd $taskRunArgs
