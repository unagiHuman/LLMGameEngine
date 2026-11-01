#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Refresh','Phase','Verify','Cost','Boundary','Dense','DenseFixed','Projection')][string]$Action='Verify',
    [ValidateSet('baseline','candidate')][string]$Variant='candidate',
    [string]$OutputDirectory='artifacts/physics-large-world/stage9-active-cost',
    [string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use output inside this checkout'}
$taskVariant=Join-Path $taskOutput $Variant
$taskWork=Join-Path $taskVariant '.work'
$taskMirror=Join-Path $taskWork 'source';$taskBuild=Join-Path $taskWork 'build'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')){Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue}
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe';$taskUtf8=[Text.UTF8Encoding]::new($false)
$taskSample=Join-Path $taskBuild 'bin/Samples.PhysicsMutable/release_win-x64/Samples.PhysicsMutable.dll'
$taskProjects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable')
Push-Location -LiteralPath $taskRoot
try{
    if($Action -in @('Build','Refresh')){
        $taskDiagnostics=@('src/Samples.PhysicsMutable/LargeMutableActiveCostChecks.cs','src/Samples.PhysicsMutable/LargeShapePoseChecks.cs','src/Samples.PhysicsMutable/LargeFrictionProjectionChecks.cs')
        if($Action -eq 'Build'){
            if(Test-Path -LiteralPath $taskMirror){throw 'Use a fresh build output'}
            [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
            $taskFiles=@('Directory.Build.props','global.json','NuGet.Config')
            foreach($taskProject in $taskProjects){$taskFiles+=@(& rg --files ('src/'+$taskProject));if($LASTEXITCODE){throw 'Source inventory failed'}}
            if($Variant -eq 'baseline'){
                $taskArchive=Join-Path $taskWork 'baseline.zip'
                $taskPaths=@('Directory.Build.props','global.json','NuGet.Config')+@($taskProjects|ForEach-Object{'src/'+$_})
                & git archive --format=zip ('--output='+$taskArchive) 3032a9a -- @taskPaths
                if($LASTEXITCODE){throw 'Baseline archive failed'}
                [IO.Compression.ZipFile]::ExtractToDirectory($taskArchive,$taskMirror)
                Remove-Item -LiteralPath $taskArchive
            }else{
                foreach($taskRelative in $taskFiles){$taskDestination=Join-Path $taskMirror $taskRelative;[IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $taskRelative) -Destination $taskDestination}
            }
        }elseif(!(Test-Path -LiteralPath $taskSample)){throw 'Build the frozen product first'}
        foreach($taskRelative in $taskDiagnostics){Copy-Item -LiteralPath (Join-Path $taskRoot $taskRelative) -Destination (Join-Path $taskMirror $taskRelative)}
        $taskProgram=Join-Path $taskMirror 'src/Samples.PhysicsMutable/Program.cs'
        $taskText=[IO.File]::ReadAllText($taskProgram)
        $taskAnchor='        if(args.Contains("--large-mutable-trial",StringComparer.Ordinal))'
        $taskHook='        if(args.Contains("--large-active-cost",StringComparer.Ordinal))return LargeMutableActiveCostChecks.Run(args);'
        if(!$taskText.Contains($taskHook)){
            if(!$taskText.Contains($taskAnchor)){throw 'Diagnostic anchor missing'}
            [IO.File]::WriteAllText($taskProgram,$taskText.Replace($taskAnchor,$taskHook+"`r`n"+$taskAnchor),$taskUtf8)
        }
        $taskBoundaryHook='        if(args.Contains("--shape-pose-checks",StringComparer.Ordinal))return LargeShapePoseChecks.Run(args);'
        $taskText=[IO.File]::ReadAllText($taskProgram)
        if(!$taskText.Contains($taskBoundaryHook)){[IO.File]::WriteAllText($taskProgram,$taskText.Replace($taskHook,$taskBoundaryHook+"`r`n"+$taskHook),$taskUtf8)}
        $taskProjectionHook='        if(args.Contains("--friction-projection-checks",StringComparer.Ordinal))return LargeFrictionProjectionChecks.Run(args);'
        $taskText=[IO.File]::ReadAllText($taskProgram)
        if(!$taskText.Contains($taskProjectionHook)){[IO.File]::WriteAllText($taskProgram,$taskText.Replace($taskBoundaryHook,$taskProjectionHook+"`r`n"+$taskBoundaryHook),$taskUtf8)}
        $taskPath=Join-Path $taskMirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj'
        $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,'-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
        if($Action -eq 'Build'){
            & $taskDotnet restore $taskPath @taskOptions --source $env:NUGET_PACKAGES -v:minimal
            if($LASTEXITCODE){throw 'Offline restore failed'}
        }
        & $taskDotnet build $taskPath @taskOptions -c Release --no-restore -p:UseSharedCompilation=false -v:minimal
        if($LASTEXITCODE){throw 'Focused build failed'}
        $taskRows=@(Get-ChildItem -LiteralPath $taskMirror -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskMirror,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        $taskProducts=@(Get-ChildItem -LiteralPath (Split-Path $taskSample -Parent) -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        $taskRecord=[ordered]@{status='passed';variant=$Variant;baseline='3032a9a';action=$Action;configuration='Release';runtime='CoreCLR';rid='win-x64';source=$taskRows;products=$taskProducts;scope='Frozen production plus shared focused diagnostic; Sample project closure only. Offline restore, ordinary JIT. No host/GPU/SDK/Native/full solution. Refresh copies diagnostic only; any production overlay is separately recorded.'}
        [IO.File]::WriteAllText((Join-Path $taskVariant ('product-'+$RunName+'.json')),($taskRecord|ConvertTo-Json -Depth 8)+"`n",$taskUtf8)
    }else{
        $taskRun=[IO.Path]::GetFullPath((Join-Path $taskVariant $RunName))
        if(!$taskRun.StartsWith($taskVariant+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskRun)){throw 'Use a new run output'}
        if($Action -eq 'Projection'){
            & $taskDotnet $taskSample --friction-projection-checks --output $taskRun
        }elseif($Action -in @('Dense','DenseFixed')){
            if($Action -eq 'DenseFixed'){$env:DOTNET_TieredCompilation='0';$env:DOTNET_TieredPGO='0'}
            & $taskDotnet $taskSample --large-active-cost --case dense-cost --output $taskRun
        }elseif($Action -eq 'Boundary'){
            & $taskDotnet $taskSample --shape-pose-checks --output $taskRun
        }else{
            & $taskDotnet $taskSample --large-active-cost --case $Action.ToLowerInvariant() --output $taskRun
        }
        if($LASTEXITCODE){throw ($Action+' failed; see '+$taskRun)}
    }
}finally{Pop-Location}
