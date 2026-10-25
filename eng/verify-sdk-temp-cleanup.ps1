[CmdletBinding()]
param([string]$EngDirectory=$PSScriptRoot,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
if(-not$OutputDirectory){$OutputDirectory=Join-Path (Split-Path $EngDirectory -Parent) ('artifacts/storage/sdk-temp-check-'+[Guid]::NewGuid().ToString('N'))}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskSandbox=Join-Path $OutputDirectory 'isolated-temp';$null=[IO.Directory]::CreateDirectory($taskSandbox)
$taskOldTemp=$env:TEMP;$taskOldTmp=$env:TMP;$env:TEMP=$taskSandbox;$env:TMP=$taskSandbox
. (Join-Path $EngDirectory 'sdk-temp-workspace.ps1')
. (Join-Path $EngDirectory 'sdk-consumer-report.ps1')
$taskChecks=[Collections.Generic.List[object]]::new()
function Assert-SdkTemp([bool]$Condition,[string]$Name){if(-not$Condition){throw ('FAILED: '+$Name)};$taskChecks.Add([pscustomobject]@{name=$Name;passed=$true})}
try{
    # A successful lifecycle deletes read-only payload, but leaves the evidence and a receipt.
    $taskWork=New-SdkTempWorkspace -Prefix lg6
    Set-Content -LiteralPath (Join-Path $taskWork.Root 'payload.txt') -Value 'disposable'
    [IO.File]::SetAttributes((Join-Path $taskWork.Root 'payload.txt'),[IO.FileAttributes]::ReadOnly)
    Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Value '{"status":"passed"}'
    $taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    Assert-SdkTemp ($taskResult.Status -ceq 'Deleted' -and -not(Test-Path -LiteralPath $taskWork.Root)) 'success-and-readonly-payload-removed'
    Assert-SdkTemp (Test-Path -LiteralPath (Join-Path $OutputDirectory 'report.json')) 'evidence-preserved'
    Assert-SdkTemp (Test-Path -LiteralPath (Join-Path $OutputDirectory ('temp-cleanup-'+[IO.Path]::GetFileName($taskWork.Root)+'.json'))) 'cleanup-receipt-preserved'
    # Published play products keep their SDK-relative binding after Temp is removed.
    $taskPublished=Join-Path $OutputDirectory 'published';$null=[IO.Directory]::CreateDirectory($taskPublished)
    $taskWork=New-SdkTempWorkspace -Prefix lg6 -EvidenceDirectory $taskPublished
    foreach($taskSub in @('S/shaders','G/game/obj','B/game')){$null=[IO.Directory]::CreateDirectory((Join-Path $taskWork.Root $taskSub))}
    Set-Content -LiteralPath (Join-Path $taskWork.Root 'S/shaders/test.spv') -Value 'shader'
    Set-Content -LiteralPath (Join-Path $taskWork.Root 'G/game/game-sdk-manifest.json') -Value '{"binarySdk":{"sdkRoot":"../../S"}}'
    Set-Content -LiteralPath (Join-Path $taskWork.Root 'G/game/obj/disposable.txt') -Value 'intermediate'
    Set-Content -LiteralPath (Join-Path $taskWork.Root 'B/game/example.dll') -Value 'test product'
    $taskReportPath=Join-Path $taskPublished 'report.json'
    [ordered]@{status='passed';sdk=(Join-Path $taskWork.Root 'S');consumer=$taskWork.Root;runs=@([ordered]@{game=(Join-Path $taskWork.Root 'G/game');product=(Join-Path $taskWork.Root 'B/game')})}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $taskReportPath -Encoding utf8
    $taskReportHash=(Get-FileHash -LiteralPath $taskReportPath).Hash
    $taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $taskPublished
    $taskPlayback=Read-SdkConsumerReport -Path $taskReportPath
    Assert-SdkTemp ($taskResult.Status -ceq 'Deleted' -and -not(Test-Path -LiteralPath $taskWork.Root)) 'published-temp-removed'
    Assert-SdkTemp ((Get-FileHash -LiteralPath $taskReportPath).Hash -ceq $taskReportHash) 'original-verification-report-unchanged'
    Assert-SdkTemp ((Test-Path -LiteralPath (Join-Path $taskPlayback.sdk 'shaders/test.spv')) -and (Test-Path -LiteralPath (Join-Path $taskPlayback.runs[0].product 'example.dll'))) 'play-products-and-sdk-preserved'
    $taskGameManifest=Get-Content -LiteralPath (Join-Path $taskPlayback.runs[0].game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    $taskResolved=[IO.Path]::GetFullPath((Join-Path $taskPlayback.runs[0].game $taskGameManifest.binarySdk.sdkRoot))
    Assert-SdkTemp ($taskResolved -ceq $taskPlayback.sdk -and -not(Test-Path -LiteralPath (Join-Path $taskPlayback.runs[0].game 'obj'))) 'game-sdk-binding-preserved-obj-discarded'
    # An active lease protects the complete workspace, even before child processes start.
    $taskWork=New-SdkTempWorkspace -Prefix lgs
    $taskResult=Remove-SdkTempDirectory -Root $taskWork.Root
    Assert-SdkTemp ($taskResult.Status -ceq 'Kept' -and $taskResult.DeletedFiles -eq 0 -and (Test-Path -LiteralPath $taskWork.Root)) 'active-lease-preserved'
    $null=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    # All files are locked before deletion, so one busy payload keeps all its siblings.
    $taskWork=New-SdkTempWorkspace -Prefix lg4
    $taskBusy=Join-Path $taskWork.Root 'busy.txt';$taskSibling=Join-Path $taskWork.Root 'sibling.txt'
    Set-Content -LiteralPath $taskBusy -Value 'busy';Set-Content -LiteralPath $taskSibling -Value 'keep with sibling'
    $taskLock=[IO.File]::Open($taskBusy,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        try{try{throw 'EXPECTED_VERIFICATION_FAILURE'}finally{$taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory}}catch{$taskOriginal=$_.Exception.Message}
        Assert-SdkTemp ($taskOriginal -ceq 'EXPECTED_VERIFICATION_FAILURE') 'original-failure-preserved'
        Assert-SdkTemp ($taskResult.Status -ceq 'Kept' -and $taskResult.DeletedFiles -eq 0 -and (Test-Path -LiteralPath $taskBusy) -and (Test-Path -LiteralPath $taskSibling)) 'busy-workspace-kept-intact'
    }finally{$taskLock.Dispose()}
    $taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    Assert-SdkTemp ($taskResult.Status -ceq 'Deleted') 'busy-workspace-retry-after-release'
    # Scope and reparse guards must never touch the outside canary.
    $taskOutside=Join-Path $OutputDirectory 'outside';$null=[IO.Directory]::CreateDirectory($taskOutside)
    Set-Content -LiteralPath (Join-Path $taskOutside 'canary.txt') -Value 'must remain'
    $taskResult=[SdkTempCleanup]::Delete($taskOutside,$taskSandbox,0)
    Assert-SdkTemp ($taskResult.Status -ceq 'Kept' -and $taskResult.Reason -ceq 'SDK_TEMP_SCOPE') 'outside-temp-rejected'
    $taskWork=New-SdkTempWorkspace -Prefix lgu
    $taskJunction=Join-Path $taskWork.Root 'junction'
    $null=New-Item -ItemType Junction -Path $taskJunction -Target $taskOutside
    $taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    Assert-SdkTemp ($taskResult.Status -ceq 'Kept' -and (Test-Path -LiteralPath (Join-Path $taskOutside 'canary.txt'))) 'junction-target-preserved'
    [IO.Directory]::Delete($taskJunction,$false)
    $null=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    # Clearing read-only on a hardlink would alter its outside owner; keep it untouched.
    $taskWork=New-SdkTempWorkspace -Prefix lga
    $taskShared=Join-Path $taskOutside 'shared.txt';Set-Content -LiteralPath $taskShared -Value 'outside owner'
    $null=New-Item -ItemType HardLink -Path (Join-Path $taskWork.Root 'shared.txt') -Target $taskShared
    [IO.File]::SetAttributes($taskShared,[IO.FileAttributes]::ReadOnly)
    $taskResult=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    Assert-SdkTemp ($taskResult.Status -ceq 'Kept' -and ((Get-Item -LiteralPath $taskShared).Attributes -band [IO.FileAttributes]::ReadOnly)) 'shared-readonly-owner-preserved'
    [IO.File]::SetAttributes($taskShared,[IO.FileAttributes]::Normal)
    $null=Complete-SdkTempWorkspace -Workspace $taskWork -EvidenceDirectory $OutputDirectory
    # Simulate a terminated verifier; the next invocation retries old marked leftovers.
    $taskWork=New-SdkTempWorkspace -Prefix lgg;$taskWork.Lease.Dispose()
    foreach($taskFile in Get-ChildItem -LiteralPath $taskWork.Root -File){$taskFile.LastWriteTimeUtc=[DateTime]::UtcNow.AddDays(-2)}
    Remove-SdkTempOrphans
    Assert-SdkTemp (-not(Test-Path -LiteralPath $taskWork.Root)) 'crash-leftover-reaped-on-next-run'
    # Execute the actual wrappers through an early manifest failure, without a build/GPU run.
    foreach($taskScript in Get-ChildItem -LiteralPath $EngDirectory -Filter 'verify-*-sdk.ps1'){
        $taskText=Get-Content -LiteralPath $taskScript.FullName -Raw
        if($taskText -notmatch 'New-SdkTempWorkspace'){continue}
        $taskEvidence=Join-Path (Split-Path $EngDirectory -Parent) ('artifacts/sdk-temp-check-'+[Guid]::NewGuid().ToString('N'))
        $taskArgs=@{SdkRoot=(Join-Path $OutputDirectory 'missing-sdk');OutputDirectory=$taskEvidence}
        if($taskScript.Name -like 'verify-web-*'){$taskArgs.EmsdkRoot=Join-Path $OutputDirectory 'missing-emsdk'}
        $taskFailed=$false
        try{& $taskScript.FullName @taskArgs|Out-Null}catch{$taskFailed=$true}
        $taskReceipts=@(Get-ChildItem -LiteralPath $taskEvidence -Filter 'temp-cleanup-*.json' -ErrorAction SilentlyContinue)
        Assert-SdkTemp ($taskFailed -and $taskReceipts.Count -eq 1) ($taskScript.Name+'-early-failure-finally')
        $taskReceipt=Get-Content -LiteralPath $taskReceipts[0].FullName -Raw|ConvertFrom-Json
        Assert-SdkTemp ($taskReceipt.Status -ceq 'Deleted' -and -not(Test-Path -LiteralPath $taskReceipt.Root)) ($taskScript.Name+'-temp-removed')
    }
    Assert-SdkTemp (@(Get-ChildItem -LiteralPath $taskSandbox -Directory).Count -eq 0) 'no-test-workspaces-left'
    [ordered]@{status='passed';checks=$taskChecks.ToArray();count=$taskChecks.Count;scope='temporary SDK workspace lifecycle only; no engine build or GPU validation'}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $OutputDirectory 'verification.json') -Encoding utf8
    [pscustomobject]@{Status='passed';Checks=$taskChecks.Count;Evidence=$OutputDirectory}|ConvertTo-Json -Compress
}finally{$env:TEMP=$taskOldTemp;$env:TMP=$taskOldTmp}
