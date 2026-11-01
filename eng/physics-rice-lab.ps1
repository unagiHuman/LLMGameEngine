#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet(256,512,1000)][int]$Grains=1000,
    [ValidateSet('legacy','cached','persistent','local','sphere','ccd','adaptive')][string]$Solver='adaptive',
    [ValidateSet('capsule','sphere')][string]$Shape='sphere',
    [ValidateRange(1,8)][int]$Workers=1,
    [ValidateSet(50,64)][int]$FixedHz=50,
    [ValidateSet('aligned','continuous')][string]$BowlMotion='aligned',
    [ValidateSet('compatible','refined')][string]$AdaptiveProfile='compatible',
    [string]$OutputDirectory='',
    [string]$Shaders='',
    [string]$Product='',
    [string]$RenderingProduct='',
    [string]$Snapshot='',
    [ValidateRange(0,30)][double]$CaptureSeconds=0,
    [ValidateRange(0,4096)][int]$CheckTicks=0,
    [switch]$AutoToss,
    [switch]$Paused,
    [switch]$ExitAfterCapture,
    [switch]$BuildOnly
)
$ErrorActionPreference='Stop'
if(-not$PSBoundParameters.ContainsKey('Shape')){$Shape=if($Solver-in@('sphere','ccd','adaptive')){'sphere'}else{'capsule'}}
if($Workers-ne1-and$Solver-ne'local'){throw 'Multiple Workers require Solver local.'}
if($Shape-eq'sphere'-and$Solver-notin@('persistent','local','sphere','ccd','adaptive')){throw 'Sphere shape requires Solver persistent, local, sphere, ccd or adaptive.'}
if($Solver -in @('sphere','ccd','adaptive') -and $Shape -ne 'sphere'){throw 'Solver sphere/ccd/adaptive requires Shape sphere.'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$taskStamp=(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)
if(-not$RenderingProduct){$RenderingProduct=Join-Path $taskRoot 'artifacts/physics-crowd-lab/product-v2'}
$RenderingProduct=[IO.Path]::GetFullPath($RenderingProduct)
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/physics-rice-lab/run-'+$taskStamp)}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($Snapshot){
    $Snapshot=[IO.Path]::GetFullPath($Snapshot)
    if(-not(Test-Path -LiteralPath $Snapshot -PathType Leaf)){throw ('Rice snapshot is missing: '+$Snapshot)}
}
if($ExitAfterCapture-and$CaptureSeconds-le0){throw 'ExitAfterCapture requires CaptureSeconds greater than zero.'}
function Invoke-Rice([string[]]$Arguments){
    & $taskDotnet @Arguments
    if($LASTEXITCODE-ne0){throw 'Rice Lab command failed.'}
}
$taskFrozenDlls=@('Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Silk.NET.Core.dll','Silk.NET.Vulkan.dll','Microsoft.DotNet.PlatformAbstractions.dll','Microsoft.Extensions.DependencyModel.dll')
foreach($taskName in $taskFrozenDlls){
    if(-not(Test-Path -LiteralPath (Join-Path $RenderingProduct $taskName))){throw ('The accepted rendering product is missing: '+$taskName)}
}
if(-not$Product){
    $taskPrivate=Join-Path $taskRoot ('.cache/physics-rice-lab/build-'+[Guid]::NewGuid().ToString('N'))
    $Product=Join-Path $taskRoot ('artifacts/physics-rice-lab/product-'+$taskStamp)
    $taskProject=Join-Path $taskRoot 'src/Engine.Physics.RiceLab/Engine.Physics.RiceLab.csproj'
    $taskPrivateArgs=@('-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false',
        '-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskPrivate 'unused-private.lock.json')),
        ('-p:RiceRenderingProduct='+$RenderingProduct))
    try{
        Invoke-Rice (@('restore',$taskProject,'-r','win-x64','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskPrivate)+$taskPrivateArgs)
        Invoke-Rice (@('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','--artifacts-path',$taskPrivate,'-o',$Product)+$taskPrivateArgs)
    }finally{
        # Remove only this invocation's private intermediate files, retaining the runnable product.
        $taskResolved=[IO.Path]::GetFullPath($taskPrivate)
        $taskAllowedRoot=[IO.Path]::GetFullPath((Join-Path $taskRoot '.cache/physics-rice-lab'))
        if(-not$taskResolved.StartsWith($taskAllowedRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Private build cleanup escaped its intended directory.'}
        if(Test-Path -LiteralPath $taskResolved){
            $taskAncestor=Get-Item -LiteralPath $taskResolved -Force
            while($null-ne$taskAncestor){
                if($taskAncestor.Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Private build cleanup refuses a reparse-point ancestor.'}
                if($taskAncestor.FullName.Equals($taskRoot,[StringComparison]::OrdinalIgnoreCase)){break}
                $taskAncestor=$taskAncestor.Parent
            }
            if(@(Get-ChildItem -LiteralPath $taskResolved -Force -Recurse)|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}){throw 'Private build cleanup refuses reparse points.'}
            Remove-Item -LiteralPath $taskResolved -Recurse -Force
        }
    }
}
$Product=[IO.Path]::GetFullPath($Product)
if(-not(Test-Path -LiteralPath (Join-Path $Product 'Engine.Physics.RiceLab.dll'))){throw 'Rice Lab product is missing.'}
$taskReuse=@()
foreach($taskName in $taskFrozenDlls){
    $taskSource=Join-Path $RenderingProduct $taskName
    $taskTarget=Join-Path $Product $taskName
    if(-not(Test-Path -LiteralPath $taskTarget)){Copy-Item -LiteralPath $taskSource -Destination $taskTarget}
    $taskHash=(Get-FileHash -LiteralPath $taskSource).Hash
    if((Get-FileHash -LiteralPath $taskTarget).Hash-ne$taskHash){throw ('Rice Lab rendering product changed: '+$taskName)}
    $taskReuse+=[pscustomobject]@{File=$taskName;Sha256=$taskHash.ToLowerInvariant()}
}
if(-not$Shaders){
    if(Test-Path -LiteralPath (Join-Path $Product 'shaders/forward.frag.spv.reflection.json')){$Shaders=Join-Path $Product 'shaders'}
    else{
        $taskFrozenShaders=Join-Path $RenderingProduct 'shaders'
        if(-not(Test-Path -LiteralPath (Join-Path $taskFrozenShaders 'forward.frag.spv.reflection.json'))){throw 'The accepted product-v2 shaders are missing. Supply an existing Shaders directory.'}
        $Shaders=Join-Path $Product 'shaders';New-Item -ItemType Directory -Path $Shaders|Out-Null
        foreach($taskShader in Get-ChildItem -LiteralPath $taskFrozenShaders -File){Copy-Item -LiteralPath $taskShader.FullName -Destination (Join-Path $Shaders $taskShader.Name)}
    }
}
$Shaders=[IO.Path]::GetFullPath($Shaders)
foreach($taskShader in @('forward.vert.spv','forward.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json')){
    if(-not(Test-Path -LiteralPath (Join-Path $Shaders $taskShader))){throw ('Rice Lab shader is missing: '+$taskShader)}
}
[pscustomobject]@{Contract='physics-rice-rendering-reuse-v1';RenderingProduct=$RenderingProduct;Shaders=$Shaders;Files=$taskReuse}|
    ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $Product 'rendering-reuse.json') -Encoding utf8
Write-Host ('Product: '+$Product)
if($BuildOnly){return}
$taskRunArgs=@((Join-Path $Product 'Engine.Physics.RiceLab.dll'),'--grains',$Grains.ToString([Globalization.CultureInfo]::InvariantCulture),
    '--output',$OutputDirectory,'--shaders',$Shaders)
if(-not$Snapshot-or$PSBoundParameters.ContainsKey('Solver')){$taskRunArgs+=@('--solver',$Solver)}
if($Solver-eq'local'){$taskRunArgs+=@('--workers',$Workers.ToString([Globalization.CultureInfo]::InvariantCulture))}
if($PSBoundParameters.ContainsKey('FixedHz')){$taskRunArgs+=@('--fixed-hz',"$FixedHz")}
if($PSBoundParameters.ContainsKey('BowlMotion')){$taskRunArgs+=@('--bowl-motion',$BowlMotion.ToLowerInvariant())}
if($PSBoundParameters.ContainsKey('AdaptiveProfile')){$taskRunArgs+=@('--adaptive-profile',$AdaptiveProfile.ToLowerInvariant())}
if(-not$Snapshot-or$PSBoundParameters.ContainsKey('Shape')){$taskRunArgs+=@('--shape',$Shape)}
if($CheckTicks-gt0){$taskRunArgs+=@('--check-ticks',$CheckTicks.ToString([Globalization.CultureInfo]::InvariantCulture))}
if($Snapshot){$taskRunArgs+=@('--load',$Snapshot)}
if($CaptureSeconds-gt0){$taskRunArgs+=@('--capture-seconds',$CaptureSeconds.ToString([Globalization.CultureInfo]::InvariantCulture))}
if($AutoToss){$taskRunArgs+='--auto-toss'}
if($Paused){$taskRunArgs+='--paused'}
if($ExitAfterCapture){$taskRunArgs+='--exit-after-capture'}
Invoke-Rice $taskRunArgs
Write-Host ('Run: '+$OutputDirectory)
