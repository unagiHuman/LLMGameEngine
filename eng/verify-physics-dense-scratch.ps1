#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Refresh','Verify','Dense','DenseFixed','Phase','Divide','Local')][string]$Action='Verify',
    [ValidateSet('baseline','candidate')][string]$Variant='candidate',
    [string]$OutputDirectory='artifacts/physics-large-world/stage10-dense-scratch',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskBaseline='99bc953'
$taskUtf8=[Text.UTF8Encoding]::new($false)

function Assert-TaskPath([string]$Path,[string]$Parent){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    $taskParentAbsolute=[IO.Path]::GetFullPath($Parent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
    if(!$taskAbsolute.StartsWith($taskParentAbsolute+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
        throw ('Path must stay below '+$taskParentAbsolute+': '+$taskAbsolute)
    }
    # Existing directory links must not redirect the private mirror or output.
    $taskAncestor=$taskAbsolute
    while($taskAncestor -and $taskAncestor.StartsWith($taskParentAbsolute,[StringComparison]::OrdinalIgnoreCase)){
        if(Test-Path -LiteralPath $taskAncestor){
            if((Get-Item -LiteralPath $taskAncestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('Linked task path is not supported: '+$taskAncestor)}
        }
        if($taskAncestor -eq $taskParentAbsolute){break}
        $taskAncestor=Split-Path -Parent $taskAncestor
    }
    return $taskAbsolute
}

$taskOutput=Assert-TaskPath ([IO.Path]::GetFullPath($OutputDirectory,$taskRoot)) $taskRoot
$taskVariant=Assert-TaskPath (Join-Path $taskOutput $Variant) $taskOutput
$taskWork=Assert-TaskPath (Join-Path $taskVariant '.work') $taskVariant
$taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
$taskBuild=Assert-TaskPath (Join-Path $taskWork 'build') $taskWork
$taskRecord=Assert-TaskPath (Join-Path $taskVariant ('product-'+$RunName+'.json')) $taskVariant
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$taskSample=Assert-TaskPath (Join-Path $taskBuild 'bin/Samples.PhysicsMutable/release_win-x64/Samples.PhysicsMutable.dll') $taskBuild
$taskProjects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable')
$taskDiagnostics=@('src/Samples.PhysicsMutable/LargeMutableActiveCostChecks.cs','src/Samples.PhysicsMutable/LargeDynamicsDivideChecks.cs','src/Samples.PhysicsMutable/LargeContactLocalChecks.cs')
Push-Location -LiteralPath $taskRoot
try{
    if($Action -in @('Build','Refresh')){
        if(Test-Path -LiteralPath $taskRecord){throw 'Use a new product record name'}
        if($Action -eq 'Build'){
            if(Test-Path -LiteralPath $taskWork){throw 'Use a fresh build output'}
            [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
            $taskFiles=@('Directory.Build.props','global.json','NuGet.Config')
            foreach($taskProject in $taskProjects){
                $taskFiles+=@(& rg --files ('src/'+$taskProject))
                if($LASTEXITCODE){throw 'Source inventory failed'}
            }
            if($Variant -eq 'baseline'){
                $taskArchive=Assert-TaskPath (Join-Path $taskWork 'baseline.zip') $taskWork
                $taskPaths=@('Directory.Build.props','global.json','NuGet.Config')+@($taskProjects|ForEach-Object{'src/'+$_})
                & git -c ('safe.directory='+$taskRoot) archive --format=zip ('--output='+$taskArchive) $taskBaseline -- @taskPaths
                if($LASTEXITCODE){throw 'Baseline archive failed'}
                [IO.Compression.ZipFile]::ExtractToDirectory($taskArchive,$taskMirror)
                Remove-Item -LiteralPath $taskArchive
            }else{
                foreach($taskRelative in $taskFiles){
                    $taskSource=Assert-TaskPath (Join-Path $taskRoot $taskRelative) $taskRoot
                    $taskDestination=Assert-TaskPath (Join-Path $taskMirror $taskRelative) $taskMirror
                    [IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null
                    Copy-Item -LiteralPath $taskSource -Destination $taskDestination
                }
            }
        }elseif(!(Test-Path -LiteralPath $taskMirror)){throw 'Build the frozen source first'}
        # Both products receive the exact same focused diagnostics.
        foreach($taskRelative in $taskDiagnostics){
            $taskSource=Assert-TaskPath (Join-Path $taskRoot $taskRelative) $taskRoot
            $taskDestination=Assert-TaskPath (Join-Path $taskMirror $taskRelative) $taskMirror
            Copy-Item -LiteralPath $taskSource -Destination $taskDestination
        }
        $taskProgram=Assert-TaskPath (Join-Path $taskMirror 'src/Samples.PhysicsMutable/Program.cs') $taskMirror
        $taskText=[IO.File]::ReadAllText($taskProgram)
        $taskActiveHook='        if(args.Contains("--large-active-cost",StringComparer.Ordinal))return LargeMutableActiveCostChecks.Run(args);'
        if(!$taskText.Contains($taskActiveHook)){throw 'Shared active diagnostic hook missing'}
        $taskDivideHook='        if(args.Contains("--dynamics-divide-checks",StringComparer.Ordinal))return LargeDynamicsDivideChecks.Run(args);'
        if(!$taskText.Contains($taskDivideHook)){
            [IO.File]::WriteAllText($taskProgram,$taskText.Replace($taskActiveHook,$taskDivideHook+"`r`n"+$taskActiveHook),$taskUtf8)
        }
        $taskText=[IO.File]::ReadAllText($taskProgram)
        $taskLocalHook='        if(args.Contains("--contact-local-checks",StringComparer.Ordinal))return LargeContactLocalChecks.Run(args);'
        if(!$taskText.Contains($taskLocalHook)){
            [IO.File]::WriteAllText($taskProgram,$taskText.Replace($taskDivideHook,$taskLocalHook+"`r`n"+$taskDivideHook),$taskUtf8)
        }
        $taskPath=Assert-TaskPath (Join-Path $taskMirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj') $taskMirror
        $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,'-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
        if($Action -eq 'Build'){
            & $taskDotnet restore $taskPath @taskOptions --source $env:NUGET_PACKAGES -v:minimal
            if($LASTEXITCODE){throw 'Offline restore failed'}
        }
        & $taskDotnet build $taskPath @taskOptions -c Release --no-restore -p:UseSharedCompilation=false -v:minimal
        if($LASTEXITCODE){throw 'Focused build failed'}
        $taskRows=@(Get-ChildItem -LiteralPath $taskMirror -Recurse -File|Sort-Object FullName|ForEach-Object{
            [ordered]@{path=[IO.Path]::GetRelativePath($taskMirror,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
        })
        $taskProducts=@(Get-ChildItem -LiteralPath (Split-Path $taskSample -Parent) -File|Sort-Object FullName|ForEach-Object{
            [ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
        })
        $taskLedger=[ordered]@{status='passed';variant=$Variant;baseline=$taskBaseline;action=$Action;configuration='Release';runtime='CoreCLR';rid='win-x64';projects=$taskProjects;sharedDiagnostics=$taskDiagnostics;source=$taskRows;products=$taskProducts;scope='Stage10 frozen production plus identical focused diagnostics; eleven-project Sample closure only. Private mirror and build, offline restore, ordinary JIT for build and normal actions. DenseFixed disables TieredCompilation/PGO in its child only. Refresh copies diagnostic source and adds its Program hook only; any production overlay is separately recorded. No host/GPU/SDK/Native/full solution or repeated broad Stage9 cost windows.'}
        [IO.File]::WriteAllText($taskRecord,($taskLedger|ConvertTo-Json -Depth 8)+"`n",$taskUtf8)
    }else{
        if(!(Test-Path -LiteralPath $taskSample)){throw 'Build the frozen product first'}
        $taskRun=Assert-TaskPath (Join-Path $taskVariant $RunName) $taskVariant
        if(Test-Path -LiteralPath $taskRun){throw 'Use a new run output'}
        if($Action -eq 'Local'){
            & $taskDotnet $taskSample --contact-local-checks --output $taskRun
        }elseif($Action -eq 'Divide'){
            & $taskDotnet $taskSample --dynamics-divide-checks --output $taskRun
        }elseif($Action -in @('Dense','DenseFixed')){
            if($Action -eq 'DenseFixed'){$env:DOTNET_TieredCompilation='0';$env:DOTNET_TieredPGO='0'}
            try{& $taskDotnet $taskSample --large-active-cost --case dense-cost --output $taskRun}
            finally{
                if($Action -eq 'DenseFixed'){
                    Remove-Item -LiteralPath Env:DOTNET_TieredCompilation,Env:DOTNET_TieredPGO -ErrorAction SilentlyContinue
                }
            }
        }else{
            & $taskDotnet $taskSample --large-active-cost --case $Action.ToLowerInvariant() --output $taskRun
        }
        if($LASTEXITCODE){throw ($Action+' failed; see '+$taskRun)}
    }
}finally{Pop-Location}
