#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Gpu,
    [ValidateSet('CoreCLR','NativeAOT','Both')][string]$Runtime='CoreCLR',
    [string]$ShaderDirectory,
    [string]$LegacyProbePipeline,
    [string]$ProbeInputs
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw '確認にはworkspace内の新しい出力先が必要です。'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not(Test-Path -LiteralPath $taskDotnet)){throw '固定.NET工具が必要です。既存のsdk setup手順を参照してください。SDK公開は不要です。'}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-Limits([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('実行：'+$Name)
    if($Name-eq'build-NativeAOT'){
        . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
        $taskPreviousPath=$env:PATH
        try{
            # 長大な継承PATHはcmdの検出を妨げる。変更はこのBuild process内だけに留める。
            $env:PATH=([IO.Path]::GetDirectoryName((Get-Command pwsh).Source))+';'+(Join-Path $env:SystemRoot 'System32')+';'+$env:SystemRoot+';'+(Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer')+';'+[IO.Path]::GetDirectoryName($taskDotnet)
            $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
            $taskNative|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'native-environment.json') -Encoding utf8
            $taskResult=Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $Executable -Arguments $Arguments -WorkingDirectory $taskRoot
        }finally{$env:PATH=$taskPreviousPath}
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskResult.StandardOutput+$taskResult.StandardError)
        $taskCommands.Add([ordered]@{name=$Name;arguments=$Arguments;processId=$null;exitCode=$taskResult.ExitCode;wallMilliseconds=$taskResult.WallClockMilliseconds;nativeEnvironment=$taskNative.Fingerprint})
        if($taskResult.ExitCode-ne0){throw ('実行失敗：'+$Name+'。原本logを確認してください。')}
        return
    }
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot
    $taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskOut.GetAwaiter().GetResult()+$taskErr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ('実行失敗：'+$Name+'。原本logを確認してください。')}
}
try{
    Invoke-Limits 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode','-p:NuGetAudit=false')
    $taskShaders=$null
    if($true){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)}
        else{Invoke-Limits 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'));$taskShaders=Join-Path $taskOutput 'shaders/a'}
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw '固定Shaderがありません。'}
    }
    $taskModes=if($Runtime-eq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)}
    foreach($taskMode in $taskModes){
        $taskAot=$taskMode-eq'NativeAOT';$taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-Limits ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet}
        $taskPrefix=if($taskAot){@()}else{@((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
        $taskCases=@('engine-limits-phase1c','engine-limits-phase1ab');if($Gpu){$taskCases=@('engine-limits-phase1c-storage')+$taskCases}
        foreach($taskCase in $taskCases){
            $taskRun=Join-Path $taskOutput ($taskMode+'-'+$taskCase);$taskArguments=@($taskPrefix)+@($taskCase,'--output',$taskRun,'--engine-root',$taskRoot)
            $taskArguments+=@('--shaders',$taskShaders)
            if($Gpu){$taskArguments+='--gpu'}
            if($taskCase-eq'engine-limits-phase1c-storage'-and$ProbeInputs){$taskArguments+=@('--probe-inputs',[IO.Path]::GetFullPath($ProbeInputs,$taskRoot))}
            if($taskCase-eq'engine-limits-phase1c'){
                if($LegacyProbePipeline){$taskArguments+=@('--legacy-tpb',[IO.Path]::GetFullPath($LegacyProbePipeline,$taskRoot))}
                elseif($Gpu){$taskArguments+=@('--legacy-tpb',(Join-Path $taskOutput ($taskMode+'-engine-limits-phase1c-storage/baseline.tpb')))}
            }
            Invoke-Limits ($taskMode+'-'+$taskCase) $taskHost $taskArguments
            $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
            if($taskReport.status-ne'passed'-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-ne'passed'){throw ('確認結果が不正：'+$taskCase)}
            if(@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU資源の未回収があります。'}
            $taskReports.Add([ordered]@{runtime=$taskMode;case=$taskCase;checks=@($taskReport.checks).Count;teardowns=@($taskReport.teardowns).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$Gpu.IsPresent;runtime=$Runtime;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='第1段階Cの製品容量・DPV7/TPB3・破損入力・別process復元・cache退役、A・Bの代表非退行と旧owner保持、全回収。SDK公開・他Target・画質・全frame60FPSは対象外。'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($taskFailure){throw $taskFailure}
Write-Host ('確認完了：'+$taskOutput)
