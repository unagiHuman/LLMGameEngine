#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$SdkV2)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskPwsh=(Get-Command pwsh).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-Texture([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not $Passed){throw ('Texture integration check failed: '+$Name)}}
function Invoke-Texture([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();if(-not $taskProcess.WaitForExit(900000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw ('Timeout: '+$Name)};$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds});Confirm-Texture ($Name+'-exit') ($taskExit-eq0);$taskPid
}
function Build-Texture([string]$Name,[string]$Project,[string]$Runtime,[switch]$Development){
    $taskAot=($Runtime-ceq'NativeAOT').ToString().ToLowerInvariant();$taskProperties=@('-r','win-x64',('-p:PublishAot='+$taskAot));if($Development){$taskProperties+=@('-p:EnableGameDevelopment=true')}
    # Standard project locks include the AOT toolchain even for CoreCLR builds; development has distinct Runtime locks.
    $taskRestoreProperties=$(if($Development){$taskProperties}else{@('-r','win-x64','-p:PublishAot=true')})
    $null=Invoke-Texture ($Name+'-restore') $taskDotnet (@('restore',$Project)+$taskRestoreProperties+@('--locked-mode','-p:NuGetAudit=false'))
    $taskProducts=Join-Path $taskOutput ('build-'+$Name)
    $null=Invoke-Texture ($Name+'-build') $taskDotnet (@($(if($Runtime-ceq'NativeAOT'){'publish'}else{'build'}),$Project,'-c','Release','--no-restore')+$taskProperties+@('-o',$taskProducts));$taskProducts
}
try{
    $taskSample=Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj';$taskConsole=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj'
    $taskShaders=Join-Path $taskOutput 'shaders';$taskDevShaders=Join-Path $taskOutput 'development-shaders'
    $null=Invoke-Texture 'fixed-p6-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)
    $null=Invoke-Texture 'fixed-development-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-development-shaders.ps1'),'-OutputDirectory',$taskDevShaders)
    $taskProbeProduct=Build-Texture 'gameplay-probe' (Join-Path $taskRoot 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj') 'CoreCLR'
    $taskInputs=Join-Path $taskOutput 'input-fixtures';$null=Invoke-Texture 'input-fixtures' $taskDotnet @((Join-Path $taskProbeProduct 'Engine.Gameplay.Probe.dll'),'--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',$taskInputs);$taskInput=Join-Path $taskInputs 'input-open.json'
    $taskRevision=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD).Trim();if($LASTEXITCODE-ne0-or$taskRevision-notmatch'^[0-9a-f]{40}$'){throw 'Actual Git source revision is required.'}
    $taskScopeFiles=[Collections.Generic.List[string]]::new()
    foreach($taskName in @('src','eng','assets','tests','spec','third_party')){$taskDirectory=Join-Path $taskRoot $taskName;if(Test-Path -LiteralPath $taskDirectory){foreach($taskFile in [IO.Directory]::EnumerateFiles($taskDirectory,'*',[IO.SearchOption]::AllDirectories)){if(-not([IO.Path]::GetRelativePath($taskRoot,$taskFile).Split([char[]]@([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar))|Where-Object{$_-cin@('bin','obj','.git','.cache','artifacts')})){$taskScopeFiles.Add($taskFile)}}}}
    foreach($taskName in @('Directory.Build.props','Directory.Build.targets','global.json','NuGet.Config','LLMGameEngine.slnx','.gitattributes','.github/workflows/windows-core.yml')){$taskFile=Join-Path $taskRoot $taskName;if(Test-Path -LiteralPath $taskFile){$taskScopeFiles.Add($taskFile)}}
    $taskScope=@($taskScopeFiles.ToArray()|Sort-Object -Unique -CaseSensitive|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$_).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $_).Length}})
    $taskCanonical=[string]::Join("`n",@($taskScope|ForEach-Object{$_.path+'='+$_.sha256}));$taskScopeHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskCanonical)))
    $taskScope|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-files.json') -Encoding utf8
    $taskConsoleProducts=@{}
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskProduct=Build-Texture ('sample-'+$taskRuntime) $taskSample $taskRuntime -Development
        $taskHost=$(if($taskRuntime-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskProduct 'Samples.GravityGate.exe'});$taskPrefix=@();if($taskRuntime-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskProduct 'Samples.GravityGate.dll'))}
        $taskCpu=Join-Path $taskOutput ('cpu-'+$taskRuntime)
        $taskPid=Invoke-Texture ('cpu-'+$taskRuntime) $taskHost ($taskPrefix+@('--development-texture-suite','--input',$taskInput,'--shaders',(Join-Path $taskShaders 'a'),'--development-shaders',(Join-Path $taskDevShaders 'a'),'--output',$taskCpu,'--source-revision',$taskRevision,'--source-scope-sha',$taskScopeHash))
        $taskReport=Get-Content -LiteralPath (Join-Path $taskCpu 'report.json') -Raw|ConvertFrom-Json;Confirm-Texture ('cpu-'+$taskRuntime+'-report') ($taskReport.status-ceq'passed'-and$taskReport.processId-eq$taskPid-and@($taskReport.checks|Where-Object{-not $_.passed}).Count-eq0-and$taskReport.buildIdentity.runtime-ceq$taskRuntime)
        $taskCases.Add([ordered]@{name=('cpu-'+$taskRuntime);runtime=$taskRuntime;gpu=$false;checks=@($taskReport.checks).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskCpu 'report.json'))})
        $taskConsoleProducts[$taskRuntime]=Build-Texture ('console-'+$taskRuntime) $taskConsole $taskRuntime -Development
    }
    $taskGames=[Collections.Generic.List[object]]::new();$taskGames.Add(@{name='sample-CoreCLR';runtime='CoreCLR';project=$taskSample});$taskGames.Add(@{name='sample-NativeAOT';runtime='NativeAOT';project=$taskSample})
    if($SdkV2){
        $taskGenerator=Build-Texture 'sdk-generator' (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') 'CoreCLR';$taskGenerated=Join-Path $taskOutput 'sdk-v2-project'
        $null=Invoke-Texture 'generate-sdk-v2' $taskDotnet @((Join-Path $taskGenerator 'Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate-development'),'--engineRoot',$taskRoot,'--name','TextureGate','--output',$taskGenerated)
        $taskGeneratedProject=Join-Path $taskGenerated 'TextureGate.csproj';$null=Invoke-Texture 'sdk-first-lock' $taskDotnet @('restore',$taskGeneratedProject,'-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false','--force-evaluate')
        $taskGeneratedProducts=Build-Texture 'sdk-v2-core' $taskGeneratedProject 'CoreCLR' -Development
        Confirm-Texture 'sdk-v2-presentation-template-propagated' ((Get-Content -LiteralPath (Join-Path $taskGenerated 'DevelopmentPresentation.cs') -Raw).Contains('ForwardTexturePayload.Apply',[StringComparison]::Ordinal))
        $taskGames.Add(@{name='sdk-v2-CoreCLR';runtime='CoreCLR';project=$taskGeneratedProject})
    }
    if($Gpu){
        foreach($taskGame in $taskGames){
            $taskDriver=$taskConsoleProducts[$taskGame.runtime];$taskHost=$(if($taskGame.runtime-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskDriver 'Engine.DebugConsole.exe'});$taskPrefix=@();if($taskGame.runtime-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskDriver 'Engine.DebugConsole.dll'))}
            $taskRun=Join-Path $taskOutput ('gpu-'+$taskGame.name)
            $taskPid=Invoke-Texture ('gpu-'+$taskGame.name) $taskHost ($taskPrefix+@('--game-development','--texture-probe','--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskGame.project,'--runtime',$taskGame.runtime,'--input',$taskInput,'--shaders',(Join-Path $taskShaders 'a'),'--development-shaders',(Join-Path $taskDevShaders 'a'),'--output',$taskRun,'--source-revision',$taskRevision))
            $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json;Confirm-Texture ('gpu-'+$taskGame.name+'-report') ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$taskGame.runtime-and$taskReport.gpu-and@($taskReport.checks|Where-Object{-not $_.passed}).Count-eq0)
            $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');Confirm-Texture ('gpu-'+$taskGame.name+'-two-runners') ($taskConnections.Count-eq2)
            foreach($taskConnection in $taskConnections){$taskDispose=Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'runner/renderer-evidence/renderer-dispose.json') -Raw|ConvertFrom-Json;Confirm-Texture ($taskGame.name+'-'+$taskConnection.Name+'-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-and$taskDispose.deviceWaitIdleResult-eq0);$taskReadbacks=@(Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'runner/renderer-evidence/renderer-readbacks.json') -Raw|ConvertFrom-Json);Confirm-Texture ($taskGame.name+'-'+$taskConnection.Name+'-actual-preview') (@($taskReadbacks|Where-Object{$_.mode-ceq'preview-color'-and$_.renderEpoch-eq2-and$_.readback.copies.Count-eq1-and$_.readback.copies[0].resourceId-ceq'color'-and$_.readback.submittedSerial-eq$_.readback.completedSerial}).Count-ge1)}
            $taskCases.Add([ordered]@{name=('gpu-'+$taskGame.name);runtime=$taskGame.runtime;gpu=$true;checks=@($taskReport.checks).Count;renderers=$taskConnections.Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});sdkV2=$SdkV2.IsPresent;nugetAudit='offline/unverified';commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();cases=$taskCases.ToArray();scope='Windows x64 nearest Texture v2 Console/Runner main paths. No visible UI performance, full legacy regression, fresh clone, hosted CI, formal acceptance or other Target.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Development Texture v2 verification passed: '+$taskOutput)
