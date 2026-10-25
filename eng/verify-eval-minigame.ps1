#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$Sdk)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $taskOutput){throw 'Choose a new negative-control directory.'}
# Evidence belongs to protected evaluator storage; editable games never do.
$taskWorkspaceRoot=Join-Path $taskRoot ('artifacts/llm-minigame-workspaces/'+[IO.Path]::GetFileName($taskOutput))
if(Test-Path -LiteralPath $taskWorkspaceRoot){throw 'Choose a new negative-control workspace directory.'}
$null=[IO.Directory]::CreateDirectory($taskOutput)
$results=@()
foreach($id in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')){
    $workspace=Join-Path $taskWorkspaceRoot $id
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'eval-minigame.ps1') -Task $id -Workspace $workspace -Sdk $Sdk -Purpose NegativeControl *> (Join-Path $taskOutput ($id+'-prepare.log'))
    if($LASTEXITCODE -ne 0){throw ('Empty game preparation failed: '+$id)}
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'eval-minigame.ps1') -Task $id -Workspace $workspace -Action Finish -HumanIntervention No *> (Join-Path $taskOutput ($id+'-check.log'))
    $exitCode=$LASTEXITCODE
    $result=Get-Content -LiteralPath (Join-Path $workspace 'result.json') -Raw | ConvertFrom-Json
    # A semantic rejection is the expected success here. Build/contract/infrastructure failures are not substitutes.
    if($exitCode -ne 1 -or $result.status -cne 'failed' -or $result.checks.integrity -cne 'passed' -or -not $result.checks.build.passed -or -not $result.checks.headless.passed -or $result.checks.replay.passed){throw ('Invalid negative-control result: '+$id)}
    $failures=@($result.checks.headless.cases | Where-Object {-not $_.passed})
    if(-not $failures.Count -or @($failures | Where-Object {$_.error -notlike 'EXPECT_*' -or $_.ticks -le 0}).Count){throw ('Empty game did not fail for the expected gameplay conditions: '+$id)}
    $results+=[pscustomobject]@{taskId=$id;negativeControl='passed';emptyGame='rejected';buildWarnings=$result.checks.build.warnings;buildFailures=$result.buildFailures;checkerInvocations=$result.checkerInvocations;cases=$result.checks.headless.cases;result=(Join-Path $workspace 'result.json')}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'negative-controls.json'),($results|ConvertTo-Json -Depth 20)+"`n",[Text.UTF8Encoding]::new($false))
}
Write-Output 'Five empty-game negative controls passed. No LLM evaluation was run.'
