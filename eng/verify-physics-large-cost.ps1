#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','RefreshDiagnostics','Game','Verify','Receipt','Cost','Host','Console','Trial')][string]$Action='Verify',
    [ValidateSet('baseline','candidate')][string]$Variant='candidate',
    [string]$OutputDirectory='artifacts/physics-large-world/stage8-cost',
    [string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use output inside this checkout'}
$taskVariant=Join-Path $taskOutput $Variant
$taskWork=Join-Path $taskVariant '.work'
$mirror=Join-Path $taskWork 'cost-source';$build=Join-Path $taskWork 'cost-build'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($key in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')){Remove-Item -LiteralPath ('Env:'+ $key) -ErrorAction SilentlyContinue}
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe';$utf8=[Text.UTF8Encoding]::new($false)
$sample=Join-Path $build 'bin/Samples.PhysicsMutable/release_win-x64/Samples.PhysicsMutable.dll'
$console=Join-Path $build 'bin/Engine.DebugConsole/release_win-x64/Engine.DebugConsole.dll'
$projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable','Engine.Authoring','Engine.Commands','Engine.Course','Engine.Diagnostics','Engine.DebugConsole')
Push-Location -LiteralPath $taskRoot
try{
    if($Action -eq 'Build'){
        if(Test-Path -LiteralPath $mirror){throw 'Use a fresh build output'}
        [IO.Directory]::CreateDirectory($mirror)|Out-Null
        $files=@('Directory.Build.props','global.json','NuGet.Config')
        foreach($project in $projects){$files+=@(& rg --files ('src/'+$project));if($LASTEXITCODE){throw 'Source inventory failed'}}
        if($Variant -eq 'baseline'){
            $archive=Join-Path $taskWork 'baseline.zip'
            $paths=@('Directory.Build.props','global.json','NuGet.Config')+@($projects|ForEach-Object{'src/'+$_})
            & git archive --format=zip ('--output='+$archive) 9737b78 -- @paths
            if($LASTEXITCODE){throw 'Baseline archive failed'}
            [IO.Compression.ZipFile]::ExtractToDirectory($archive,$mirror)
            Remove-Item -LiteralPath $archive
            # Identical diagnostics, compiled against each frozen production.
            foreach($relative in @('src/Samples.PhysicsMutable/LargeMutableTrialChecks.cs','src/Samples.PhysicsMutable/LargeMutableCostChecks.cs','src/Samples.PhysicsMutable/LargeMutableHostCostChecks.cs','src/Samples.PhysicsMutable/LargeMutableBodyReceiptChecks.cs','src/Engine.DebugConsole/PhysicsDevelopmentClientCostChecks.cs')){
                Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination (Join-Path $mirror $relative)
            }
            $program=Join-Path $mirror 'src/Engine.DebugConsole/Program.cs'
            $text=[IO.File]::ReadAllText($program)
            $anchor='        if(args.Contains("--physics-development",StringComparer.Ordinal))'
            if(!$text.Contains($anchor)){throw 'Baseline diagnostic anchor missing'}
            $text=$text.Replace($anchor,'        if(args.Contains("--large-client-cost",StringComparer.Ordinal))return PhysicsDevelopmentClientCostChecks.Run(args);'+"`r`n"+$anchor)
            [IO.File]::WriteAllText($program,$text,$utf8)
        }else{
            foreach($relative in $files){$destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination}
        }
        $rows=@(Get-ChildItem -LiteralPath $mirror -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($mirror,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        foreach($entry in @(@{project='Samples.PhysicsMutable';development='true'},@{project='Engine.DebugConsole';development='false'})){
            $path=Join-Path $mirror ('src/'+$entry.project+'/'+$entry.project+'.csproj')
            $options=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$build,('-p:EnableGameDevelopment='+$entry.development),'-p:PublishAot=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $build ($entry.project+'.unused.lock.json'))))
            & $taskDotnet restore $path @options --source $env:NUGET_PACKAGES -v:minimal
            if($LASTEXITCODE){throw 'Offline restore failed'}
            & $taskDotnet build $path @options -c Release --no-restore -p:UseSharedCompilation=false -v:minimal
            if($LASTEXITCODE){throw 'Cost build failed'}
        }
        $products=@(foreach($folder in @((Split-Path $sample -Parent),(Split-Path $console -Parent))){Get-ChildItem -LiteralPath $folder -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($build,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}})
        $record=[ordered]@{status='passed';variant=$Variant;baseline='9737b78';configuration='Release';runtime='CoreCLR';rid='win-x64';source=$rows;products=$products;scope='Frozen production, shared focused diagnostics; only Sample and CPU Console project closures. Offline restore, ordinary JIT. No Lab/GPU/SDK/Native/full solution.'}
        [IO.File]::WriteAllText((Join-Path $taskVariant 'product-cost.json'),($record|ConvertTo-Json -Depth 10)+"`n",$utf8)
    }elseif($Action -eq 'RefreshDiagnostics'){
        if(!(Test-Path -LiteralPath $sample)){throw 'Build the frozen product first'}
        $diagnostics=@('src/Samples.PhysicsMutable/LargeMutableTrialChecks.cs','src/Samples.PhysicsMutable/LargeMutableBodyReceiptChecks.cs')
        foreach($relative in $diagnostics){Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination (Join-Path $mirror $relative)}
        $path=Join-Path $mirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj'
        $options=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$build,'-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $build 'Samples.PhysicsMutable.unused.lock.json')))
        & $taskDotnet build $path @options -c Release --no-restore -p:UseSharedCompilation=false -v:minimal
        if($LASTEXITCODE){throw 'Focused diagnostic refresh failed'}
        $rows=@(foreach($relative in $diagnostics){$file=Get-Item -LiteralPath (Join-Path $mirror $relative);[ordered]@{path=$relative;bytes=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        $production=@(Get-ChildItem -LiteralPath $mirror -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($mirror,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        $products=@(Get-ChildItem -LiteralPath (Split-Path $sample -Parent) -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($build,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
        $record=[ordered]@{status='passed';variant=$Variant;source=$production;diagnostics=$rows;products=$products;scope='Sample-only incremental focused diagnostic refresh; this action copies diagnostic source only. Source inventory includes any separately recorded production overlays.'}
        [IO.File]::WriteAllText((Join-Path $taskVariant 'diagnostic-refresh.json'),($record|ConvertTo-Json -Depth 10)+"`n",$utf8)
    }else{
        $run=[IO.Path]::GetFullPath((Join-Path $taskVariant $RunName))
        if(!$run.StartsWith($taskVariant+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $run)){throw 'Use a new run output'}
        if($Action -eq 'Game'){$env:DOTNET_TieredCompilation='0';try{& $taskDotnet $sample --large-mutable-verify --output $run}finally{Remove-Item -LiteralPath Env:DOTNET_TieredCompilation -ErrorAction SilentlyContinue}}
        elseif($Action -eq 'Console'){& $taskDotnet $console --large-client-cost --program $sample --dotnet $taskDotnet --output $run --variant $Variant}
        elseif($Action -eq 'Trial'){
            [IO.Directory]::CreateDirectory($run)|Out-Null
            foreach($case in @('burst1000','sleep4000')){
                $childOutput=Join-Path $run $case
                $start=[Diagnostics.ProcessStartInfo]::new($taskDotnet);$start.WorkingDirectory=$taskRoot;$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
                foreach($argument in @($sample,'--large-mutable-trial','--case',$case,'--output',$childOutput)){$start.ArgumentList.Add($argument)}
                $process=[Diagnostics.Process]::Start($start);$clock=[Diagnostics.Stopwatch]::StartNew();$samples=[Collections.Generic.List[object]]::new();$peak=[long]0
                try{
                    $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
                    while(!$process.WaitForExit(1000)){
                        if($clock.Elapsed.TotalSeconds -gt 240){throw 'Bounded trial timed out'}
                        if((Test-Path -LiteralPath (Join-Path $childOutput 'window-active.json'))-and!(Test-Path -LiteralPath (Join-Path $childOutput 'window-complete.json'))){
                            $process.Refresh();$peak=[Math]::Max($peak,$process.PrivateMemorySize64);$samples.Add([ordered]@{elapsedSeconds=$clock.Elapsed.TotalSeconds;privateMemoryBytes=$process.PrivateMemorySize64;workingSetBytes=$process.WorkingSet64})
                        }
                    }
                    [IO.Directory]::CreateDirectory($childOutput)|Out-Null
                    [IO.File]::WriteAllText((Join-Path $childOutput 'process.log'),$stdout.GetAwaiter().GetResult()+$stderr.GetAwaiter().GetResult(),$utf8)
                    $parent=[ordered]@{processId=$process.Id;exitCode=$process.ExitCode;sampledPrivatePeakBytes=$peak;samples=$samples.ToArray();scope='Parent one-second samples only inside child measured window; not an instantaneous peak. Sampling allocation is outside child all-thread totals.'}
                    [IO.File]::WriteAllText((Join-Path $childOutput 'parent-process.json'),($parent|ConvertTo-Json -Depth 6)+"`n",$utf8)
                    if($process.ExitCode){throw 'Trial failed'}
                }finally{if(!$process.HasExited){$process.Kill($true);$process.WaitForExit(10000)|Out-Null};$process.Dispose()}
            }
            $global:LASTEXITCODE=0
        }
        else{& $taskDotnet $sample --large-mutable-trial --case $(if($Action -eq 'Verify'){'verify'}elseif($Action -eq 'Receipt'){'receipt'}elseif($Action -eq 'Host'){'host'}else{'cost'}) --output $run}
        if($LASTEXITCODE){throw ($Action+' failed; see '+$run)}
    }
}finally{Pop-Location}
