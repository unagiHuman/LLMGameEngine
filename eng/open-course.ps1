#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceDirectory, [switch]$CoreClr)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskEvidence = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($EvidenceDirectory)) { $EvidenceDirectory } else { Join-Path $taskRoot $EvidenceDirectory }))
$taskReport = Get-Content -LiteralPath (Join-Path $taskEvidence 'report.json') -Raw | ConvertFrom-Json
$taskCourseReport = Get-Content -LiteralPath (Join-Path $taskEvidence 'course/report.json') -Raw | ConvertFrom-Json
if ($taskReport.status -cne 'passed' -or $taskCourseReport.status -cne 'passed' -or $taskCourseReport.gpuStatus -cne 'passed') { throw 'Choose a passed Windows GPU verification directory.' }
foreach ($taskSource in $taskReport.sourceFiles) {
    $taskPath=Join-Path $taskRoot $taskSource.path
    if ((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskSource.sha256) { throw ('Source changed after verification: '+$taskSource.path) }
}
foreach ($taskArtifact in $taskReport.artifacts) {
    $taskPath=Join-Path $taskEvidence $taskArtifact.path
    if ((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskArtifact.sha256) { throw ('Verification artifact changed: '+$taskArtifact.path) }
}
$taskSession=Join-Path $taskRoot ('artifacts/course-play/session-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
if (Test-Path -LiteralPath $taskSession) {throw 'Use a new play session directory.'}
$taskSourceDirectory=Join-Path $taskSession 'source'
New-Item -ItemType Directory -Path $taskSourceDirectory | Out-Null
foreach ($taskName in @('course.jsonc','input.json','fix.json')) {
    Copy-Item -LiteralPath (Join-Path $taskRoot ('tests/course/'+$taskName)) -Destination (Join-Path $taskSourceDirectory $taskName)
}
$taskOutput=Join-Path $taskSession 'ui'
$taskArguments=@('--course',(Join-Path $taskSourceDirectory 'course.jsonc'),'--input',(Join-Path $taskSourceDirectory 'input.json'),
    '--patch',(Join-Path $taskSourceDirectory 'fix.json'),'--vertex',(Join-Path $taskEvidence 'w3/shaders/a/course.vert.spv'),
    '--fragment',(Join-Path $taskEvidence 'w3/shaders/a/course.frag.spv'),'--output',$taskOutput,
    '--cli',(Join-Path $taskEvidence 'foundation/cli-native/Engine.Cli.exe'),'--commit',$taskReport.sourceRevision)
Push-Location $taskRoot
try {
    if ($CoreClr) {
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        & $taskDotnet (Join-Path $taskEvidence 'gameview/coreclr/Engine.DebugConsole.dll') @taskArguments
    } else { & (Join-Path $taskEvidence 'gameview/native/Engine.DebugConsole.exe') @taskArguments }
    if ($LASTEXITCODE -ne 0) { throw ('Course window failed. Evidence: '+$taskOutput) }
} finally { Pop-Location }
