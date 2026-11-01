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
function Invoke-StaticSpecular([string]$Name,[string]$File,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$File;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskClock=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskError.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskCode;seconds=$taskClock.Elapsed.TotalSeconds});if($taskCode-ne0){throw ($Name+' failed; see its log.')}
}
try{
    Invoke-StaticSpecular 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    foreach($taskMode in $(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})){
        $taskAot=$taskMode-ceq'NativeAOT';$taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-StaticSpecular ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskPrefix=@();if(-not$taskAot){$taskPrefix+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode)
        Invoke-StaticSpecular ('run-'+$taskMode) $taskHost ($taskPrefix+@('static-specular-probe','--output',$taskRun,'--engine-root',$taskRoot,'--gpu','--shaders',$taskShaders))
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Static specular Probe GPU report rejected.'}
        $taskChildren=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'restored-*')
        if($taskChildren.Count-ne2){throw 'Both Forward and Deferred restore children are required.'}
        foreach($taskChildDirectory in $taskChildren){
            $taskChild=Get-Content -LiteralPath (Join-Path $taskChildDirectory.FullName 'resources.json') -Raw|ConvertFrom-Json
            if($taskChild.live-ne0-or$taskChild.allocationBytes-ne0){throw 'Static specular Probe restore child resources remain.'}
        }
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=$taskReport.checks.Count;report=(Join-Path $taskRun 'report.json')})
    }
}catch{$taskFailure=$_.Exception.Message}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Public static six-face Scene reflection, GGX roughness mips, Forward/Deferred one/two local donors, optional AABB projection, owned cold/other-PID restore and native cleanup. Dynamic/visibility-aware/multibounce GI, capture shadows, general quality and long-term performance remain unverified.'}|ConvertTo-Json -Depth 7))
if($taskFailure){throw $taskFailure}
Write-Host ('Static specular Probe passed: '+$taskOutput)
