function Read-SdkConsumerReport {
    param([Parameter(Mandatory)][string]$Path)
    $taskRuntime=Join-Path (Split-Path $Path -Parent) 'runtime-report.json'
    if(Test-Path -LiteralPath $taskRuntime -PathType Leaf){
        $taskMapped=Get-Content -LiteralPath $taskRuntime -Raw|ConvertFrom-Json
        if($taskMapped.sdkTempRuntime.contract -cne 'sdk-temp-runtime-v1' -or $taskMapped.sdkTempRuntime.sourceReportSha256 -cne (Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()){throw 'SDK_RUNTIME_REPORT_BINDING'}
        return $taskMapped
    }
    Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json
}
