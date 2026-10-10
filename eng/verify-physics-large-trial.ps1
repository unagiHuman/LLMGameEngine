#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CurrentBuild','Verify','Trial','Startup')][string]$Action='Verify',
    [string]$OutputDirectory='artifacts/physics-large-world/stage7-trial',
    [string]$RunName='final',
    [string]$RunnerProgram,
    [string]$RunnerSource
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use task output inside this checkout'}
$taskWork=Join-Path $taskOutput '.work'
$projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable')
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$jitOverrides=@('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')
foreach($key in $jitOverrides){[Environment]::SetEnvironmentVariable($key,$null,'Process')}
function Get-LargeTrialHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-LargeTrialRowsHash($Rows){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes((@($Rows|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256})-join "`n")+"`n")))}
function Invoke-LargeTrialChild([string]$Case,[string]$RunOutput,[string[]]$Extra=@()){
    if(Test-Path -LiteralPath $RunOutput){throw 'Child output must be new'}
    $start=[Diagnostics.ProcessStartInfo]::new($taskDotnet);$start.WorkingDirectory=$taskRoot;$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    foreach($key in $jitOverrides){$start.Environment.Remove($key)|Out-Null}
    foreach($argument in (@((Join-Path $product 'Samples.PhysicsMutable.dll'),'--large-mutable-trial','--case',$Case,'--output',$RunOutput)+$Extra)){$start.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::Start($start);$clock=[Diagnostics.Stopwatch]::StartNew();$samples=[Collections.Generic.List[object]]::new();$peak=[long]0
    try{
        $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        while(!$process.WaitForExit(1000)){
            if($clock.Elapsed.TotalSeconds -gt 240){$process.Kill($true);throw 'Trial child exceeded bounded 240s limit'}
            if((Test-Path -LiteralPath (Join-Path $RunOutput 'window-active.json'))-and!(Test-Path -LiteralPath (Join-Path $RunOutput 'window-complete.json'))){
                $process.Refresh();$private=$process.PrivateMemorySize64;$peak=[Math]::Max($peak,$private)
                $samples.Add([ordered]@{parentElapsedSeconds=$clock.Elapsed.TotalSeconds;privateMemoryBytes=$private;workingSetBytes=$process.WorkingSet64})
            }
        }
        $clock.Stop();$lines=$stdout.GetAwaiter().GetResult()+$stderr.GetAwaiter().GetResult()
        if(!(Test-Path -LiteralPath $RunOutput)){[IO.Directory]::CreateDirectory($RunOutput)|Out-Null}
        [IO.File]::WriteAllText((Join-Path $RunOutput 'process.log'),$lines,$taskUtf8)
        $record=[ordered]@{case=$Case;processId=$process.Id;exitCode=$process.ExitCode;wallMilliseconds=$clock.Elapsed.TotalMilliseconds;sampledPrivatePeakBytes=if($samples.Count){$peak}else{$null};sampleCount=$samples.Count;intervalSeconds=1;samples=$samples.ToArray();scope='Parent samples actual child private/working bytes only while window-active exists and window-complete does not. Sampling allocation is outside child all-thread totals. Private peak is sampled at one-second intervals, not an exact instantaneous maximum; constructor/warm and explicit Save/Load are excluded. Child peak WorkingSet is separately a process lifetime peak.'}
        [IO.File]::WriteAllText((Join-Path $RunOutput 'parent-process.json'),($record|ConvertTo-Json -Depth 10)+"`n",$taskUtf8)
        if($process.ExitCode -ne 0){throw ('Large trial failed: '+$Case+'; see '+$RunOutput)}
    }finally{if(!$process.HasExited){$process.Kill($true);$process.WaitForExit(10000)|Out-Null};$process.Dispose()}
}
Push-Location -LiteralPath $taskRoot
try {
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    $mirror=Join-Path $taskWork 'current-source';$build=Join-Path $taskWork 'current-build';$product=Join-Path $build 'bin/Samples.PhysicsMutable/release_win-x64'
    if($Action -eq 'CurrentBuild'){
        [IO.Directory]::CreateDirectory($mirror)|Out-Null
        $currentFiles=@('Directory.Build.props','global.json','NuGet.Config')
        foreach($project in $projects){$currentFiles+=@(& rg --files ('src/'+$project));if($LASTEXITCODE -ne 0){throw 'Source inventory failed'}}
        foreach($relative in $currentFiles){$destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force}
        $source=@($currentFiles|Sort-Object -CaseSensitive|ForEach-Object{$path=Join-Path $mirror $_;[ordered]@{path=$_.Replace('\','/');bytes=(Get-Item -LiteralPath $path).Length;sha256=Get-LargeTrialHash $path}})
        $sourceProjects=@(foreach($project in $projects){$prefix='src/'+$project+'/';$rows=@($source|Where-Object{$_.path.StartsWith($prefix,[StringComparison]::Ordinal)});[ordered]@{project=$project;files=$rows.Count;bytes=($rows|Measure-Object bytes -Sum).Sum;sha256=Get-LargeTrialRowsHash $rows}})
        $projectPath=Join-Path $mirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj'
        $privateRestore=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $build 'unused-private.lock.json')))
        & $taskDotnet restore $projectPath -r win-x64 -m:1 -nr:false --artifacts-path $build -p:EnableGameDevelopment=true -p:PublishAot=false -p:NuGetAudit=false --source $env:NUGET_PACKAGES @privateRestore -v:minimal
        if($LASTEXITCODE -ne 0){throw 'Actual Sample trial private offline restore failed'}
        & $taskDotnet build $projectPath -c Release -r win-x64 -m:1 -nr:false --artifacts-path $build -p:EnableGameDevelopment=true -p:PublishAot=false -p:NuGetAudit=false -p:UseSharedCompilation=false --no-restore @privateRestore -v:minimal
        if($LASTEXITCODE -ne 0){throw 'Actual Sample trial minimal build failed'}
        $products=@(Get-ChildItem -LiteralPath $product -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($product,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Get-LargeTrialHash $_.FullName}})
        $record=[ordered]@{status='passed';checkpoint='421df54';configuration='Release';runtime='CoreCLR';rid='win-x64';sourceFileCount=$source.Count;sourceSha256=Get-LargeTrialRowsHash $source;sourceProjects=$sourceProjects;helperSha256=Get-LargeTrialHash $PSCommandPath;products=$products;scope='Actual Samples.PhysicsMutable eleven-project closure, one private current build. Trial uses ordinary tiered JIT environment and natural GC. No baseline, Console, Lab, SDK build, Native or repeated previous suite.'}
        [IO.File]::WriteAllText((Join-Path $taskOutput 'product-current.json'),($record|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
    }else{
        $runOutput=[IO.Path]::GetFullPath((Join-Path $taskOutput $RunName));if(!$runOutput.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $runOutput)){throw 'Use new run inside task output'}
        if($Action -eq 'Verify'){Invoke-LargeTrialChild 'verify' $runOutput}
        elseif($Action -eq 'Trial'){
            [IO.Directory]::CreateDirectory($runOutput)|Out-Null
            Invoke-LargeTrialChild 'burst1000' (Join-Path $runOutput 'burst1000')
            Invoke-LargeTrialChild 'sleep4000' (Join-Path $runOutput 'sleep4000')
        }else{
            $runner=if($RunnerProgram){[IO.Path]::GetFullPath($RunnerProgram,$taskRoot)}else{Join-Path $product 'Samples.PhysicsMutable.dll'}
            $logic=if($RunnerSource){[IO.Path]::GetFullPath($RunnerSource,$taskRoot)}else{Join-Path (Split-Path -Parent $runner) 'Content/PhysicsMutableLogic.cs'}
            if(!(Test-Path -LiteralPath $runner -PathType Leaf)-or!(Test-Path -LiteralPath $logic -PathType Leaf)){throw 'Supply actual runner DLL and its compiled source file'}
            Invoke-LargeTrialChild 'startup' $runOutput @('--startup-program',$runner,'--startup-source',$logic,'--dotnet',$taskDotnet)
        }
    }
}finally{Pop-Location}
