#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh output directory inside the workspace.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject = Join-Path $taskRoot 'src/Engine.Physics.Authoring.Probe/Engine.Physics.Authoring.Probe.csproj'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskFailure = $null; $taskChanges = @(); $taskProductChanges = @(); $taskLockChanges = @()
$taskProductsBefore = @(); $taskProductsAfter = @()
$taskSourceDirs = @('src/Engine.Core','src/Engine.Contracts','src/Engine.Simulation','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Physics.Authoring.Probe')
function Get-AuthoringHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-AuthoringJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 40)+"`n",$taskUtf8) }
function Get-AuthoringSources {
    $taskPaths = @('Directory.Build.props','global.json','NuGet.Config','eng/verify-physics-authoring.ps1','spec/physics-mutable-authoring-v14.md')
    foreach($taskDir in $taskSourceDirs) {
        $taskPaths += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDir) -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs','.csproj') } | ForEach-Object { [IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/') })
    }
    foreach($taskPath in @($taskPaths | Sort-Object -Unique)) { [ordered]@{ path=$taskPath; bytes=(Get-Item -LiteralPath (Join-Path $taskRoot $taskPath)).Length; sha256=Get-AuthoringHash (Join-Path $taskRoot $taskPath) } }
}
function Get-AuthoringLocks {
    foreach($taskDir in $taskSourceDirs) {
        foreach($taskFile in @(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDir) -Recurse -File -Filter 'packages*.lock.json' | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | Sort-Object FullName)) { [ordered]@{ path=[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName); bytes=$taskFile.Length; sha256=Get-AuthoringHash $taskFile.FullName } }
    }
}
function Get-AuthoringProducts {
    foreach($taskMode in @('CoreCLR','NativeAOT')) {
        $taskDir=Join-Path $taskOutput ('products-'+$taskMode)
        if(Test-Path -LiteralPath $taskDir) {
            foreach($taskFile in @(Get-ChildItem -LiteralPath $taskDir -Recurse -File | Sort-Object FullName)) { [ordered]@{ path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName); bytes=$taskFile.Length; sha256=Get-AuthoringHash $taskFile.FullName } }
        }
        $taskDir=Join-Path $taskOutput ('private-'+$taskMode)
        if(Test-Path -LiteralPath $taskDir) {
            foreach($taskFile in @(Get-ChildItem -LiteralPath $taskDir -Recurse -File | Where-Object { $_.Name -ceq 'project.assets.json' -or $_.Name.EndsWith('.nuget.dgspec.json',[StringComparison]::Ordinal) } | Sort-Object FullName)) { [ordered]@{ path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName); bytes=$taskFile.Length; sha256=Get-AuthoringHash $taskFile.FullName } }
        }
    }
}
function Compare-AuthoringInventory($Before,$After) {
    $taskOld=@($Before|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256}); $taskNew=@($After|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256})
    if($taskOld.Count -eq 0 -and $taskNew.Count -eq 0) { return }
    if($taskOld.Count -eq 0 -or $taskNew.Count -eq 0) { return [ordered]@{before=$taskOld;after=$taskNew} }
    Compare-Object $taskOld $taskNew -CaseSensitive
}
function Invoke-Authoring([string]$Name,[string]$Exe,[string[]]$Arguments) {
    Write-Host ('Running authoring '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName=$Exe; $taskInfo.WorkingDirectory=$taskRoot
    $taskInfo.UseShellExecute=$false; $taskInfo.CreateNoWindow=$true; $taskInfo.RedirectStandardOutput=$true; $taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::new(); $taskProcess.StartInfo=$taskInfo; $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try {
        if(-not $taskProcess.Start()){throw ('Unable to start '+$Name)}
        $taskPid=$taskProcess.Id; $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskCode=$taskProcess.ExitCode; $taskText=$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult()
        $taskLog=Join-Path $taskOutput ($Name+'.log'); [IO.File]::WriteAllText($taskLog,$taskText,$taskUtf8)
        $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskCode;executable=$Exe;arguments=$Arguments;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;logSha256=Get-AuthoringHash $taskLog})
        if($taskCode -ne 0){throw ($Name+' failed; see '+$taskLog)}
        return $taskPid
    } finally {$taskWatch.Stop();$taskProcess.Dispose()}
}
function Run-Authoring([string]$Name,[string]$Mode,[string[]]$Arguments) {
    $taskProgram=Join-Path $taskOutput ('products-'+$Mode+'/Engine.Physics.Authoring.Probe.'+$(if($Mode -ceq 'CoreCLR'){'dll'}else{'exe'}))
    if($Mode -ceq 'CoreCLR'){$taskPid=Invoke-Authoring $Name $taskDotnet (@($taskProgram)+$Arguments)}else{$taskPid=Invoke-Authoring $Name $taskProgram $Arguments}
    $taskRun=Join-Path $taskOutput $Name; $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json -Depth 100
    if($taskReport.schemaVersion -ne 1 -or $null -ne $taskReport.failure -or $taskReport.checks -ne @($taskReport.results).Count){throw ('Report schema/result count differs: '+$Name)}
    if($taskReport.status -cne 'passed' -or $taskReport.runtime -cne $Mode -or $taskReport.processId -ne $taskPid -or $taskReport.checks -lt 1 -or @($taskReport.results|Where-Object{-not $_.passed}).Count -ne 0 -or $taskReport.contract -cne 'rigid-ecs-mutableterrain96-primitivecas-singleedit-fullhandle-fifo64-ownedauthoring-fullsave-v14' -or $taskReport.payloadSha256 -cne (Get-AuthoringHash (Join-Path $taskRun 'checks.tsv'))) {throw ('Report identity/checks differ: '+$Name)}
    $taskReports.Add([ordered]@{name=$Name;runtime=$Mode;processId=$taskPid;checks=$taskReport.checks;payloadSha256=$taskReport.payloadSha256;reportSha256=Get-AuthoringHash (Join-Path $taskRun 'report.json')})
    return $taskPid
}
function Compare-AuthoringBytes([string]$Name,[string]$Expected,[string]$Actual) {
    $taskA=[IO.File]::ReadAllBytes($Expected);$taskB=[IO.File]::ReadAllBytes($Actual)
    $taskSame=[Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$taskSame;bytes=$taskA.Length;expected=[IO.Path]::GetRelativePath($taskOutput,$Expected);actual=[IO.Path]::GetRelativePath($taskOutput,$Actual);expectedSha256=Get-AuthoringHash $Expected;actualSha256=Get-AuthoringHash $Actual})
    if(-not $taskSame){throw ('Complete byte comparison failed: '+$Name)}
}
$taskBefore=@(Get-AuthoringSources);$taskLocksBefore=@(Get-AuthoringLocks)
Write-AuthoringJson (Join-Path $taskOutput 'sources-before.json') $taskBefore
Write-AuthoringJson (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
try {
    foreach($taskMode in @('CoreCLR','NativeAOT')) {
        $taskPrivate=Join-Path $taskOutput ('private-'+$taskMode);$taskProduct=Join-Path $taskOutput ('products-'+$taskMode)
        $taskProperties=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+$taskPrivate+'/unused-private.lock.json'),'-p:NuGetAudit=false',('-p:PublishAot='+$(if($taskMode -ceq 'NativeAOT'){'true'}else{'false'})))
        $taskBase=@($taskProject,'-r','win-x64','--artifacts-path',$taskPrivate)+$taskProperties
        $null=Invoke-Authoring ('restore-'+$taskMode) $taskDotnet (@('restore')+$taskBase+@('--source',(Join-Path $taskRoot '.cache/nuget/packages')))
        $taskVerb=$(if($taskMode -ceq 'NativeAOT'){'publish'}else{'build'})
        $null=Invoke-Authoring ('build-'+$taskMode) $taskDotnet (@($taskVerb)+$taskBase+@('--no-restore','-c','Release','-o',$taskProduct))
    }
    $taskProductsBefore=@(Get-AuthoringProducts);Write-AuthoringJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    $taskFiles=@('checks.tsv','numeric-states.tsv','authoring-session-cases.tsv','authoring-resume.bin','authoring-resume-expected.tsv','authoring-resume-events-expected.bin','authoring-resume-final.bin')
    foreach($taskMode in @('CoreCLR','NativeAOT')) {
        $taskMain=Join-Path $taskOutput $taskMode; $taskRepeat=Join-Path $taskOutput ($taskMode+'-repeat'); $taskResume=Join-Path $taskOutput ($taskMode+'-resume')
        $taskMainPid=Run-Authoring $taskMode $taskMode @('--output',$taskMain)
        $null=Run-Authoring ($taskMode+'-repeat') $taskMode @('--output',$taskRepeat)
        foreach($taskFile in $taskFiles){Compare-AuthoringBytes ($taskMode+'-repeat-'+$taskFile) (Join-Path $taskMain $taskFile) (Join-Path $taskRepeat $taskFile)}
        if($taskMode -ceq 'NativeAOT'){foreach($taskFile in $taskFiles){Compare-AuthoringBytes ('cross-runtime-'+$taskFile) (Join-Path (Join-Path $taskOutput 'CoreCLR') $taskFile) (Join-Path $taskMain $taskFile)}}
        $taskResumePid=Run-Authoring ($taskMode+'-resume') $taskMode @('--resume',(Join-Path $taskMain 'authoring-resume.bin'),'--output',$taskResume)
        if($taskResumePid -eq $taskMainPid){throw 'Separate process resume must use a different actual PID.'}
        Compare-AuthoringBytes ($taskMode+'-128-full-state') (Join-Path $taskMain 'authoring-resume-expected.tsv') (Join-Path $taskResume 'states.tsv')
        Compare-AuthoringBytes ($taskMode+'-128-all-events') (Join-Path $taskMain 'authoring-resume-events-expected.bin') (Join-Path $taskResume 'events.bin')
        Compare-AuthoringBytes ($taskMode+'-128-full-final') (Join-Path $taskMain 'authoring-resume-final.bin') (Join-Path $taskResume 'final.bin')
        $taskResumes.Add([ordered]@{runtime=$taskMode;mainPid=$taskMainPid;resumePid=$taskResumePid;ticks=128})
    }
} catch {$taskFailure=$_.Exception.ToString()}
$taskAfter=@(Get-AuthoringSources);$taskLocksAfter=@(Get-AuthoringLocks);$taskProductsAfter=@(Get-AuthoringProducts)
$taskChanges=@(Compare-AuthoringInventory $taskBefore $taskAfter);$taskLockChanges=@(Compare-AuthoringInventory $taskLocksBefore $taskLocksAfter)
if($taskProductsBefore.Count -gt 0){$taskProductChanges=@(Compare-AuthoringInventory $taskProductsBefore $taskProductsAfter)}
Write-AuthoringJson (Join-Path $taskOutput 'sources-after.json') $taskAfter
Write-AuthoringJson (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
Write-AuthoringJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
if($taskChanges.Count -ne 0 -or $taskLockChanges.Count -ne 0 -or $taskProductChanges.Count -ne 0){if($null -eq $taskFailure){$taskFailure='Declared source, shared locks, or private products changed during verification.'}}
Write-AuthoringJson (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$false;sourceCount=$taskBefore.Count;sourceChanges=$taskChanges;sharedLockChanges=$taskLockChanges;productCount=$taskProductsBefore.Count;productChanges=$taskProductChanges;dotnetSha256=Get-AuthoringHash $taskDotnet;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();resumes=$taskResumes.ToArray();comparisonCount=$taskComparisons.Count;comparedBytes=($taskComparisons|ForEach-Object{[long]$_.bytes}|Measure-Object -Sum).Sum;byteComparisons=$taskComparisons.ToArray();scope='Windows x64 numeric Terrain/Body-definition and RIGSES14 authoring CPU fixtures, CoreCLR/NativeAOT repeats and two separate-PID 128Tick full-state/event/save resumes. Six public dependency source directories, this verifier/config/spec and private products are inventoried. No Game3/SDK7/Lab14/Console/GPU, general controller, parallel, performance, other Target, full regression, G5/CI/formal checkpoint certification.'})
if($taskFailure){Write-Error $taskFailure;exit 1}
Write-Host ('Authoring verification passed: '+$taskOutput)
