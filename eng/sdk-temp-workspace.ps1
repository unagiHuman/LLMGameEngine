# Shared lifecycle for disposable SDK consumer copies. Evidence stays in OutputDirectory.
if (-not ('SdkTempCleanup' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'sdk-temp-cleanup.cs') }
function Get-SdkTempProcessReferences {
    param([Parameter(Mandatory)][string]$Root)
    # Failure to inspect processes must keep the workspace, never permit deletion.
    @(Get-CimInstance Win32_Process -ErrorAction Stop | Where-Object {
        $_.ProcessId -ne $PID -and (
            ([string]$_.ExecutablePath).StartsWith($Root+'\',[StringComparison]::OrdinalIgnoreCase) -or
            ([string]$_.CommandLine).IndexOf($Root,[StringComparison]::OrdinalIgnoreCase) -ge 0)
    } | Select-Object -ExpandProperty ProcessId)
}
function Remove-SdkTempDirectory {
    param([Parameter(Mandatory)][string]$Root,[int]$MinimumIdleMinutes=0)
    try {
        $taskReferences=@(Get-SdkTempProcessReferences -Root $Root)
        if ($taskReferences.Count) { return [pscustomobject]@{Root=$Root;Status='Kept';Reason='SDK_TEMP_PROCESS_REFERENCE';Holders=$taskReferences;DeletedFiles=0;FreedBytes=0} }
        [SdkTempCleanup]::Delete($Root,[IO.Path]::GetTempPath(),$MinimumIdleMinutes)
    } catch { [pscustomobject]@{Root=$Root;Status='Kept';Reason=$_.Exception.Message;Holders=@();DeletedFiles=0;FreedBytes=0} }
}
function Remove-SdkTempOrphans {
    # Crash leftovers are retried by the next verification; active leases remain protected.
    param([int]$Maximum=2)
    $taskCutoff=[DateTime]::UtcNow.AddDays(-1);$taskCount=0
    foreach($taskOld in Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Directory -Force -ErrorAction SilentlyContinue) {
        if($taskOld.Name -notmatch '^(lg[0-9a-z]|ws7|wh7|lh7)-[a-f0-9]{8}$' -or ($taskOld.Attributes -band [IO.FileAttributes]::ReparsePoint)){continue}
        $taskMarker=Join-Path $taskOld.FullName '.sdk-verification-workspace.json'
        if(-not(Test-Path -LiteralPath $taskMarker -PathType Leaf) -or (Get-Item -LiteralPath $taskMarker).LastWriteTimeUtc -gt $taskCutoff){continue}
        try{$taskMetadata=Get-Content -LiteralPath $taskMarker -Raw|ConvertFrom-Json;if($taskMetadata.contract -cne 'llmgameengine-sdk-temp-v1' -or $taskMetadata.root -cne $taskOld.FullName){continue}}catch{continue}
        if($taskMetadata.evidenceDirectory -and (Test-Path -LiteralPath $taskMetadata.evidenceDirectory -PathType Container)){
            $taskOrphan=[pscustomobject]@{Root=$taskOld.FullName;Token=$taskMetadata.token;Lease=$null}
            $taskResult=Complete-SdkTempWorkspace -Workspace $taskOrphan -EvidenceDirectory $taskMetadata.evidenceDirectory
        }else{$taskResult=Remove-SdkTempDirectory -Root $taskOld.FullName -MinimumIdleMinutes 1440}
        if($taskResult.Status -notin @('Deleted','Absent')){Write-Verbose ('SDK temp retained: '+$taskOld.FullName+' / '+$taskResult.Reason)}
        if($taskResult.Status -in @('Deleted','Absent')){$taskCount++}
        if($taskCount -ge $Maximum){break}
    }
}
function New-SdkTempWorkspace {
    param([Parameter(Mandatory)][ValidateSet('lga','lg4','lg5','lg6','lgg','lh7','lgs','lgu','wh7','ws7')][string]$Prefix,[string]$EvidenceDirectory)
    Remove-SdkTempOrphans
    $taskPath=Join-Path ([IO.Path]::GetTempPath()) ($Prefix+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
    $taskLease=$null;$taskToken=$null
    try {
        [SdkTempCleanup]::Validate($taskPath,[IO.Path]::GetTempPath())
        if(Test-Path -LiteralPath $taskPath){throw 'SDK_TEMP_ALREADY_EXISTS'}
        $null=[IO.Directory]::CreateDirectory($taskPath)
        $taskToken=[Guid]::NewGuid().ToString('N')
        $taskLease=[IO.File]::Open((Join-Path $taskPath '.sdk-verification.lock'),[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::Read)
        [ordered]@{contract='llmgameengine-sdk-temp-v1';root=$taskPath;token=$taskToken;pid=$PID;created=[DateTimeOffset]::Now.ToString('o');evidenceDirectory=$EvidenceDirectory}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskPath '.sdk-verification-workspace.json') -Encoding utf8
        [pscustomobject]@{Root=$taskPath;Token=$taskToken;Lease=$taskLease}
    }catch{
        $taskCreationError=$_
        if($null -ne $taskLease){$taskLease.Dispose()}
        if($null -ne $taskToken){$null=Remove-SdkTempDirectory -Root $taskPath}
        throw $taskCreationError
    }
}
function Save-SdkTempRuntime {
    param($Workspace,[string]$EvidenceDirectory)
    $taskOriginalReport=Join-Path $EvidenceDirectory 'report.json'
    if(-not(Test-Path -LiteralPath $taskOriginalReport -PathType Leaf) -or -not(Test-Path -LiteralPath (Join-Path $Workspace.Root 'B') -PathType Container)){return $null}
    $taskDestination=Join-Path $EvidenceDirectory ('consumer-runtime-'+[IO.Path]::GetFileName($Workspace.Root))
    for($taskParent=[IO.DirectoryInfo]::new([IO.Path]::GetFullPath($taskDestination));$null-ne$taskParent;$taskParent=$taskParent.Parent){if($taskParent.Exists -and ($taskParent.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'SDK_RUNTIME_REPARSE'}}
    $taskOwner=Join-Path $taskDestination '.sdk-temp-owner.json'
    if(Test-Path -LiteralPath $taskDestination){
        $taskExisting=Get-Content -LiteralPath $taskOwner -Raw|ConvertFrom-Json
        if($taskExisting.token -cne $Workspace.Token -or $taskExisting.root -cne $Workspace.Root){throw 'SDK_RUNTIME_OWNER_MISMATCH'}
    }else{
        $null=[IO.Directory]::CreateDirectory($taskDestination)
        [ordered]@{token=$Workspace.Token;root=$Workspace.Root}|ConvertTo-Json|Set-Content -LiteralPath $taskOwner -Encoding utf8
    }
    # Keep runnable products, SDK binding and generated source/content. Package/CLI/
    # Emscripten caches and generated bin/obj copies remain disposable in Temp.
    foreach($taskPart in @('S','G','B')){
        $taskSource=Join-Path $Workspace.Root $taskPart;if(-not(Test-Path -LiteralPath $taskSource -PathType Container)){continue}
        $taskPending=[Collections.Generic.Stack[IO.DirectoryInfo]]::new();$taskPending.Push([IO.DirectoryInfo]::new($taskSource))
        while($taskPending.Count){
            $taskDirectory=$taskPending.Pop()
            if($taskDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_RUNTIME_REPARSE'}
            $taskRelative=[IO.Path]::GetRelativePath($Workspace.Root,$taskDirectory.FullName)
            $taskTarget=Join-Path $taskDestination $taskRelative
            if(Test-Path -LiteralPath $taskTarget){if((Get-Item -LiteralPath $taskTarget -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_RUNTIME_REPARSE'}}
            $null=[IO.Directory]::CreateDirectory($taskTarget)
            foreach($taskEntry in $taskDirectory.EnumerateFileSystemInfos()){
                if($taskEntry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_RUNTIME_REPARSE'}
                if($taskEntry.Attributes -band [IO.FileAttributes]::Directory){
                    if($taskPart -ceq 'G' -and $taskEntry.Name -in @('bin','obj','.build')){continue}
                    $taskPending.Push([IO.DirectoryInfo]$taskEntry)
                }else{
                    $taskFileTarget=Join-Path $taskTarget $taskEntry.Name
                    if(Test-Path -LiteralPath $taskFileTarget){if((Get-Item -LiteralPath $taskFileTarget -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_RUNTIME_REPARSE'}}
                    [IO.File]::Copy($taskEntry.FullName,$taskFileTarget,$true)
                }
            }
        }
    }
    $taskRaw=Get-Content -LiteralPath $taskOriginalReport -Raw
    $taskFrom=($Workspace.Root|ConvertTo-Json -Compress).Trim('"');$taskTo=($taskDestination|ConvertTo-Json -Compress).Trim('"')
    $taskRuntimeReport=$taskRaw.Replace($taskFrom,$taskTo)|ConvertFrom-Json
    $taskRuntimeReport|Add-Member -NotePropertyName sdkTempRuntime -NotePropertyValue ([ordered]@{contract='sdk-temp-runtime-v1';sourceReportSha256=(Get-FileHash -LiteralPath $taskOriginalReport).Hash.ToLowerInvariant();verificationConsumer=$Workspace.Root;runtimeConsumer=$taskDestination}) -Force
    $taskRuntimeReportPath=Join-Path $EvidenceDirectory 'runtime-report.json'
    $taskRuntimeReport|ConvertTo-Json -Depth 30|Set-Content -LiteralPath ($taskRuntimeReportPath+'.tmp') -Encoding utf8
    [IO.File]::Move($taskRuntimeReportPath+'.tmp',$taskRuntimeReportPath,$true)
    $taskRuntimeReportPath
}
function Complete-SdkTempWorkspace {
    param([Parameter(Mandatory)]$Workspace,[Parameter(Mandatory)][string]$EvidenceDirectory)
    $taskResult=$null
    try {
        if($null -ne $Workspace.Lease){$Workspace.Lease.Dispose()}
        [SdkTempCleanup]::Validate($Workspace.Root,[IO.Path]::GetTempPath())
        $taskMetadata=Get-Content -LiteralPath (Join-Path $Workspace.Root '.sdk-verification-workspace.json') -Raw|ConvertFrom-Json
        if($taskMetadata.contract -cne 'llmgameengine-sdk-temp-v1' -or $taskMetadata.root -cne $Workspace.Root -or $taskMetadata.token -cne $Workspace.Token){throw 'SDK_TEMP_OWNER_MISMATCH'}
        $taskProbe=[IO.File]::Open((Join-Path $Workspace.Root '.sdk-verification.lock'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None);$taskProbe.Dispose()
        if(@(Get-SdkTempProcessReferences -Root $Workspace.Root).Count){throw 'SDK_TEMP_PROCESS_REFERENCE'}
        $taskRuntimeReport=Save-SdkTempRuntime -Workspace $Workspace -EvidenceDirectory $EvidenceDirectory
        $taskResult=Remove-SdkTempDirectory -Root $Workspace.Root
        if($taskRuntimeReport){$taskResult|Add-Member -NotePropertyName RuntimeReport -NotePropertyValue $taskRuntimeReport -Force}
    }catch{$taskResult=[pscustomobject]@{Root=$Workspace.Root;Status='Kept';Reason=$_.Exception.Message;DeletedFiles=0;FreedBytes=0}}
    try {
        $taskResult|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $EvidenceDirectory ('temp-cleanup-'+[IO.Path]::GetFileName($Workspace.Root)+'.json')) -Encoding utf8
    }catch{Write-Warning ('Cannot save SDK temp cleanup receipt: '+$_.Exception.Message)}
    if($taskResult.Status -notin @('Deleted','Absent')){Write-Warning ('SDK temp retained: '+$Workspace.Root+' / '+$taskResult.Reason)}
    $taskResult
}
