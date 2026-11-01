#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$ShaderDirectory,[ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both')
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shaders are required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NuGetAudit='false'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-DeferredLighting([string]$Name,[string]$File,[string[]]$Arguments,[int]$ExpectedExit=0){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$File;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskClock=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskError.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskCode;seconds=$taskClock.Elapsed.TotalSeconds});if($taskCode-ne$ExpectedExit){throw ($Name+' failed; see its log.')}
}
try{
    Invoke-DeferredLighting 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    foreach($taskMode in $(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})){
        $taskAot=$taskMode-ceq'NativeAOT';$taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-DeferredLighting ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskPrefix=@();if(-not$taskAot){$taskPrefix+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode)
        Invoke-DeferredLighting ('run-'+$taskMode) $taskHost ($taskPrefix+@('deferred-lighting-probe','--output',$taskRun,'--engine-root',$taskRoot,'--gpu','--shaders',$taskShaders))
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Deferred lighting GPU report rejected.'}
        $taskChild=Get-Content -LiteralPath (Join-Path $taskRun 'restored/resources.json') -Raw|ConvertFrom-Json
        if($taskChild.live-ne0-or$taskChild.allocationBytes-ne0){throw 'Deferred lighting restore child resources remain.'}
        $taskPortable=Join-Path $taskRun 'portable/lighting';$taskCliProduct=Join-Path $taskOutput ('cli-'+$taskMode)
        $taskGraph=Join-Path $taskPortable 'program.ir.json';$taskLayout=Join-Path $taskPortable 'layout.json'
        $taskCliCases=@(
            @{name='build';arguments=@('build','--graph',$taskGraph,'--layout',$taskLayout,'--engine-root',$taskRoot,'--output',$taskCliProduct)},
            @{name='inspect';arguments=@('inspect','--package',(Join-Path $taskCliProduct 'package.json'))},
            @{name='node';arguments=@('inspect','--package',(Join-Path $taskCliProduct 'package.json'),'--node','0')},
            @{name='declaration';arguments=@('inspect','--graph',$taskGraph,'--layout',$taskLayout)}
        )
        foreach($taskCase in $taskCliCases){
            $taskName='cli-'+$taskMode+'-'+$taskCase.name
            Invoke-DeferredLighting $taskName $taskHost ($taskPrefix+@('--shader','gbuffer-lighting')+$taskCase.arguments)
            $taskReplyPath=Join-Path $taskOutput ($taskName+'.stdout.log');$taskReply=Get-Content -LiteralPath $taskReplyPath -Raw|ConvertFrom-Json
            if($taskReply.status-cne'passed'-or$taskReply.irSchemaVersion-ne14-or$taskReply.fields.Count-ne12-or$taskReply.deviceQueried-or$taskReply.bindingAbi-cne'engine-gbuffer-lighting-compute-v1'-or(Get-Item -LiteralPath $taskReplyPath).Length-ge32768){throw 'Deferred lighting CLI reply rejected.'}
        }
        $taskInvalid=Join-Path $taskOutput ('invalid-'+$taskMode+'.layout.json')
        [IO.File]::WriteAllText($taskInvalid,([IO.File]::ReadAllText($taskLayout).Replace('"BaseColorR"','"Zero"')))
        $taskInvalidName='cli-'+$taskMode+'-invalid'
        Invoke-DeferredLighting $taskInvalidName $taskHost ($taskPrefix+@('--shader','gbuffer-lighting','inspect','--graph',$taskGraph,'--layout',$taskInvalid)) 1
        $taskRejected=Get-Content -LiteralPath (Join-Path $taskOutput ($taskInvalidName+'.stdout.log')) -Raw|ConvertFrom-Json
        if($taskRejected.status-cne'failed'-or$taskRejected.failure-cne'GBUFFER_FIELD_MISSING'-or$taskRejected.authoringDiagnostics.Count-ne1){throw 'Deferred lighting CLI diagnostic rejected.'}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=$taskReport.checks.Count;cliCases=5;report=(Join-Path $taskRun 'report.json')})
    }
}catch{$taskFailure=$_.Exception.Message}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Typed current-pixel G-buffer to authored independent Linear HDR, direct lights/Cube IBL/one directional Shadow, per-pixel oracle, ROI/ownership/failure retention, owned other-PID redraw and native reclamation. Post/Present/Console/authoring Job closure/1080p performance/other Target remain unverified.'}|ConvertTo-Json -Depth 7))
if($taskFailure){throw $taskFailure}
Write-Host ('Deferred lighting passed: '+$taskOutput)
