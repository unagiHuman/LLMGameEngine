#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$BaselineDirectory,
    [Parameter(Mandatory)][string]$ShadowPackage,
    [string]$EngineRoot,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [switch]$Gpu=$true
)
# Uses an already built product and fixed shaders. Build/GPU suites must be serialized by the caller.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside the working copy.'}
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskBaseline=[IO.Path]::GetFullPath($BaselineDirectory,$taskRoot)
$taskShadowPackage=[IO.Path]::GetFullPath($ShadowPackage,$taskRoot)
$taskBaselineNames=@('capture-c16.dpv','capture-c32.dpv','report.json','summary.json','safe-center-c16.spb','safe-center-c16.spv','safe-center-c32.spb','safe-center-c32.spv','near-wall-c32.spb','near-wall-c32.spv','door-closed-c32.spb','door-closed-c32.spv')
foreach($taskBaselineName in $taskBaselineNames){if(-not(Test-Path -LiteralPath (Join-Path $taskBaseline $taskBaselineName) -PathType Leaf)){throw ('Missing fixed baseline: '+$taskBaselineName)}}
if(-not(Test-Path -LiteralPath $taskShadowPackage -PathType Leaf)){throw 'Missing fixed Shadow Capture package'}
$taskEngine=if($EngineRoot){[IO.Path]::GetFullPath($EngineRoot,$taskRoot)}else{$taskRoot}
$taskExecutable=if($Runtime-eq'CoreCLR'){Join-Path $taskEngine '.tools/dotnet/dotnet.exe'}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}
$taskEntry=if($Runtime-eq'CoreCLR'){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}else{$taskExecutable}
if(-not(Test-Path -LiteralPath $taskExecutable -PathType Leaf)-or-not(Test-Path -LiteralPath $taskEntry -PathType Leaf)){throw 'A built PipelineProbe and runtime are required; this verifier does not build.'}
$taskShaderNames=@('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')
foreach($taskShader in $taskShaderNames){if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}}
function Get-ProbeSharedCaptureInputs {
    foreach($taskFile in @(Get-ChildItem -LiteralPath $taskProduct -File|Where-Object{$_.Extension-in@('.dll','.exe','.json')}|Sort-Object Name)){
        [ordered]@{kind='product';path=$taskFile.FullName;bytes=$taskFile.Length;sha256=(Get-FileHash -LiteralPath $taskFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
    foreach($taskBaselineName in $taskBaselineNames){
        $taskPath=Join-Path $taskBaseline $taskBaselineName
        [ordered]@{kind='fixed-before';path=$taskPath;bytes=(Get-Item -LiteralPath $taskPath).Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
    [ordered]@{kind='fixed-shadow';path=$taskShadowPackage;bytes=(Get-Item -LiteralPath $taskShadowPackage).Length;sha256=(Get-FileHash -LiteralPath $taskShadowPackage -Algorithm SHA256).Hash.ToLowerInvariant()}
    foreach($taskShader in $taskShaderNames){
        $taskPath=Join-Path $taskShaders $taskShader
        [ordered]@{kind='fixed-shader';path=$taskPath;bytes=(Get-Item -LiteralPath $taskPath).Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskBefore=@(Get-ProbeSharedCaptureInputs)
[IO.File]::WriteAllText((Join-Path $taskOutput 'inputs-before.json'),(ConvertTo-Json -InputObject $taskBefore -Depth 5))
$taskArguments=@('probe-shared-capture','--engine-root',$taskEngine,'--baseline',$taskBaseline,'--shadow-package',$taskShadowPackage,'--output',(Join-Path $taskOutput 'probe-shared-capture'))
if($Gpu){$taskArguments+=@('--shaders',$taskShaders,'--gpu')}
$taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
if($Runtime-eq'CoreCLR'){$taskInfo.ArgumentList.Add($taskEntry)}
foreach($taskArgument in $taskArguments){$taskInfo.ArgumentList.Add($taskArgument)}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskEngine '.cache/dotnet-home';$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskEngine '.cache/nuget/packages'
Write-Host ('Running probe-shared-capture '+$Runtime)
$taskClock=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id
$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskTimedOut=-not$taskProcess.WaitForExit(600000)
if($taskTimedOut){$taskProcess.Kill($true);$taskProcess.WaitForExit()}
$taskCode=$taskProcess.ExitCode;$taskProcess.Dispose();$taskClock.Stop()
[IO.File]::WriteAllText((Join-Path $taskOutput 'probe-shared-capture.stdout.log'),$taskOut.GetAwaiter().GetResult())
[IO.File]::WriteAllText((Join-Path $taskOutput 'probe-shared-capture.stderr.log'),$taskErr.GetAwaiter().GetResult())
[IO.File]::WriteAllText((Join-Path $taskOutput 'commands.json'),(ConvertTo-Json -InputObject @([ordered]@{executable=$taskExecutable;arguments=@($taskInfo.ArgumentList);processId=$taskPid;exitCode=$taskCode;runtime=$Runtime;timedOut=$taskTimedOut}) -Depth 5))
$taskAfter=@(Get-ProbeSharedCaptureInputs)
[IO.File]::WriteAllText((Join-Path $taskOutput 'inputs-after.json'),(ConvertTo-Json -InputObject $taskAfter -Depth 5))
$taskUnchanged=(ConvertTo-Json -InputObject $taskBefore -Depth 5 -Compress)-ceq(ConvertTo-Json -InputObject $taskAfter -Depth 5 -Compress)
$taskReportPath=Join-Path $taskOutput 'probe-shared-capture/report.json'
$taskReport=if(Test-Path -LiteralPath $taskReportPath -PathType Leaf){Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json}else{$null}
$taskPassed=$taskCode-eq0-and-not$taskTimedOut-and$taskUnchanged-and$null-ne$taskReport-and$taskReport.status-ceq'passed'-and$taskReport.runtime-ceq$Runtime-and@($taskReport.checks).Count-gt0
if($Gpu){$taskPassed=$taskPassed-and$taskReport.gpuStatus-ceq'passed'-and@($taskReport.teardowns).Count-gt0}
$taskResources=if($null-ne$taskReport){@($taskReport.teardowns)}else{@()}
foreach($taskResource in $taskResources){if($taskResource.created-ne$taskResource.destroyed-or$taskResource.live-ne0-or$taskResource.allocationBytes-ne0){$taskPassed=$false}}
$taskSummary=[ordered]@{status=if($taskPassed){'passed'}else{'failed'};runtime=$Runtime;gpuRequested=[bool]$Gpu;exitCode=$taskCode;timedOut=$taskTimedOut;wallMilliseconds=$taskClock.Elapsed.TotalMilliseconds;productAndFixedShaderBytesUnchanged=$taskUnchanged;checks=if($null-ne$taskReport){@($taskReport.checks).Count}else{0};renderers=$taskResources.Count;reportPath=$taskReportPath;reportSha256=if(Test-Path -LiteralPath $taskReportPath -PathType Leaf){(Get-FileHash -LiteralPath $taskReportPath -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null};scope='One built-product run; input hashes are product/fixed-shader/before-package/old-pair/shadow checks, not an independently captured source closure or performance prediction.'}
[IO.File]::WriteAllText((Join-Path $taskOutput 'helper-report.json'),(ConvertTo-Json -InputObject $taskSummary -Depth 5))
if(-not$taskPassed){throw ('Failed probe-shared-capture; preserved reports/logs in '+$taskOutput)}
Write-Host ('Passed '+$taskOutput)
