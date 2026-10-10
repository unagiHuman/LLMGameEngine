#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$BuildOnly
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SdkRoot,$taskRoot))
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskArtifacts=Join-Path $taskRoot 'artifacts'
if(-not $OutputDirectory.StartsWith($taskArtifacts+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use a new isolation output directory under artifacts.'}
Assert-EngineBuildDirectory $OutputDirectory $taskArtifacts -SkipSubtree
if(Test-Path -LiteralPath $OutputDirectory){throw 'Isolation output must be a fresh directory.'}
if($OutputDirectory -ieq $SdkRoot -or $OutputDirectory.StartsWith($SdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Isolation output must be outside the original SDK.'}
Assert-EngineBuildDirectory $SdkRoot $SdkRoot -SkipSubtree
foreach($taskFile in @($Dotnet,(Join-Path $SdkRoot 'binary-sdk.json'),(Join-Path $SdkRoot 'new-game.ps1'),(Join-Path $SdkRoot 'build-game.ps1'))){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw 'Dotnet and a complete exported SDK are required.'}}
$taskPwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskUtf8=[Text.UTF8Encoding]::new($false)
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskReports=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new()
$taskOperations=[Collections.Generic.List[object]]::new();$taskBuilds=[Collections.Generic.List[object]]::new()
$taskFailure=$null;$taskCopyFiles=0;$taskSdkHash=$null;$taskRelocatedSdk=$null;$taskHeldSources=$null;$taskCpuExecuted=$false
$script:IsoPackages=$null;$script:IsoCliHome=$null;$script:IsoHttpCache=$null
function Hash-Iso([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Relative-Iso([string]$Path){[IO.Path]::GetRelativePath($OutputDirectory,$Path).Replace('\','/')}
function Check-Iso([string]$Name,[bool]$Passed,$Details=$null){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;details=$Details});if(-not $Passed){throw ('Isolation check failed: '+$Name)}}
function Inside-Iso([string]$Path,[string]$Boundary){$taskAbsolute=[IO.Path]::GetFullPath($Path);$taskBoundary=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Boundary));$taskAbsolute -ieq $taskBoundary -or $taskAbsolute.StartsWith($taskBoundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)}
function Assert-IsoFixturePath([string]$Path){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    if($taskAbsolute -ieq $OutputDirectory -or -not(Inside-Iso $taskAbsolute $OutputDirectory)){throw 'Isolation mutation escaped its private fixture directory.'}
    Assert-EngineBuildDirectory $taskAbsolute $OutputDirectory -SkipSubtree
    return $taskAbsolute
}
function Get-IsoTreePaths([string]$Directory){
    $taskPending=[Collections.Generic.Stack[string]]::new();$taskPending.Push($Directory)
    while($taskPending.Count){
        $taskDirectory=$taskPending.Pop()
        foreach($taskEntry in [IO.Directory]::EnumerateFileSystemEntries($taskDirectory)){
            if(-not(Inside-Iso $taskEntry $Directory)){throw 'Isolation tree entry escaped its root.'}
            $taskAttributes=[IO.File]::GetAttributes($taskEntry)
            if($taskAttributes -band [IO.FileAttributes]::ReparsePoint){throw 'Isolation trees must not contain redirected entries.'}
            if($taskAttributes -band [IO.FileAttributes]::Directory){$taskPending.Push($taskEntry)}else{$taskEntry}
        }
    }
}
function Get-IsoInventory([string]$Directory){
    @(Get-IsoTreePaths $Directory | Sort-Object -CaseSensitive | ForEach-Object {[ordered]@{path=[IO.Path]::GetRelativePath($Directory,$_).Replace('\','/');sha256=Hash-Iso $_;bytes=([IO.FileInfo]::new($_)).Length}})
}
function Same-IsoInventory($Before,$After){($Before | ConvertTo-Json -Depth 6 -Compress) -ceq ($After | ConvertTo-Json -Depth 6 -Compress)}
function Copy-IsoSdk([string]$Source,[string]$Destination){
    $taskTarget=Assert-IsoFixturePath $Destination
    $null=[IO.Directory]::CreateDirectory($taskTarget)
    $taskPending=[Collections.Generic.Stack[string]]::new();$taskPending.Push($Source)
    $taskCount=0
    while($taskPending.Count){foreach($taskEntry in [IO.Directory]::EnumerateFileSystemEntries($taskPending.Pop())){
        $taskAttributes=[IO.File]::GetAttributes($taskEntry)
        if($taskAttributes -band [IO.FileAttributes]::ReparsePoint){throw 'The original SDK copy rejects redirected entries.'}
        $taskCopy=Assert-IsoFixturePath (Join-Path $taskTarget ([IO.Path]::GetRelativePath($Source,$taskEntry)))
        if($taskAttributes -band [IO.FileAttributes]::Directory){$null=[IO.Directory]::CreateDirectory($taskCopy);$taskPending.Push($taskEntry)}
        else{[IO.File]::Copy($taskEntry,$taskCopy,$false);$taskCount++}
    }}
    return $taskCount
}
function Move-IsoTree([string]$Source,[string]$Destination){
    $taskFrom=Assert-IsoFixturePath $Source;$taskTo=Assert-IsoFixturePath $Destination
    if(-not(Test-Path -LiteralPath $taskFrom -PathType Container) -or (Test-Path -LiteralPath $taskTo)){throw 'Isolation move requires an existing source and a new destination.'}
    # Walk safely before the native PowerShell move; both canonical endpoints
    # were checked against the explicitly created verifier output directory.
    $taskFiles=@(Get-IsoTreePaths $taskFrom)
    Move-Item -LiteralPath $taskFrom -Destination $taskTo
    $taskOperations.Add([ordered]@{operation='move-private-tree';source=Relative-Iso $taskFrom;destination=Relative-Iso $taskTo;checkedFiles=$taskFiles.Count})
}
function Write-IsoFixture([string]$Path,[byte[]]$Bytes){
    $taskPath=Assert-IsoFixturePath $Path
    if([IO.File]::Exists($taskPath)){$taskAttributes=[IO.File]::GetAttributes($taskPath);[IO.File]::SetAttributes($taskPath,($taskAttributes -band (-bnot [IO.FileAttributes]::ReadOnly)))}
    [IO.File]::WriteAllBytes($taskPath,$Bytes)
}
function Remove-IsoGameBuildState([string]$GameRoot){
    $taskGame=Assert-IsoFixturePath $GameRoot
    foreach($taskLeaf in @('obj','bin')){
        $taskPath=Assert-IsoFixturePath (Join-Path $taskGame $taskLeaf)
        if([IO.Path]::GetDirectoryName($taskPath) -ine $taskGame -or [IO.Path]::GetFileName($taskPath) -cne $taskLeaf){throw 'Only the private generated game bin/obj may be removed.'}
        if(Test-Path -LiteralPath $taskPath){
            if(-not(Test-Path -LiteralPath $taskPath -PathType Container)){throw 'Private build state must be a directory.'}
            $taskFiles=@(Get-IsoTreePaths $taskPath)
            Remove-Item -LiteralPath $taskPath -Recurse -Force
            $taskOperations.Add([ordered]@{operation='remove-private-game-build-state';path=Relative-Iso $taskPath;checkedFiles=$taskFiles.Count})
        }
    }
}
function Set-IsoConsumer([string]$Name){
    $taskConsumer=Assert-IsoFixturePath (Join-Path $OutputDirectory ('consumer-'+$Name))
    if(Test-Path -LiteralPath $taskConsumer){throw 'Each isolation consumer cache must begin empty.'}
    $script:IsoPackages=Join-Path $taskConsumer 'packages';$script:IsoCliHome=Join-Path $taskConsumer 'dotnet-home';$script:IsoHttpCache=Join-Path $taskConsumer 'http-cache'
    foreach($taskDirectory in @($script:IsoPackages,$script:IsoCliHome,$script:IsoHttpCache)){$null=[IO.Directory]::CreateDirectory((Assert-IsoFixturePath $taskDirectory))}
}
function Invoke-Iso {
    param([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$WorkingDirectory=$OutputDirectory,[int]$ExpectedExit=0)
    Write-Host ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$WorkingDirectory
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['NUGET_PACKAGES']=$script:IsoPackages;$taskStart.Environment['NUGET_HTTP_CACHE_PATH']=$script:IsoHttpCache;$taskStart.Environment['DOTNET_CLI_HOME']=$script:IsoCliHome
    $taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1';$null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=$null;$taskPid=$null;$taskExit=$null;$taskOut='';$taskError='';$taskStartFailure=$null;$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{
        $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskPid=$taskProcess.Id
        $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not $taskProcess.WaitForExit(600000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw ($Name+' timed out.')}
        $taskExit=$taskProcess.ExitCode;$taskOut=$taskStdout.GetAwaiter().GetResult();$taskError=$taskStderr.GetAwaiter().GetResult()
    }catch{$taskStartFailure=$_.Exception.ToString()}finally{if($taskProcess){$taskProcess.Dispose()};$taskWatch.Stop()}
    $taskOutPath=Join-Path $OutputDirectory ($Name+'.stdout.log');$taskErrorPath=Join-Path $OutputDirectory ($Name+'.stderr.log')
    [IO.File]::WriteAllText($taskOutPath,$taskOut,$taskUtf8);[IO.File]::WriteAllText($taskErrorPath,$taskError,$taskUtf8)
    $taskCommand=[ordered]@{name=$Name;processId=$taskPid;executable=$Executable;executableSha256=Hash-Iso $Executable;arguments=$Arguments;workingDirectory=$WorkingDirectory;exitCode=$taskExit;expectedExit=$ExpectedExit;failure=$taskStartFailure;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;nugetPackages=$script:IsoPackages;stdout=Relative-Iso $taskOutPath;stdoutSha256=Hash-Iso $taskOutPath;stderr=Relative-Iso $taskErrorPath;stderrSha256=Hash-Iso $taskErrorPath}
    $taskCommands.Add($taskCommand)
    if($taskExit -ne $ExpectedExit -or $taskStartFailure){throw ($Name+' failed; see '+$taskOutPath+' and '+$taskErrorPath)}
    return $taskCommand
}
function Read-IsoReport([string]$Name,[string]$Directory,$Command){
    $taskPath=Join-Path $Directory 'report.json';$taskReport=Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json -Depth 100
    $taskCount=if($taskReport.checks -is [array]){@($taskReport.checks).Count}else{[int]$taskReport.checks}
    $taskReports.Add([ordered]@{name=$Name;runtime=$taskReport.runtime;processId=$taskReport.processId;status=$taskReport.status;checks=$taskCount;report=Relative-Iso $taskPath;reportSha256=Hash-Iso $taskPath})
    Check-Iso ($Name+'-report') ($taskReport.status -ceq 'passed' -and $taskReport.runtime -ceq 'CoreCLR' -and $taskReport.processId -eq $Command.processId -and $null -eq $taskReport.failure -and $taskCount -gt 0)
    if($taskReport.checks -is [array]){Check-Iso ($Name+'-raw-checks') (@($taskReport.checks | Where-Object {$_.passed -isnot [bool] -or -not $_.passed}).Count -eq 0)}
    return $taskReport
}
function Compare-IsoBytes([string]$Name,[string]$Expected,[string]$Actual){
    $taskA=[IO.File]::ReadAllBytes($Expected);$taskB=[IO.File]::ReadAllBytes($Actual);$taskSame=[Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$taskSame;bytes=$taskA.Length;expected=Relative-Iso $Expected;actual=Relative-Iso $Actual;expectedSha256=Hash-Iso $Expected;actualSha256=Hash-Iso $Actual})
    if(-not $taskSame){throw ('All bytes differ: '+$Name)}
}
function Confirm-IsoGraph([string]$Name,[string]$Project,[string]$CopiedSdk){
    $taskGame=[IO.Path]::GetDirectoryName($Project)
    $taskCommand=Invoke-Iso ($Name+'-evaluate') $Dotnet @('msbuild',$Project,'-nologo','-p:Configuration=Release','-p:RuntimeIdentifier=win-x64','-p:PublishAot=false','-getItem:ProjectReference,Reference,Compile','-getProperty:MSBuildAllProjects') $taskGame
    $taskEvaluation=Get-Content -LiteralPath (Join-Path $OutputDirectory $taskCommand.stdout) -Raw | ConvertFrom-Json -Depth 100
    Check-Iso ($Name+'-zero-ProjectReference') (@($taskEvaluation.Items.ProjectReference).Count -eq 0)
    foreach($taskItem in @($taskEvaluation.Items.Compile)){
        Check-Iso ($Name+'-Compile-'+$taskItem.Identity) ((Inside-Iso $taskItem.FullPath $taskGame) -and -not(Inside-Iso $taskItem.FullPath $CopiedSdk)) $taskItem.FullPath
    }
    foreach($taskItem in @($taskEvaluation.Items.Reference | Where-Object {$_.Identity.StartsWith('Engine.',[StringComparison]::Ordinal)})){Check-Iso ($Name+'-DLL-'+$taskItem.Identity) ($taskItem.HintPath -and (Inside-Iso $taskItem.HintPath (Join-Path $CopiedSdk 'lib'))) $taskItem.HintPath}
    foreach($taskImport in ([string]$taskEvaluation.Properties.MSBuildAllProjects).Split(';',[StringSplitOptions]::RemoveEmptyEntries)){
        Check-Iso ($Name+'-no-source-import') (-not(Inside-Iso $taskImport (Join-Path $taskRoot 'src')) -and $taskImport -ine (Join-Path $taskRoot 'Directory.Build.props') -and $taskImport -ine (Join-Path $taskRoot 'Directory.Build.targets')) $taskImport
    }
    $taskAssetsPath=Join-Path $taskGame 'obj/project.assets.json';$taskAssets=Get-Content -LiteralPath $taskAssetsPath -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    Check-Iso ($Name+'-no-Restore-projects') (@($taskAssets.libraries.Values | Where-Object type -CEQ 'project').Count -eq 0)
    $taskFeeds=@($taskAssets.project.restore.sources.Keys)
    Check-Iso ($Name+'-offline-feed') ($taskFeeds.Count -eq 1 -and [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($taskFeeds[0])) -ieq (Join-Path $CopiedSdk 'packages')) $taskFeeds
    foreach($taskFolder in $taskAssets.packageFolders.Keys){Check-Iso ($Name+'-private-cache') ([IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($taskFolder)) -ieq $script:IsoPackages) $taskFolder}
    Copy-Item -LiteralPath $taskAssetsPath -Destination (Assert-IsoFixturePath (Join-Path $OutputDirectory ($Name+'.project.assets.json')))
}
function Build-Iso([string]$Name,[string]$Project,[string]$CopiedSdk,[string]$Products,[string]$Binlog){
    $null=Invoke-Iso $Name $taskPwsh @('-NoProfile','-File',(Join-Path $CopiedSdk 'build-game.ps1'),'-Project',$Project,'-Runtime','CoreCLR','-OutputDirectory',$Products,'-Dotnet',$Dotnet,'-BinaryLog',$Binlog) ([IO.Path]::GetDirectoryName($Project))
    Check-Iso ($Name+'-binlog') (Test-Path -LiteralPath $Binlog -PathType Leaf)
    Confirm-IsoGraph $Name $Project $CopiedSdk
    $taskBuilds.Add([ordered]@{name=$Name;runtime='CoreCLR';products=Relative-Iso $Products;binlog=Relative-Iso $Binlog;binlogSha256=Hash-Iso $Binlog;privateNugetPackages=$script:IsoPackages})
}
try{
    Set-IsoConsumer 'sources-present'
    $taskSdkHash=Hash-Iso (Join-Path $SdkRoot 'binary-sdk.json')
    $null=Invoke-Iso 'original-sdk-verify' $Dotnet @((Join-Path $SdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),'--verify-binary-sdk',$SdkRoot,'--manifest-sha256',$taskSdkHash)
    $taskBefore=Assert-IsoFixturePath (Join-Path $OutputDirectory 'before')
    $taskBeforeGame=Join-Path $taskBefore 'game';$taskBeforeSdk=Join-Path $taskBeforeGame 'engine-sdk'
    $taskCopyFiles=Copy-IsoSdk $SdkRoot $taskBeforeSdk
    $null=Invoke-Iso 'nested-generate' $taskPwsh @('-NoProfile','-File',(Join-Path $taskBeforeSdk 'new-game.ps1'),'-Template','physics-walk-development','-Name','IsolatedGame','-OutputDirectory',$taskBeforeGame,'-Dotnet',$Dotnet)
    $taskBeforeProject=Join-Path $taskBeforeGame 'IsolatedGame.csproj';$taskProjectHash=Hash-Iso $taskBeforeProject
    $taskGameManifestHash=Hash-Iso (Join-Path $taskBeforeGame 'game-sdk-manifest.json')
    $taskGameManifest=Get-Content -LiteralPath (Join-Path $taskBeforeGame 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    Check-Iso 'nested-relative-binding' ($taskGameManifest.binarySdk.sdkRoot -ceq 'engine-sdk' -and $taskGameManifest.binarySdk.manifestSha256 -ceq $taskSdkHash -and [string]::IsNullOrEmpty($taskGameManifest.engineRoot) -and @($taskGameManifest.publicProjectReferences).Count -eq 0)
    Check-Iso 'nested-game-manifest-excludes-SDK' (@($taskGameManifest.files | Where-Object {$_.path.StartsWith('engine-sdk/',[StringComparison]::OrdinalIgnoreCase)}).Count -eq 0)
    $taskRelocated=Assert-IsoFixturePath (Join-Path $OutputDirectory 'relocated')
    Move-IsoTree $taskBefore $taskRelocated
    $taskGame=Join-Path $taskRelocated 'game';$taskRelocatedSdk=Join-Path $taskGame 'engine-sdk';$taskProject=Join-Path $taskGame 'IsolatedGame.csproj'
    Check-Iso 'move-keeps-project-and-manifest-bytes' ((Hash-Iso $taskProject) -ceq $taskProjectHash -and (Hash-Iso (Join-Path $taskGame 'game-sdk-manifest.json')) -ceq $taskGameManifestHash -and (Hash-Iso (Join-Path $taskRelocatedSdk 'binary-sdk.json')) -ceq $taskSdkHash)
    $taskSources=Assert-IsoFixturePath (Join-Path $taskRelocatedSdk 'sources')
    Write-IsoFixture (Join-Path $taskSources 'InvalidReference.cs') ($taskUtf8.GetBytes("#error SDK reference sources must not enter game Compile`n"))
    Write-IsoFixture (Join-Path $taskSources 'source-manifest.json') ($taskUtf8.GetBytes('{ invalid reference source manifest'))
    $taskProducts=Join-Path $OutputDirectory 'products';$taskBinlog=Join-Path $OutputDirectory 'BuildCore.binlog'
    Build-Iso 'build-sources-present' $taskProject $taskRelocatedSdk $taskProducts $taskBinlog
    $taskProgram=Join-Path $taskProducts 'IsolatedGame.dll';$taskProductsBefore=@(Get-IsoInventory $taskProducts)
    if(-not $BuildOnly){
    $taskCpu=Join-Path $OutputDirectory 'cpu-sources-present'
    $taskCpuExecuted=$true
    $taskMainCommand=Invoke-Iso 'cpu-sources-present' $Dotnet @($taskProgram,'--development-verify','--output',$taskCpu) $taskProducts
    $taskMainReport=Read-IsoReport 'cpu-sources-present' $taskCpu $taskMainCommand
    foreach($taskDomain in @('normal','stage')){
        $taskResume=Join-Path $OutputDirectory ('resume-'+$taskDomain)
        $taskCommand=Invoke-Iso ('resume-'+$taskDomain) $Dotnet @($taskProgram,'--development-resume',(Join-Path $taskCpu ($taskDomain+'-resume.devhost')),'--domain',$taskDomain,'--output',$taskResume) $taskProducts
        $taskReport=Read-IsoReport ('resume-'+$taskDomain) $taskResume $taskCommand
        Check-Iso ($taskDomain+'-separate-pid-128') ($taskCommand.processId -ne $taskMainCommand.processId -and [IO.File]::ReadAllLines((Join-Path $taskResume 'states.tsv')).Length -eq 128) @{producerPid=$taskMainCommand.processId;consumerPid=$taskCommand.processId}
        Compare-IsoBytes ($taskDomain+'-states') (Join-Path $taskCpu ($taskDomain+'-expected.tsv')) (Join-Path $taskResume 'states.tsv')
        Compare-IsoBytes ($taskDomain+'-events') (Join-Path $taskCpu ($taskDomain+'-events-expected.bin')) (Join-Path $taskResume 'events.bin')
        Compare-IsoBytes ($taskDomain+'-final') (Join-Path $taskCpu ($taskDomain+'-final.devhost')) (Join-Path $taskResume 'final.devhost')
    }
    }
    Check-Iso 'sources-present-products-stable' (Same-IsoInventory $taskProductsBefore @(Get-IsoInventory $taskProducts))
    $taskHeldSources=Assert-IsoFixturePath (Join-Path $OutputDirectory 'held-sources')
    Move-IsoTree $taskSources $taskHeldSources
    Check-Iso 'sources-absent' (-not(Test-Path -LiteralPath $taskSources))
    Remove-IsoGameBuildState $taskGame
    Set-IsoConsumer 'sources-absent'
    $taskProducts2=Join-Path $OutputDirectory 'products2';$taskBinlog2=Join-Path $OutputDirectory 'SourcesAbsent.binlog'
    Build-Iso 'build-sources-absent' $taskProject $taskRelocatedSdk $taskProducts2 $taskBinlog2
    $taskProducts2Before=@(Get-IsoInventory $taskProducts2)
    foreach($taskFile in @('IsolatedGame.dll','IsolatedGame.pdb')){Compare-IsoBytes ('sources-absent-'+$taskFile) (Join-Path $taskProducts $taskFile) (Join-Path $taskProducts2 $taskFile)}
    if(-not $BuildOnly){
    $taskCpu2=Join-Path $OutputDirectory 'cpu-sources-absent'
    $taskCpu2Command=Invoke-Iso 'cpu-sources-absent' $Dotnet @((Join-Path $taskProducts2 'IsolatedGame.dll'),'--development-verify','--output',$taskCpu2) $taskProducts2
    $null=Read-IsoReport 'cpu-sources-absent' $taskCpu2 $taskCpu2Command
    foreach($taskFile in @('payload.tsv','states.tsv','normal-resume.devhost','stage-resume.devhost','normal-expected.tsv','stage-expected.tsv','normal-events-expected.bin','stage-events-expected.bin','normal-final.devhost','stage-final.devhost')){Compare-IsoBytes ('sources-absent-'+$taskFile) (Join-Path $taskCpu $taskFile) (Join-Path $taskCpu2 $taskFile)}
    }
    Check-Iso 'sources-absent-products-stable' (Same-IsoInventory $taskProducts2Before @(Get-IsoInventory $taskProducts2))
    $taskDll=Assert-IsoFixturePath (Join-Path $taskRelocatedSdk 'lib/physics/coreclr/Engine.Physics.dll')
    $taskSavedBytes=[IO.File]::ReadAllBytes($taskDll);$taskSavedTime=[IO.File]::GetLastWriteTimeUtc($taskDll);$taskSavedAttributes=[IO.File]::GetAttributes($taskDll)
    $taskRejectProducts=Join-Path $OutputDirectory 'productsReject';$taskRejectBinlog=Join-Path $OutputDirectory 'Reject.binlog'
    try{
        $taskChanged=[byte[]]$taskSavedBytes.Clone();Check-Iso 'required-DLL-nonempty' ($taskChanged.Length -gt 0)
        $taskChanged[0]=$taskChanged[0] -bxor 1;Write-IsoFixture $taskDll $taskChanged;[IO.File]::SetLastWriteTimeUtc($taskDll,$taskSavedTime)
        Check-Iso 'corruption-retains-size-mtime' (([IO.FileInfo]::new($taskDll)).Length -eq $taskSavedBytes.Length -and [IO.File]::GetLastWriteTimeUtc($taskDll) -eq $taskSavedTime)
        $taskCommand=Invoke-Iso 'reject-corrupt-required-DLL' $taskPwsh @('-NoProfile','-File',(Join-Path $taskRelocatedSdk 'build-game.ps1'),'-Project',$taskProject,'-Runtime','CoreCLR','-OutputDirectory',$taskRejectProducts,'-Dotnet',$Dotnet,'-BinaryLog',$taskRejectBinlog) $taskGame -ExpectedExit 1
        $taskDiagnostic=(Get-Content -LiteralPath (Join-Path $OutputDirectory $taskCommand.stdout) -Raw)+(Get-Content -LiteralPath (Join-Path $OutputDirectory $taskCommand.stderr) -Raw)
        Check-Iso 'corrupt-DLL-rejected-by-SDK-hash' ($taskDiagnostic -match 'SDK_BINARY_FILE_HASH')
        Check-Iso 'rejected-before-products-and-binlog' (-not(Test-Path -LiteralPath $taskRejectProducts) -and -not(Test-Path -LiteralPath $taskRejectBinlog))
        Check-Iso 'old-products-preserved-after-rejection' ((Same-IsoInventory $taskProductsBefore @(Get-IsoInventory $taskProducts)) -and (Same-IsoInventory $taskProducts2Before @(Get-IsoInventory $taskProducts2)))
    }finally{
        Write-IsoFixture $taskDll $taskSavedBytes;[IO.File]::SetLastWriteTimeUtc($taskDll,$taskSavedTime);[IO.File]::SetAttributes($taskDll,$taskSavedAttributes)
    }
    Check-Iso 'copied-manifest-pin-unchanged' ((Hash-Iso (Join-Path $taskRelocatedSdk 'binary-sdk.json')) -ceq $taskSdkHash -and (Hash-Iso $taskProject) -ceq $taskProjectHash -and (Hash-Iso (Join-Path $taskGame 'game-sdk-manifest.json')) -ceq $taskGameManifestHash)
    $null=Invoke-Iso 'final-sdk-verify-sources-absent' $Dotnet @((Join-Path $taskRelocatedSdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),'--verify-binary-sdk',$taskRelocatedSdk,'--profile','physics-walk-v2','--manifest-sha256',$taskSdkHash)
    Check-Iso 'original-manifest-unchanged' ((Hash-Iso (Join-Path $SdkRoot 'binary-sdk.json')) -ceq $taskSdkHash)
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    [long]$taskComparedBytes=0;foreach($taskComparison in $taskComparisons){if($taskComparison.passed){$taskComparedBytes+=[long]$taskComparison.bytes}}
    $taskScope='Actual Windows x64 CoreCLR binary SDK/game relocation, nested SDK reference-source Compile exclusion, cold offline builds with modified sources and with sources absent, complete game DLL/PDB byte equality, required DLL same-size/same-mtime rejection before Restore/build binlog and old product hash stability. Private copied fixtures only; held reference sources deliberately remain outside the SDK. '
    if(-not $BuildOnly){$taskScope+='Complete normal/stage separate-PID 128-Tick CPU continuations and source-present/source-absent CPU byte equality. '}
    else{$taskScope+='Standalone CPU acceptance is performed separately. '}
    $taskScope+='NativeAOT/all eight games, Source SDK compatibility, Console/GPU/performance/other Targets are separate acceptance.'
    $taskReport=[ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;buildOnly=$BuildOnly.IsPresent;cpuExecuted=$taskCpuExecuted;originalSdk=$SdkRoot;relocatedSdk=$taskRelocatedSdk;sdkManifestSha256=$taskSdkHash;template='physics-walk-development';runtime='CoreCLR';copiedSdkFiles=$taskCopyFiles;heldSources=$taskHeldSources;commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();reports=$taskReports.ToArray();builds=$taskBuilds.ToArray();operations=$taskOperations.ToArray();byteComparisons=$taskComparisons.ToArray();comparedBytes=$taskComparedBytes;scope=$taskScope}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'report.json'),(($taskReport | ConvertTo-Json -Depth 60)+"`n"),$taskUtf8)
}
if($taskFailure){throw $taskFailure}
Write-Output ('Binary SDK CoreCLR isolation passed; report '+(Join-Path $OutputDirectory 'report.json'))
