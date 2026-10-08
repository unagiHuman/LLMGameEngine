#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('BeforeBuild','CurrentBuild','Baseline','Compare','Verify')][string]$Action='Compare',
    [string]$BaselineCommit='2042da8',
    [string]$OutputDirectory='artifacts/physics-large-world/stage1',
    [ValidateSet('mutable-scale','mutable-pages','mutable-spatial','mutable-large','mutable-burst','mutable-sleep','mutable-position-reuse','mutable-id-order','mutable-plane-reuse','large-sphere-ccd','large-ragdoll-ecs','large-capsule-controller','large-static-position','large-mixed-shapes','mutable-fork')][string]$DiagnosticMode='mutable-scale',
    [string]$RunName='final'
)
$ErrorActionPreference='Stop'
$singleProductModes=@('large-mixed-shapes','mutable-fork')
if($Action -eq 'Verify' -and $DiagnosticMode -notin $singleProductModes){throw 'Verify is limited to single-product diagnostics'}
if($DiagnosticMode -in $singleProductModes -and $Action -notin @('CurrentBuild','Verify')){throw "$DiagnosticMode uses CurrentBuild then single-product Verify"}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use task output inside this checkout'}
$taskWork=Join-Path $taskOutput '.work'
$projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Physics.CostProbe')
$paths=@('Directory.Build.props','global.json','NuGet.Config','src/Samples.PhysicsController/RagdollMixedScene.cs')+@($projects|ForEach-Object{'src/'+$_})
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_TieredCompilation='0'
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
Push-Location -LiteralPath $taskRoot
try {
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    if($Action -in @('BeforeBuild','CurrentBuild')){
        $variant=if($Action -eq 'BeforeBuild'){'before'}else{'current'}
        $mirror=Join-Path $taskWork ($variant+'-source');$build=Join-Path $taskWork ($variant+'-build')
        [IO.Directory]::CreateDirectory($mirror)|Out-Null
        if($variant -eq 'before'){
            $archive=Join-Path $taskWork 'before-source.zip'
            $start=[Diagnostics.ProcessStartInfo]::new('git');$start.UseShellExecute=$false;$start.RedirectStandardOutput=$true;$start.CreateNoWindow=$true
            foreach($argument in @('archive','--format=zip',$BaselineCommit)+$paths){$start.ArgumentList.Add($argument)}
            $process=[Diagnostics.Process]::Start($start);$stream=[IO.File]::Create($archive)
            try{$process.StandardOutput.BaseStream.CopyTo($stream)}finally{$stream.Dispose()}
            $process.WaitForExit();if($process.ExitCode -ne 0){throw 'Baseline source archive failed'};$process.Dispose()
            $zip=[IO.Compression.ZipFile]::OpenRead($archive)
            try{foreach($entry in $zip.Entries){$destination=[IO.Path]::GetFullPath((Join-Path $mirror $entry.FullName));if(!$destination.StartsWith($mirror+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Archive path escaped source mirror'}}}finally{$zip.Dispose()}
            [IO.Compression.ZipFile]::ExtractToDirectory($archive,$mirror,$true)
        }else{
            $currentFiles=@('Directory.Build.props','global.json','NuGet.Config','src/Samples.PhysicsController/RagdollMixedScene.cs')
            foreach($project in $projects){$currentFiles+=@(& rg --files ('src/'+$project));if($LASTEXITCODE -ne 0){throw 'Source inventory failed'}}
            foreach($relative in $currentFiles){$destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force}
        }
        # Baseline uses identical current diagnostic source, never candidate production.
        foreach($relative in @(& rg --files src/Engine.Physics.CostProbe)){
            $destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force
        }
        $source=@(Get-ChildItem -LiteralPath $mirror -Recurse -File|Sort-Object FullName|ForEach-Object{@{path=[IO.Path]::GetRelativePath($mirror,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
        & $taskDotnet build (Join-Path $mirror 'src/Engine.Physics.CostProbe/Engine.Physics.CostProbe.csproj') -c Release -r win-x64 -m:1 -nr:false --artifacts-path $build -p:EnableGameDevelopment=true -p:PublishAot=false -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -v:minimal
        if($LASTEXITCODE -ne 0){throw 'Minimal build failed'}
        $product=Join-Path $build 'bin/Engine.Physics.CostProbe/release_win-x64'
        $products=@(Get-ChildItem -LiteralPath $product -File|Sort-Object Name|ForEach-Object{@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
        $record=@{status='passed';baselineCommit=$BaselineCommit;variant=$variant;scope='Minimal six-project raw Git baseline / current mirror, identical current diagnostic source, Release win-x64 CoreCLR';source=$source;products=$products}
        [IO.File]::WriteAllText((Join-Path $taskOutput ('product-'+$variant+'.json')),($record|ConvertTo-Json -Depth 12).Replace("`r`n","`n")+"`n")
    }else{
        $before=Join-Path $taskWork 'before-build/bin/Engine.Physics.CostProbe/release_win-x64'
        $after=Join-Path $taskWork 'current-build/bin/Engine.Physics.CostProbe/release_win-x64'
        if($Action -eq 'Verify'){$before=$after}
        $hostDirectory=if($Action -eq 'Baseline'){$before}else{$after}
        $runOutput=[IO.Path]::GetFullPath((Join-Path $taskOutput $RunName))
        if(!$runOutput.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $runOutput)){throw 'Use new run inside task output'}
        $arguments=@((Join-Path $hostDirectory 'Engine.Physics.CostProbe.dll'),'--mode',$DiagnosticMode,'--before',$before,'--output',$runOutput)
        if($Action -eq 'Compare'){$arguments+=@('--after',$after)}
        & $taskDotnet @arguments
        if($LASTEXITCODE -ne 0){throw 'Mutable scale diagnostic failed'}
    }
}finally{Pop-Location}
