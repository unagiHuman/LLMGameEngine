#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet(256,512,1000)][int[]]$Grains=@(256,512,1000),
    [ValidateRange(1,4096)][int]$Ticks=384,
    [ValidateSet('legacy','cached','persistent','local','sphere','ccd','adaptive')][string]$Solver='cached',
    [ValidateSet('capsule','sphere')][string]$Shape='capsule',
    [ValidateSet('original','matched')][string]$Packing='original',
    [ValidateRange(1,8)][int]$Workers=1,
    [ValidateSet(50,64)][int]$FixedHz=50,
    [ValidateSet('aligned','continuous')][string]$BowlMotion='aligned',
    [ValidateSet('compatible','refined')][string]$AdaptiveProfile='compatible',
    [string]$Load='',
    [ValidateRange(0,256)][int]$Warmup=0,
    [string]$OutputDirectory='',
    [switch]$Identity
)
$ErrorActionPreference='Stop'
if($Workers-ne1-and$Solver-ne'local'){throw 'Multiple Workers require Solver local.'}
if($Shape-eq'sphere'-and$Solver-notin@('persistent','local','sphere','ccd','adaptive')){throw 'Sphere shape requires Solver persistent, local, sphere, ccd or adaptive.'}
if($Solver -in @('sphere','ccd','adaptive') -and ($Shape -ne 'sphere' -or -not $PSBoundParameters.ContainsKey('Shape'))){throw 'Solver sphere/ccd/adaptive requires explicit Shape sphere.'}
if($Load-and$Packing-eq'matched'){throw 'Matched Packing is only valid for a fresh scene.'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskPrivate=Join-Path $taskRoot ('.cache/physics-rice-verify/'+[Guid]::NewGuid().ToString('N'))
$taskProduct=Join-Path $taskPrivate 'product'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/physics-rice/run-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a new output directory.'}
if(@($Grains|Select-Object -Unique).Count-ne$Grains.Count){throw 'Duplicate grain counts.'}
if($Load){
    if($Grains.Count-ne1){throw 'A loaded snapshot requires one explicit Grains value.'}
    $Load=[IO.Path]::GetFullPath($Load)
    if(-not(Test-Path -LiteralPath $Load -PathType Leaf)){throw ('Rice snapshot is missing: '+$Load)}
}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
function Invoke-RiceProbe([string[]]$Arguments){
    & $taskDotnet @Arguments
    if($LASTEXITCODE-ne0){throw 'Rice probe failed; retain its report.'}
}
try{
    $taskProject=Join-Path $taskRoot 'src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj'
    $taskArgs=@('-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false',
        '-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskPrivate 'unused.lock.json')))
    Invoke-RiceProbe (@('restore',$taskProject,'-r','win-x64','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskPrivate)+$taskArgs)
    Invoke-RiceProbe (@('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','--artifacts-path',$taskPrivate,'-o',$taskProduct)+$taskArgs)
    New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
    $taskSources=Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Engine.Physics/Grains'),(Join-Path $taskRoot 'src/Engine.Physics.RiceProbe') -File|
        ForEach-Object{[pscustomobject]@{File=$_.FullName.Substring($taskRoot.Length+1);Sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}}
    [pscustomobject]@{Runtime='CoreCLR';Solver=$Solver;Shape=$Shape;ShapeExplicit=$PSBoundParameters.ContainsKey('Shape');Packing=$Packing;Workers=$Workers;Load=$Load;Warmup=$Warmup;SourceHead=(& git -C $taskRoot rev-parse HEAD);Sources=$taskSources;
        PhysicsSha256=(Get-FileHash -LiteralPath (Join-Path $taskProduct 'Engine.Physics.dll')).Hash.ToLowerInvariant();
        ProbeSha256=(Get-FileHash -LiteralPath (Join-Path $taskProduct 'Engine.Physics.RiceProbe.dll')).Hash.ToLowerInvariant()}|
        ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $OutputDirectory 'product.json') -Encoding utf8
    foreach($taskCount in $Grains){
        $taskRun=@((Join-Path $taskProduct 'Engine.Physics.RiceProbe.dll'),'--grains',"$taskCount",'--ticks',"$Ticks",
            '--warmup',"$Warmup",'--output',(Join-Path $OutputDirectory "grains-$taskCount"))
        if(-not$Load-or$PSBoundParameters.ContainsKey('Solver')){$taskRun+=@('--solver',$Solver)}
        if($Solver-eq'local'){$taskRun+=@('--workers',"$Workers")}
        if(-not$Load-or$PSBoundParameters.ContainsKey('Shape')){$taskRun+=@('--shape',$Shape)}
        if($Packing-eq'matched'){$taskRun+=@('--packing',$Packing)}
        if($Load){$taskRun+=@('--load',$Load)}
        if($PSBoundParameters.ContainsKey('FixedHz')){$taskRun+=@('--fixed-hz',"$FixedHz")}
        if($PSBoundParameters.ContainsKey('BowlMotion')){$taskRun+=@('--bowl-motion',$BowlMotion.ToLowerInvariant())}
        if($PSBoundParameters.ContainsKey('AdaptiveProfile')){$taskRun+=@('--adaptive-profile',$AdaptiveProfile.ToLowerInvariant())}
        if($Identity-and($taskCount-eq1000-or$Load)){$taskRun+='--identity'}
        Invoke-RiceProbe $taskRun
    }
}finally{
    $taskResolved=[IO.Path]::GetFullPath($taskPrivate)
    $taskAllowed=[IO.Path]::GetFullPath((Join-Path $taskRoot '.cache/physics-rice-verify'))+[IO.Path]::DirectorySeparatorChar
    if(-not$taskResolved.StartsWith($taskAllowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Private cleanup escaped workspace.'}
    if(Test-Path -LiteralPath $taskResolved){
        $taskAncestor=Get-Item -LiteralPath $taskResolved -Force
        while($null-ne$taskAncestor){
            if($taskAncestor.Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Private cleanup refuses a reparse ancestor.'}
            if($taskAncestor.FullName.Equals($taskRoot,[StringComparison]::OrdinalIgnoreCase)){break};$taskAncestor=$taskAncestor.Parent
        }
        if(@(Get-ChildItem -LiteralPath $taskResolved -Force -Recurse)|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}){throw 'Private cleanup refuses reparse points.'}
        Remove-Item -LiteralPath $taskResolved -Recurse -Force
    }
}
Write-Host ('Rice report: '+$OutputDirectory)
