#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
if(Test-Path $OutputDirectory){throw 'Choose a new output directory.'}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$probe=Join-Path $OutputDirectory 'argument probe.ps1'
[IO.File]::WriteAllText($probe,@'
param([string]$Task,[string]$Workspace,[string]$Action,[string]$HumanIntervention,[string]$TokenReason,[switch]$Gpu)
@{task=$Task;workspace=$Workspace;action=$Action;gpu=$Gpu.IsPresent;human=$HumanIntervention;reason=$TokenReason}|ConvertTo-Json -Compress
'@)
$results=@()
foreach($gpuValue in @($false,$true)){
    foreach($action in @('Build','Check','Finish')){
        $workspace=Join-Path $OutputDirectory 'workspace with spaces'
        $formalArguments=Get-FormalEvaluationArguments $probe 'm2-bowling' $workspace $action $gpuValue
        $log=Join-Path $OutputDirectory ($action+'-'+$gpuValue+'.json')
        $process=Invoke-ManagedProcess 'pwsh' $formalArguments $PSScriptRoot $log 30
        if($process.exitCode){throw 'Argument probe process failed.'}
        $observed=Get-Content $log -Raw|ConvertFrom-Json
        if($observed.gpu -ne $gpuValue -or $observed.action -cne $action -or $observed.workspace -cne $workspace -or $observed.task -cne 'm2-bowling' -or $observed.human -cne 'No'){throw 'Formal argument binding mismatch.'}
        $results+=@{action=$action;gpu=$gpuValue;passed=$true}
    }
}
Write-ManagedJson (Join-Path $OutputDirectory 'summary.json') $results
Write-Output 'Six formal argument binding checks passed. No LLM process was launched.'
