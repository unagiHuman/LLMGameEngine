#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory=('artifacts/console-rebuild-speed/validation-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskHelper=Join-Path $PSScriptRoot 'private/build-product-cache.ps1'
$taskAdapter=Join-Path $PSScriptRoot 'private/development-build-cache.ps1'
. $taskHelper
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskWatch=[Diagnostics.Stopwatch]::StartNew()
$taskHelperBefore=(Get-FileHash -LiteralPath $taskHelper -Algorithm SHA256).Hash.ToLowerInvariant()
$taskAdapterBefore=(Get-FileHash -LiteralPath $taskAdapter -Algorithm SHA256).Hash.ToLowerInvariant()
$script:taskBuildCommands=0
function Invoke-EngineCliBuildStage {
    $script:taskBuildCommands++
    throw 'Validation must not invoke Restore, Build or Publish.'
}
function Confirm-ConsoleValidation([string]$Name,[bool]$Passed,$Observed=$null){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if(-not $Passed){throw ('Console build validation failed: '+$Name)}
}
function Get-ValidationReference([string]$Directory,[string[]]$Paths){
    # The fixture's explicit file list is independent of either production walker.
    $taskOrdered=[string[]]$Paths.Clone();[Array]::Sort($taskOrdered,[StringComparer]::Ordinal)
    foreach($taskPath in $taskOrdered){
        [pscustomobject]@{name=[IO.Path]::GetRelativePath($Directory,$taskPath);bytes=([IO.FileInfo]::new($taskPath)).Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
}
function Get-ValidationMetadataManifest([string]$Directory){
    $taskPaths=@(Get-DevelopmentTreePaths $Directory)
    foreach($taskPath in $taskPaths){
        [pscustomobject]@{name=[IO.Path]::GetRelativePath($Directory,$taskPath);bytes=([IO.FileInfo]::new($taskPath)).Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
}
function Confirm-ValidationHandlesReleased([string]$Name,[string[]]$Paths){
    $taskHandles=[Collections.Generic.List[IO.FileStream]]::new();$taskError=$null
    try{
        foreach($taskPath in $Paths){$taskHandles.Add([IO.File]::Open($taskPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None))}
    }catch{$taskError=$_.Exception.Message}
    finally{foreach($taskHandle in $taskHandles){$taskHandle.Dispose()}}
    Confirm-ConsoleValidation $Name ($null -eq $taskError -and $taskHandles.Count -eq $Paths.Count) ([ordered]@{opened=$taskHandles.Count;expected=$Paths.Count;error=$taskError})
}
function New-ValidationJunction([string]$Path,[string]$Target){
    foreach($taskChecked in @($Path,$Target)){
        $taskAbsolute=[IO.Path]::GetFullPath($taskChecked)
        if(-not $taskAbsolute.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Controlled junction escaped this evidence directory.'}
        Assert-EngineBuildDirectory $taskAbsolute $taskOutput
    }
    $null=New-Item -ItemType Junction -Path $Path -Target $Target
}
try{
    Confirm-ConsoleValidation 'windows-junction-profile' $IsWindows
    # Import only the actual metadata walker. The adapter's main transaction,
    # mandatory parameters and exit statement are never executed by this helper.
    $taskTokens=$null;$taskParseErrors=$null
    $taskAst=[Management.Automation.Language.Parser]::ParseFile($taskAdapter,[ref]$taskTokens,[ref]$taskParseErrors)
    Confirm-ConsoleValidation 'adapter-syntax-parses' ($taskParseErrors.Count -eq 0)
    $taskWalkers=@($taskAst.FindAll({param($Node) $Node -is [Management.Automation.Language.FunctionDefinitionAst] -and $Node.Name -ceq 'Get-DevelopmentTreePaths'},$false))
    Confirm-ConsoleValidation 'one-actual-adapter-metadata-walker' ($taskWalkers.Count -eq 1)
    . ([scriptblock]::Create($taskWalkers[0].Extent.Text))

    $taskTree=Join-Path $taskOutput 'tree'
    $null=New-Item -ItemType Directory -Path (Join-Path $taskTree '日本語/nested'),(Join-Path $taskTree 'hidden-directory') -Force
    $taskRelativeNames=[Collections.Generic.List[string]]::new()
    foreach($taskName in @('a.txt','A.bin','hidden.txt','日本語/音.txt','日本語/nested/empty.bin','hidden-directory/hidden-nested.bin')){
        $taskRelativeNames.Add($taskName)
        [IO.File]::WriteAllBytes((Join-Path $taskTree $taskName),[Text.Encoding]::UTF8.GetBytes($taskName))
    }
    [IO.File]::WriteAllBytes((Join-Path $taskTree '日本語/nested/empty.bin'),[byte[]]@())
    [IO.File]::SetAttributes((Join-Path $taskTree 'hidden.txt'),[IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System -bor [IO.FileAttributes]::ReadOnly)
    [IO.File]::SetAttributes((Join-Path $taskTree 'hidden-directory'),[IO.FileAttributes]::Directory -bor [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System)
    $taskWorkerBytes=[byte[]]::new(524288)
    for($taskIndex=0;$taskIndex -lt $taskWorkerBytes.Length;$taskIndex++){$taskWorkerBytes[$taskIndex]=[byte]($taskIndex % 251)}
    for($taskIndex=0;$taskIndex -lt 16;$taskIndex++){
        $taskName='worker-'+$taskIndex.ToString('D2')+'.bin';$taskRelativeNames.Add($taskName)
        [IO.File]::WriteAllBytes((Join-Path $taskTree $taskName),$taskWorkerBytes)
    }
    $taskKnownPaths=[string[]]@($taskRelativeNames | ForEach-Object {Join-Path $taskTree $_})
    $taskExpected=@(Get-ValidationReference $taskTree $taskKnownPaths)
    $taskExpectedTop=@($taskExpected | Where-Object {$_.name -notmatch '[\\/]'})
    foreach($taskTopOnly in @($false,$true)){
        $taskSerial=@(Get-EngineBuildTree ($taskTree+[IO.Path]::DirectorySeparatorChar) -TopLevelOnly:$taskTopOnly)
        $taskParallel=@(Get-EngineBuildTree ($taskTree+[IO.Path]::DirectorySeparatorChar) -TopLevelOnly:$taskTopOnly -Parallel)
        $taskReference=if($taskTopOnly){$taskExpectedTop}else{$taskExpected}
        Confirm-ConsoleValidation ('serial-known-complete-manifest-top-only-'+$taskTopOnly) (Test-EngineBuildManifest $taskSerial $taskReference)
        Confirm-ConsoleValidation ('v2-parallel-complete-manifest-matches-serial-top-only-'+$taskTopOnly) (Test-EngineBuildManifest $taskParallel $taskSerial)
        $taskCases.Add([ordered]@{name=('manifest-top-only-'+$taskTopOnly);directory=$taskTree;topLevelOnly=$taskTopOnly;expected=$taskReference;serial=$taskSerial;parallel=$taskParallel})
    }
    Confirm-ConsoleValidation 'managed-v2-scanner-loaded' ($null -ne ('EngineBuildPublicationScannerV2' -as [type]))
    $taskMetadataPaths=[string[]]@(Get-DevelopmentTreePaths ($taskTree+[IO.Path]::DirectorySeparatorChar))
    $taskOrderedPaths=[string[]]$taskKnownPaths.Clone();[Array]::Sort($taskOrderedPaths,[StringComparer]::Ordinal)
    Confirm-ConsoleValidation 'adapter-metadata-walker-exact-ordinal-file-list' (($taskMetadataPaths -join "`n") -ceq ($taskOrderedPaths -join "`n"))
    $taskMetadata=@(Get-ValidationMetadataManifest $taskTree)
    Confirm-ConsoleValidation 'adapter-metadata-walker-complete-manifest-matches-known-files' (Test-EngineBuildManifest $taskMetadata $taskExpected)
    $taskCases.Add([ordered]@{name='adapter-metadata-manifest';directory=$taskTree;manifest=$taskMetadata})

    $taskMutation=Join-Path $taskTree 'a.txt';$taskMutationTime=[IO.File]::GetLastWriteTimeUtc($taskMutation)
    [IO.File]::WriteAllText($taskMutation,'b.txt');[IO.File]::SetLastWriteTimeUtc($taskMutation,$taskMutationTime)
    $taskChangedSerial=@(Get-EngineBuildTree $taskTree);$taskChangedParallel=@(Get-EngineBuildTree $taskTree -Parallel)
    Confirm-ConsoleValidation 'preserved-time-size-change-is-rehashed-by-both-scanners' (-not(Test-EngineBuildManifest $taskChangedSerial $taskExpected) -and (Test-EngineBuildManifest $taskChangedParallel $taskChangedSerial))
    Confirm-ConsoleValidation 'adapter-metadata-list-can-observe-changed-complete-bytes' (Test-EngineBuildManifest @(Get-ValidationMetadataManifest $taskTree) $taskChangedSerial)
    [IO.File]::WriteAllText($taskMutation,'a.txt');[IO.File]::SetLastWriteTimeUtc($taskMutation,$taskMutationTime)

    $taskLockedFile=Join-Path $taskTree 'worker-08.bin'
    $taskBlocker=[IO.File]::Open($taskLockedFile,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)
    $taskWorkerRejected=$false;$taskWorkerError=$null
    try{
        try{$null=Get-EngineBuildTree $taskTree -Parallel}catch{$taskWorkerError=$_.Exception.ToString();$taskWorkerRejected=$taskWorkerError -match 'IOException'}
    }finally{$taskBlocker.Dispose()}
    Confirm-ConsoleValidation 'v2-hash-worker-exclusive-lock-fails-closed' $taskWorkerRejected $taskWorkerError
    Confirm-ValidationHandlesReleased 'failed-v2-hash-workers-release-every-file-handle' $taskKnownPaths
    Confirm-ConsoleValidation 'v2-worker-failure-can-retry-with-exact-complete-manifest' (Test-EngineBuildManifest @(Get-EngineBuildTree $taskTree -Parallel) $taskExpected)
    Confirm-ValidationHandlesReleased 'successful-v2-hash-workers-release-every-file-handle' $taskKnownPaths

    $taskLinkTarget=Join-Path $taskOutput 'junction-target'
    $null=New-Item -ItemType Directory -Path (Join-Path $taskLinkTarget 'child/deep') -Force
    [IO.File]::WriteAllText((Join-Path $taskLinkTarget 'target.txt'),'target remains inside this run')
    [IO.File]::WriteAllText((Join-Path $taskLinkTarget 'child/deep/nested.txt'),'ancestor control')
    $taskRootLink=Join-Path $taskOutput 'root-junction';New-ValidationJunction $taskRootLink $taskLinkTarget
    $taskNestedRoot=Join-Path $taskOutput 'nested-junction-tree'
    $null=New-Item -ItemType Directory -Path (Join-Path $taskNestedRoot 'child/deep') -Force
    [IO.File]::WriteAllText((Join-Path $taskNestedRoot 'visible.txt'),'top-level sibling')
    New-ValidationJunction (Join-Path $taskNestedRoot 'child/deep/redirected') $taskLinkTarget
    $taskLinkCases=@(
        [ordered]@{name='root';directory=$taskRootLink},
        [ordered]@{name='nested';directory=$taskNestedRoot},
        [ordered]@{name='ancestor';directory=(Join-Path $taskRootLink 'child/deep')}
    )
    foreach($taskLinkCase in $taskLinkCases){
        foreach($taskParallelMode in @($false,$true)){
            foreach($taskTopOnly in @($false,$true)){
                $taskRejected=$false;$taskRejection=$null
                try{$null=Get-EngineBuildTree $taskLinkCase.directory -TopLevelOnly:$taskTopOnly -Parallel:$taskParallelMode}catch{$taskRejection=$_.Exception.Message;$taskRejected=$taskRejection -match 'redirected'}
                Confirm-ConsoleValidation ($taskLinkCase.name+'-junction-rejected-parallel-'+$taskParallelMode+'-top-only-'+$taskTopOnly) $taskRejected $taskRejection
            }
        }
        $taskRejected=$false;$taskRejection=$null
        try{$null=Get-DevelopmentTreePaths $taskLinkCase.directory}catch{$taskRejection=$_.Exception.Message;$taskRejected=$taskRejection -match 'redirected'}
        Confirm-ConsoleValidation ('adapter-metadata-walker-'+$taskLinkCase.name+'-junction-rejected') $taskRejected $taskRejection
    }
    Confirm-ConsoleValidation 'controlled-junction-target-files-preserved' ([IO.File]::ReadAllText((Join-Path $taskLinkTarget 'target.txt')) -ceq 'target remains inside this run' -and [IO.File]::ReadAllText((Join-Path $taskLinkTarget 'child/deep/nested.txt')) -ceq 'ancestor control')
    Confirm-ConsoleValidation 'no-restore-build-or-publish-command' ($script:taskBuildCommands -eq 0)
    Confirm-ConsoleValidation 'helper-and-adapter-sources-stable' ((Get-FileHash -LiteralPath $taskHelper -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskHelperBefore -and (Get-FileHash -LiteralPath $taskAdapter -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskAdapterBefore)
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    [ordered]@{schema=1;status=$taskStatus;failure=$taskFailure;totalMs=$taskWatch.Elapsed.TotalMilliseconds;buildCommands=$script:taskBuildCommands;checks=@($taskChecks.ToArray());cases=@($taskCases.ToArray());helperSha256=$taskHelperBefore;adapterSha256=$taskAdapterBefore;scope='Windows synthetic full/top serial and managed V2 Parallel inventories and complete hashes; hidden/system/read-only/non-ASCII/empty/nested inputs; preserved-size/time mutation; exclusive-lock worker failure, handle release and retry; root/nested/ancestor junction rejection, including deep nested links in top-only scans; actual adapter metadata walker imported without its transaction. Inline scanner Add-Type only; no Restore, engine Build, Publish, cache transaction, GPU or full regression. Fixtures and controlled junctions remain inside this evidence directory.'} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
