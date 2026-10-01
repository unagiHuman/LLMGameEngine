#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceDirectory,[switch]$CoreClr)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskEvidence=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($EvidenceDirectory)){$EvidenceDirectory}else{Join-Path $taskRoot $EvidenceDirectory}))
$taskReport=Get-Content -LiteralPath (Join-Path $taskEvidence 'report.json') -Raw | ConvertFrom-Json
$taskDiagnostics=Get-Content -LiteralPath (Join-Path $taskEvidence 'diagnostics/report.json') -Raw | ConvertFrom-Json
if($taskReport.status -cne 'passed' -or $taskDiagnostics.status -cne 'passed' -or $taskDiagnostics.gpuStatus -cne 'passed'){throw 'Choose a passed Windows diagnostic GPU verification directory.'}
foreach($taskSource in $taskReport.sourceFiles){
    $taskPath=Join-Path $taskRoot $taskSource.path
    if((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskSource.sha256){throw ('Source changed after verification: '+$taskSource.path)}
}
foreach($taskArtifact in $taskReport.artifacts){
    $taskPath=Join-Path $taskEvidence $taskArtifact.path
    if((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskArtifact.sha256){throw ('Verification artifact changed: '+$taskArtifact.path)}
}
$taskSession=Join-Path $taskRoot ('artifacts/diagnostic-play/session-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
if(Test-Path -LiteralPath $taskSession){throw 'Use a new diagnostic session directory.'}
$taskSourceDirectory=Join-Path $taskSession 'source'
New-Item -ItemType Directory -Path $taskSourceDirectory | Out-Null
# These copies belong to this play session; the verification evidence remains immutable.
$taskScene=Join-Path $taskSourceDirectory 'course.jsonc'
$taskInput=Join-Path $taskSourceDirectory 'input.json'
Copy-Item -LiteralPath (Join-Path $taskRoot 'tests/course/course.jsonc') -Destination $taskScene
Copy-Item -LiteralPath (Join-Path $taskRoot 'tests/course/input.json') -Destination $taskInput
$taskCli=Join-Path $taskEvidence 'foundation/cli-native/Engine.Cli.exe'
$taskPatchLog=@(& $taskCli course patch --scene $taskScene --patch (Join-Path $taskRoot 'tests/course/fix.json') 2>&1 | ForEach-Object {$_.ToString()})
$taskPatchExit=$LASTEXITCODE
$taskPatchLog | Set-Content -LiteralPath (Join-Path $taskSession 'patch.log') -Encoding utf8
if($taskPatchExit -ne 0){throw 'Preparing the private corrected scene failed.'}
$taskArguments=@('--diagnostic','--scene',$taskScene,'--input',$taskInput,'--vertex',(Join-Path $taskEvidence 'w3/shaders/a/course.vert.spv'),
    '--fragment',(Join-Path $taskEvidence 'w3/shaders/a/course.frag.spv'),'--output',(Join-Path $taskSession 'ui'))
Push-Location $taskRoot
try {
    if($CoreClr){
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $taskArguments+=@('--runner',(Join-Path $taskEvidence 'diagnostics/coreclr/Engine.Diagnostics.Runner.dll'),'--dotnet',$taskDotnet)
        & $taskDotnet (Join-Path $taskEvidence 'gameview/coreclr/Engine.DebugConsole.dll') @taskArguments
    } else {
        $taskArguments+=@('--runner',(Join-Path $taskEvidence 'diagnostics/native/Engine.Diagnostics.Runner.exe'))
        & (Join-Path $taskEvidence 'gameview/native/Engine.DebugConsole.exe') @taskArguments
    }
    if($LASTEXITCODE -ne 0){throw ('Diagnostic window failed. Evidence: '+$taskSession)}
} finally {Pop-Location}
