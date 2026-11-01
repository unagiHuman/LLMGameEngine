#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$PreparedDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskRuns=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new()
$taskFailure=$null
function Invoke-Production([string]$Name,[string]$Exe,[string[]]$Arguments){
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Exe);$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskClock=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskStart);$taskPid=$taskProcess.Id
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskText=$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult();[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskText);$taskClock.Stop();$taskRuns.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskProcess.ExitCode;passed=$taskProcess.ExitCode-eq0;wallMs=$taskClock.Elapsed.TotalMilliseconds});if($taskProcess.ExitCode-ne0){throw ($Name+' failed: '+$taskText.Substring([Math]::Max(0,$taskText.Length-3000)))}}
    finally{$taskProcess.Dispose()}
}
function Build-Production([string]$Name,[string]$Project,[bool]$Native=$false){
    $taskArtifact=Join-Path $taskOutput ($Name+'-build');$taskProducts=Join-Path $taskOutput ($Name+'-products');$taskAot=if($Native){'true'}else{'false'}
    $taskPrivate=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifact 'unused-private.lock.json')))
    Invoke-Production ($Name+'-restore') $taskDotnet (@('restore',$Project,'-r','win-x64','-p:EnableGameDevelopment=true',('-p:PublishAot='+$taskAot),'-p:NuGetAudit=false','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskArtifact)+$taskPrivate)
    Invoke-Production ($Name+'-build') $taskDotnet (@($(if($Native){'publish'}else{'build'}),$Project,'-c','Release','-r','win-x64','-p:EnableGameDevelopment=true',('-p:PublishAot='+$taskAot),'--no-restore','--artifacts-path',$taskArtifact,'-o',$taskProducts)+$taskPrivate)
    return Join-Path $taskProducts (([IO.Path]::GetFileNameWithoutExtension($Project))+$(if($Native){'.exe'}else{'.dll'}))
}
function Check-ProductionReport([string]$Directory){
    $taskReport=Get-Content -LiteralPath (Join-Path $Directory 'report.json') -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'){throw ('Report failed: '+$Directory)}
}
function Compare-Production([string]$Expected,[string]$Actual){
    $taskA=[IO.File]::ReadAllBytes($Expected);$taskB=[IO.File]::ReadAllBytes($Actual)
    $taskEqual=[Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)
    $taskComparisons.Add([ordered]@{expected=[IO.Path]::GetRelativePath($taskOutput,$Expected);actual=[IO.Path]::GetRelativePath($taskOutput,$Actual);bytes=$taskA.Length;passed=$taskEqual;sha256=(Get-FileHash -LiteralPath $Expected).Hash.ToLowerInvariant()})
    if(-not$taskEqual){throw 'Complete bytes differ.'}
}
try{
    $taskGameProject=Join-Path $taskRoot 'src/Samples.PhysicsController/Samples.PhysicsController.csproj'
    if($PreparedDirectory){
        $taskPrepared=[IO.Path]::GetFullPath($PreparedDirectory,$taskRoot)
        if(-not$taskPrepared.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Prepared products must be inside this checkout.'}
        foreach($taskReceipt in @('game-cpu','native-resume','sdk-cpu','lab-cpu-joint','lab-cpu-yaw','lab-resume','lab-gpu-joint','lab-gpu-yaw')){Check-ProductionReport (Join-Path $taskPrepared $taskReceipt)}
        $taskGame=Join-Path $taskPrepared 'game-core-products/Samples.PhysicsController.dll'
        $taskNative=Join-Path $taskPrepared 'game-native-products/Samples.PhysicsController.exe'
        $taskSdkProject=Join-Path $taskPrepared 'sdk/ControllerSdk9.csproj'
        $taskSdkProgram=Join-Path $taskPrepared 'sdk-core-products/ControllerSdk9.dll'
        $taskShaders=Join-Path $taskPrepared 'shaders/a'
    }else{
        $taskGame=Build-Production 'game-core' $taskGameProject
        Invoke-Production 'game-five-profiles' $taskDotnet @($taskGame,'--verify','--output',(Join-Path $taskOutput 'game-cpu'))
        Check-ProductionReport (Join-Path $taskOutput 'game-cpu')
        $taskNative=Build-Production 'game-native' $taskGameProject $true
        $taskPending=Join-Path $taskOutput 'game-cpu/Dynamic16-stabilized/pending.game'
        Invoke-Production 'native-resume' $taskNative @('--resume',$taskPending,'--output',(Join-Path $taskOutput 'native-resume'))
        Check-ProductionReport (Join-Path $taskOutput 'native-resume')
        Compare-Production (Join-Path $taskOutput 'game-cpu/Dynamic16-stabilized/expected.game') (Join-Path $taskOutput 'native-resume/resumed.game')
        $taskCli=Build-Production 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj')
        $taskSdk=Join-Path $taskOutput 'sdk'
        Invoke-Production 'sdk-create' $taskDotnet @($taskCli,'project','create','--name','ControllerSdk9','--path',$taskSdk,'--template','PhysicsControllerDevelopment','--engine-root',$taskRoot)
        $taskSdkProject=Join-Path $taskSdk 'ControllerSdk9.csproj'
        $taskSdkProgram=Build-Production 'sdk-core' $taskSdkProject
        Invoke-Production 'sdk-selected-mode' $taskDotnet @($taskSdkProgram,'--verify','--game-profile','joint18','--stabilized','true','--output',(Join-Path $taskOutput 'sdk-cpu'))
        Check-ProductionReport (Join-Path $taskOutput 'sdk-cpu')
        $taskLab=Build-Production 'lab' (Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj')
        foreach($taskCase in @(@('Joint18','true','joint'),@('Yaw17','false','yaw'))){
            $taskLabOutput=Join-Path $taskOutput ('lab-cpu-'+$taskCase[2])
            Invoke-Production ('lab-cpu-'+$taskCase[2]) $taskDotnet @($taskLab,'--production-controller-only','--controller-profile',$taskCase[0],'--stabilized',$taskCase[1],'--output',$taskLabOutput)
            Check-ProductionReport $taskLabOutput
        }
        $taskLabParent=Join-Path $taskOutput 'lab-cpu-joint'
        Invoke-Production 'lab-resume' $taskDotnet @($taskLab,'--resume-production-controller',(Join-Path $taskLabParent 'production-resume.phylab'),'--output',(Join-Path $taskOutput 'lab-resume'))
        Check-ProductionReport (Join-Path $taskOutput 'lab-resume')
        Compare-Production (Join-Path $taskLabParent 'production-resume-expected.phylab') (Join-Path $taskOutput 'lab-resume/production-resume-actual.phylab')
        Compare-Production (Join-Path $taskLabParent 'production-resume-expected.tsv') (Join-Path $taskOutput 'lab-resume/production-resume-actual.tsv')
        Invoke-Production 'fixed-shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'))
        $taskShaders=Join-Path $taskOutput 'shaders/a'
        foreach($taskCase in @(@('Joint18','true','joint'),@('Yaw17','false','yaw'))){
            $taskLabOutput=Join-Path $taskOutput ('lab-gpu-'+$taskCase[2])
            Invoke-Production ('lab-gpu-'+$taskCase[2]) $taskDotnet @($taskLab,'--production-controller-gpu-smoke','--controller-profile',$taskCase[0],'--stabilized',$taskCase[1],'--shaders',$taskShaders,'--output',$taskLabOutput)
            Check-ProductionReport $taskLabOutput
        }
    }
    foreach($taskProduct in @($taskGame,$taskNative,$taskSdkProject,$taskSdkProgram,(Join-Path $taskShaders 'forward.vert.spv'))){if(-not(Test-Path -LiteralPath $taskProduct -PathType Leaf)){throw 'Required checked products are missing.'}}
    $taskConsole=Build-Production 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj')
    foreach($taskCase in @(@('sdk-joint','joint18','true','CoreCLR',$taskSdkProject,$taskSdkProgram),@('sample-yaw','yaw17','false','CoreCLR',$taskGameProject,$taskGame),@('native-dynamic','dynamic16','true','NativeAOT',$taskGameProject,$taskNative))){
        $taskConsoleOutput=Join-Path $taskOutput ('console-'+$taskCase[0])
        Invoke-Production ('console-'+$taskCase[0]) $taskDotnet @($taskConsole,'--physics-development','--root',$taskRoot,'--project',$taskCase[4],'--program',$taskCase[5],'--profile',$taskCase[1],'--stabilized',$taskCase[2],'--runtime',$taskCase[3],'--shaders',$taskShaders,'--verify','--output',$taskConsoleOutput)
        Check-ProductionReport $taskConsoleOutput
        foreach($taskExit in Get-ChildItem -LiteralPath $taskConsoleOutput -Filter exit.json -Recurse){
            $taskExitReport=Get-Content -LiteralPath $taskExit.FullName -Raw|ConvertFrom-Json
            if($taskExitReport.status-cne'passed'-or$taskExitReport.resources.live-ne0-or$taskExitReport.resources.allocationBytes-ne0-or$taskExitReport.resources.created-ne$taskExitReport.resources.destroyed){throw 'Console Runner teardown failed.'}
        }
    }
}
catch{$taskFailure=$_.Exception.ToString();[Console]::Error.WriteLine($taskFailure)}
finally{[ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;runs=$taskRuns.ToArray();comparisons=$taskComparisons.ToArray();preparedParent=$PreparedDirectory;scope='Windows x64 short production integration only. PreparedDirectory reuses its checked CPU/SDK/Lab products and runs only three Console paths. Default: five numeric modes, one Native resume, SDK9, two Lab modes, one Lab resume and three Console paths. No full old G5, source clone, long-run timing, other Targets or CI.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8}
if($taskFailure){exit 1}