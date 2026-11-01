#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$Neural,[string]$Shaders,[string]$Post)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-MemoryPath([string]$Path){[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Path)){$Path}else{Join-Path $taskRoot $Path}))}
$taskOutput=Resolve-MemoryPath $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
if(($Neural-or$Shaders-or$Post)-and-not$Gpu){throw '-Neural, -Shaders and -Post require -Gpu.'}
$taskShaders=$null;$taskPost=$null
if($Shaders){$taskShaders=Resolve-MemoryPath $Shaders;if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw '-Shaders must point at an existing compiled shader directory (the a directory).'}}
if($Post){$taskPost=Resolve-MemoryPath $Post;if(-not(Test-Path -LiteralPath $taskPost -PathType Leaf)){throw '-Post must point at an existing authored Post package.'}}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskPwsh=(Get-Command pwsh).Source
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-Memory([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('Pipeline memory evidence rejected: '+$Name)}}
function Test-MemoryFlag($Memory,[string]$Flag){@([string]$Memory.properties-split',\s*')-ccontains$Flag}
function Invoke-Memory([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false'
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskTimeout=$false
    try{
        $taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(900000)){$taskTimeout=$true;$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;timedOut=$taskTimeout;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    Confirm-Memory ($Name+'-exit') (-not$taskTimeout-and$taskExit-eq0);$taskPid
}
function Confirm-MemoryReport([string]$Mode,[string]$Directory,[int]$ProcessId){
    $taskPath=Join-Path $Directory 'report.json';$taskReport=Get-Content -LiteralPath $taskPath -Raw|ConvertFrom-Json
    Confirm-Memory ($Mode+'-passed-report') ($taskReport.status-ceq'passed'-and$null-eq$taskReport.failure-and$taskReport.runtime-ceq$Mode-and$taskReport.processId-eq$ProcessId-and$taskReport.neural-eq$Neural.IsPresent-and@($taskReport.checks).Count-gt0-and@($taskReport.checks|Where-Object passed -ne $true).Count-eq0)
    $taskExpectedCases=@('hdr-bloom-fxaa');if($Neural){$taskExpectedCases+=@('neural-bloom-fxaa')}
    Confirm-Memory ($Mode+'-session-count') (@($taskReport.sessions).Count-eq($taskExpectedCases.Count*2))
    foreach($taskCase in $taskExpectedCases){
        $taskPair=@($taskReport.sessions|Where-Object case -CEQ $taskCase)
        Confirm-Memory ($Mode+'-'+$taskCase+'-allocation-pair') ($taskPair.Count-eq2-and[string]::Join('|',@($taskPair.allocation))-ceq'device-local|host-reference')
        foreach($taskSession in $taskPair){
            $taskName=$Mode+'-'+$taskCase+'-'+$taskSession.allocation;$taskResources=$taskSession.resources
            Confirm-Memory ($taskName+'-captures-and-dispose') ($taskSession.completed-eq$true-and$taskSession.captures-eq3-and-not[string]::IsNullOrEmpty($taskSession.device)-and$taskResources.live-eq0-and$taskResources.allocationBytes-eq0-and$taskResources.created-gt0-and$taskResources.created-eq$taskResources.destroyed-and$taskResources.poisoned-eq$false-and$taskResources.submittedSerial-eq$taskResources.completedSerial-and$taskSession.deviceDestroyed-eq$true-and$taskSession.deviceWaitIdleResult-eq0)
            $taskTensorIds=@('extracted','bloom','tone','fxaa');if($taskCase-ceq'neural-bloom-fxaa'){$taskTensorIds+=@('neural-y','neural-conv1','neural-conv2','neural-conv3','neural-conv4','neural-conv5')};$taskTensorIds+=@('scaled')
            $taskBefore=@($taskSession.beforeTensorReadback);$taskAfter=@($taskSession.afterTensorReadback);$taskTensors=@($taskSession.tensors)
            Confirm-Memory ($taskName+'-tensor-and-memory-identity') ([string]::Join('|',@($taskTensors.id))-ceq[string]::Join('|',$taskTensorIds)-and@($taskBefore|Group-Object resource|Where-Object Count -ne 1).Count-eq0-and@($taskAfter|Group-Object resource|Where-Object Count -ne 1).Count-eq0-and@($taskBefore|Where-Object resource -CEQ 'tensor-readback').Count-eq0)
            foreach($taskId in @($taskTensorIds)+@('packed')){
                $taskMemory=@($taskBefore|Where-Object resource -CEQ $taskId)
                Confirm-Memory ($taskName+'-gpu-'+$taskId) ($taskMemory.Count-eq1-and$taskMemory[0].bytes-gt0-and$taskMemory[0].allocationBytes-ge$taskMemory[0].bytes-and$(if($taskSession.allocation-ceq'device-local'){Test-MemoryFlag $taskMemory[0] 'DeviceLocalBit'}else{(Test-MemoryFlag $taskMemory[0] 'HostVisibleBit')-and(Test-MemoryFlag $taskMemory[0] 'HostCoherentBit')}))
            }
            $taskCpuIds=@('frame-uniform','frame-instances','frame-ui','frame-readback','pipeline-ui','pipeline-readback');if($taskCase-ceq'neural-bloom-fxaa'){$taskCpuIds+=@('neural-weights')}
            foreach($taskId in $taskCpuIds){$taskMemory=@($taskBefore|Where-Object resource -CEQ $taskId);Confirm-Memory ($taskName+'-cpu-'+$taskId) ($taskMemory.Count-eq1-and(Test-MemoryFlag $taskMemory[0] 'HostVisibleBit')-and(Test-MemoryFlag $taskMemory[0] 'HostCoherentBit'))}
            $taskStaging=@($taskAfter|Where-Object resource -CEQ 'tensor-readback');Confirm-Memory ($taskName+'-staging-role') ($taskStaging.Count-eq1-and(Test-MemoryFlag $taskStaging[0] 'HostVisibleBit')-and(Test-MemoryFlag $taskStaging[0] 'HostCoherentBit'))
            $taskNonHost=0
            foreach($taskTensor in $taskTensors){
                $taskSource=@($taskBefore|Where-Object resource -CEQ $taskTensor.id)[0];$taskRead=$taskTensor.readback;$taskCopy=@($taskRead.copies)
                if(-not(Test-MemoryFlag $taskSource 'HostVisibleBit')){$taskNonHost++}
                Confirm-Memory ($taskName+'-full-staged-'+$taskTensor.id) ($taskTensor.floats-gt0-and[ulong]$taskTensor.floats*4-eq[ulong]$taskSource.bytes-and$taskTensor.sha256-cmatch'^[0-9a-f]{64}$'-and$taskCopy.Count-eq1-and$taskCopy[0].resourceId-ceq$taskTensor.id-and$taskCopy[0].bufferOffset-eq0-and$taskCopy[0].bytes-eq$taskSource.bytes-and$taskRead.hostMappedBytes-eq$taskSource.bytes-and$taskRead.submittedSerial-gt0-and$taskRead.submittedSerial-eq$taskRead.completedSerial-and$taskStaging[0].bytes-ge$taskSource.bytes)
            }
            Confirm-Memory ($taskName+'-non-host-source-accounting') ($taskSession.nonHostVisibleTensorSources-eq$taskNonHost)
            $taskColor=Join-Path $Directory ($taskCase+'-'+$taskSession.allocation+'.rgba')
            Confirm-Memory ($taskName+'-color-artifact') ((Get-Item -LiteralPath $taskColor).Length-eq12288-and(Get-FileHash -LiteralPath $taskColor).Hash.ToLowerInvariant()-ceq$taskSession.colorSha256)
        }
        Confirm-Memory ($Mode+'-'+$taskCase+'-exact-reference-color') ($taskPair[0].colorSha256-ceq$taskPair[1].colorSha256)
        Confirm-Memory ($Mode+'-'+$taskCase+'-exact-reference-tensors') ([string]::Join('|',@($taskPair[0].tensors|ForEach-Object{$_.id+'='+$_.sha256}))-ceq[string]::Join('|',@($taskPair[1].tensors|ForEach-Object{$_.id+'='+$_.sha256})))
    }
    foreach($taskShader in $taskReport.shaderSha256.PSObject.Properties){Confirm-Memory ($Mode+'-shader-'+$taskShader.Name) ((Get-FileHash -LiteralPath (Join-Path $taskShaders $taskShader.Name)).Hash.ToLowerInvariant()-ceq$taskShader.Value)}
    $taskHost=$taskDotnet;if($Mode-ceq'NativeAOT'){$taskHost=Join-Path (Join-Path $taskOutput ('build-'+$Mode)) 'Engine.Rendering.PipelineProbe.exe'}
    Confirm-Memory ($Mode+'-host-identity') ((Get-FileHash -LiteralPath $taskHost).Hash.ToLowerInvariant()-ceq$taskReport.hostSha256)
    $taskReports.Add([ordered]@{runtime=$Mode;checks=@($taskReport.checks).Count;sessions=@($taskReport.sessions).Count;nonHostVisibleTensorSources=($taskReport.sessions|Measure-Object nonHostVisibleTensorSources -Sum).Sum;report=[IO.Path]::GetRelativePath($taskOutput,$taskPath);sha256=(Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant()})
}
try{
    if($Gpu-and-not$taskShaders){$taskShaderOutput=Join-Path $taskOutput 'shaders';$null=Invoke-Memory 'fixed-pipeline-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaderOutput);$taskShaders=Join-Path $taskShaderOutput 'a'}
    $null=Invoke-Memory 'locked-windows-sdk' $taskDotnet @('restore',(Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'),'--locked-mode','-p:NuGetAudit=false')
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        # This non-development lock retains the NativeAOT toolchain for both builds.
        $null=Invoke-Memory ('restore-'+$taskMode) $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode','-p:NuGetAudit=false')
        $taskProducts=Join-Path $taskOutput ('build-'+$taskMode);$taskAot=($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant();$taskVerb='build';if($taskMode-ceq'NativeAOT'){$taskVerb='publish'}
        $null=Invoke-Memory ('build-'+$taskMode) $taskDotnet @($taskVerb,$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot),'-o',$taskProducts)
        if($Gpu){
            $taskRun=Join-Path $taskOutput $taskMode;$taskArguments=@('pipeline-memory-probe','--shaders',$taskShaders,'--output',$taskRun)
            if($Neural){$taskArguments+=@('--model',(Join-Path $taskRoot 'assets/models/fsrcnn-small-x2/package.json'))};if($taskPost){$taskArguments+=@('--post',$taskPost)}
            $taskHost=$taskDotnet;if($taskMode-ceq'CoreCLR'){$taskArguments=@((Join-Path $taskProducts 'Engine.Rendering.PipelineProbe.dll'))+$taskArguments}else{$taskHost=Join-Path $taskProducts 'Engine.Rendering.PipelineProbe.exe'}
            $taskPid=Invoke-Memory ('gpu-'+$taskMode) $taskHost $taskArguments;Confirm-MemoryReport $taskMode $taskRun $taskPid
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});neural=$Neural.IsPresent;shaders=$taskShaders;post=$taskPost;nugetAudit='Disabled for this verification; vulnerability audit endpoint and vulnerability status remain unverified.';checks=$taskChecks.ToArray();commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Windows x64 focused direct Pipeline memory/equality/staged tensor readback/normal Dispose. Without -Gpu only builds are checked. No Console lifecycle, physical Present, performance budget, whole legacy regression, fresh clone, hosted CI or other Target certification.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Pipeline memory verification passed: '+$taskReports.Count+' GPU runtime reports; '+$taskChecks.Count+' helper checks; '+$taskOutput)
