#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$Gpu)

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if (-not $OutputDirectory) { $OutputDirectory = 'artifacts/physics-authoring-development/run-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8) }
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh directory inside the workspace.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskConsoleSourceChecks = [Collections.Generic.List[object]]::new()
$taskFailure = $null

function Get-MDevHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-MDevJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 40) + "`n", $taskUtf8) }
function Get-MDevInventory([string[]]$Directories, [string[]]$Files = @()) {
    $taskPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($taskPath in $Files) { $null = $taskPaths.Add($taskPath) }
    foreach ($taskDirectory in $Directories) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse) {
            if ($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]' -and ($taskFile.Extension -in @('.cs', '.csproj', '.template', '.slang') -or $taskFile.Name -ceq 'sdk-template.json')) {
                $null = $taskPaths.Add([IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName).Replace('\', '/'))
            }
        }
    }
    foreach ($taskPath in @($taskPaths | Sort-Object -CaseSensitive)) {
        $taskFullPath = Join-Path $taskRoot $taskPath
        [ordered]@{ path = $taskPath; exists = (Test-Path -LiteralPath $taskFullPath -PathType Leaf); bytes = $(if (Test-Path -LiteralPath $taskFullPath -PathType Leaf) { (Get-Item -LiteralPath $taskFullPath).Length } else { $null }); sha256 = $(if (Test-Path -LiteralPath $taskFullPath -PathType Leaf) { Get-MDevHash $taskFullPath } else { $null }) }
    }
}
function Compare-MDevInventory($Before, $After) {
    @(Compare-Object @($Before | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 }) @($After | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 }) -CaseSensitive)
}
function Invoke-MDev([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running ' + $Name)
    $taskStart = [Diagnostics.ProcessStartInfo]::new($Executable)
    $taskStart.WorkingDirectory = $taskRoot; $taskStart.UseShellExecute = $false; $taskStart.CreateNoWindow = $true
    $taskStart.RedirectStandardOutput = $true; $taskStart.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskStart.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskStart
    $taskWatch = [Diagnostics.Stopwatch]::StartNew(); $taskChildPid = $null; $taskExit = $null; $taskStartFailure = $null; $taskText = ''
    try {
        if (-not $taskProcess.Start()) { throw 'Process start failed.' }
        $taskChildPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskExit = $taskProcess.ExitCode
        $taskText = $taskStdout.GetAwaiter().GetResult() + $taskStderr.GetAwaiter().GetResult()
    } catch { $taskStartFailure = $_.Exception.ToString(); $taskText += "`n" + $taskStartFailure }
    finally { $taskProcess.Dispose(); $taskWatch.Stop() }
    $taskLog = Join-Path $taskOutput ($Name + '.log'); [IO.File]::WriteAllText($taskLog, $taskText, $taskUtf8)
    $taskRecord = [ordered]@{ name = $Name; processId = $taskChildPid; executable = $Executable; executableSha256 = $(if (Test-Path -LiteralPath $Executable) { Get-MDevHash $Executable } else { $null }); arguments = $Arguments; exitCode = $taskExit; failure = $taskStartFailure; wallMilliseconds = $taskWatch.Elapsed.TotalMilliseconds; log = [IO.Path]::GetRelativePath($taskOutput, $taskLog).Replace('\', '/'); logSha256 = Get-MDevHash $taskLog }
    $taskCommands.Add($taskRecord)
    if ($taskExit -ne 0 -or $taskStartFailure) { throw ($Name + ' failed; see ' + $taskLog) }
    return $taskRecord
}
function Run-MDev([string]$Name, [string]$Program, [string[]]$Arguments) {
    if ($Program.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase)) { Invoke-MDev $Name $taskDotnet (@($Program) + $Arguments) }
    else { Invoke-MDev $Name $Program $Arguments }
}
function Build-MDev([string]$Name, [string]$Project, [string]$Runtime) {
    $taskProducts = Join-Path $taskOutput ('products-' + $Name); $taskArtifacts = Join-Path $taskOutput ('obj-' + $Name)
    $taskNative = $Runtime -ceq 'NativeAOT'; $taskAot = $taskNative.ToString().ToLowerInvariant()
    $taskPrivate = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false', ('-p:NuGetLockFilePath=' + (Join-Path $taskArtifacts 'unused-private.lock.json')))
    $null = Invoke-MDev ('restore-' + $Name) $taskDotnet (@('restore', $Project, '-r', 'win-x64', ('-p:PublishAot=' + $taskAot), '-p:EnableGameDevelopment=true', '-p:NuGetAudit=false', '--source', $env:NUGET_PACKAGES, '--artifacts-path', $taskArtifacts) + $taskPrivate)
    $null = Invoke-MDev ('build-' + $Name) $taskDotnet (@($(if ($taskNative) { 'publish' } else { 'build' }), $Project, '-c', 'Release', '-r', 'win-x64', '--no-restore', ('-p:PublishAot=' + $taskAot), '-p:EnableGameDevelopment=true', '--artifacts-path', $taskArtifacts, '-o', $taskProducts) + $taskPrivate)
    $taskBuilds.Add([ordered]@{ name = $Name; runtime = $Runtime; directory = [IO.Path]::GetRelativePath($taskOutput, $taskProducts); artifactsDirectory = [IO.Path]::GetRelativePath($taskOutput, $taskArtifacts) })
    Join-Path $taskProducts ([IO.Path]::GetFileNameWithoutExtension($Project) + $(if ($taskNative) { '.exe' } else { '.dll' }))
}
function Read-MDevReport([string]$Name, [string]$Directory, [string]$Runtime, $Command) {
    $taskPath = Join-Path $Directory 'report.json'; $taskReport = Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json
    $taskCheckCount = $(if ($taskReport.checks -is [array]) { @($taskReport.checks).Count } else { $taskReport.checks })
    $taskReports.Add([ordered]@{ name = $Name; runtime = $taskReport.runtime; processId = $taskReport.processId; status = $taskReport.status; checks = $taskCheckCount; controls = $taskReport.controls; rawChecks = $taskReport.checks; report = [IO.Path]::GetRelativePath($taskOutput, $taskPath).Replace('\', '/'); reportSha256 = Get-MDevHash $taskPath })
    if ($taskReport.status -cnotin @('passed', 'success') -or $taskReport.runtime -cne $Runtime -or $taskReport.processId -ne $Command.processId) { throw ('Report identity failed: ' + $Name) }
    if ($taskReport.checks -is [array] -and @($taskReport.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -gt 0) { throw ('Rejected raw checks: ' + $Name) }
    if ($taskReport.results -and (@($taskReport.results).Count -ne $taskCheckCount -or @($taskReport.results | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -gt 0)) { throw ('Rejected or incomplete result list: ' + $Name) }
    if ($Name -cmatch '^(Sample|Sdk)-(CoreCLR|NativeAOT)$' -and $taskCheckCount -ne 341) { throw ('Authoring main check count: ' + $Name) }
    if ($Name -cmatch '^(Sample|Sdk)-(CoreCLR|NativeAOT)-resume$' -and $taskCheckCount -ne 263) { throw ('Authoring resume check count: ' + $Name) }
    if ($Name -cmatch '^Boundary-' -and ($taskCheckCount -ne 254 -or $taskReport.rows -ne 258)) { throw ('Boundary check/row count: ' + $Name) }
    if ($Name -cmatch '^(Sample|Sdk)-(CoreCLR|NativeAOT)(-resume)?$') {
        foreach ($taskFile in @('states.tsv','events.tsv')) { if ([IO.File]::ReadAllLines((Join-Path $Directory $taskFile)).Length -ne 128) { throw ('Authoring 128-Tick rows: ' + $Name + '/' + $taskFile) } }
    }
    return $taskReport
}
function Compare-MDev([string]$Name, [string]$Expected, [string]$Actual) {
    $taskExpected = [IO.File]::ReadAllBytes($Expected); $taskActual = [IO.File]::ReadAllBytes($Actual)
    $taskEqual = [Linq.Enumerable]::SequenceEqual[byte]($taskExpected, $taskActual)
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $taskEqual; bytes = $taskExpected.Length; expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/'); expectedSha256 = Get-MDevHash $Expected; actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/'); actualSha256 = Get-MDevHash $Actual })
    if (-not $taskEqual) { throw ('All bytes differ: ' + $Name) }
}
function Get-MDevProducts {
    if ($taskShaders -and (Test-Path -LiteralPath $taskShaders)) {
        foreach ($taskFile in Get-ChildItem -LiteralPath $taskShaders -Recurse -File | Sort-Object FullName) {
            [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');category='immutable-shader-product';bytes=$taskFile.Length;sha256=Get-MDevHash $taskFile.FullName}
        }
    }
    foreach($taskSdkDirectoryName in @('AuthoringSdk','LegacySdk5','LegacySdk6')){
        $taskSdkDirectory=Join-Path $taskOutput $taskSdkDirectoryName
        if(Test-Path -LiteralPath $taskSdkDirectory){foreach($taskFile in Get-ChildItem -LiteralPath $taskSdkDirectory -File){
            [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');category='generated-sdk-input';bytes=$taskFile.Length;sha256=Get-MDevHash $taskFile.FullName}
        }}
    }
    foreach ($taskBuild in $taskBuilds) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.directory) -Recurse -File | Sort-Object FullName) {
            [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'immutable-product'; bytes = $taskFile.Length; sha256 = Get-MDevHash $taskFile.FullName }
        }
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.artifactsDirectory) -Recurse -File | Sort-Object FullName) {
            if ($taskFile.Name -ceq 'project.assets.json' -or $taskFile.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'private-resolved-package-graph'; bytes = $taskFile.Length; sha256 = Get-MDevHash $taskFile.FullName }
            }
        }
    }
}
function Get-MDevProjectDirectories([string[]]$Directories) {
    $taskFound = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskQueue = [Collections.Generic.Queue[string]]::new()
    foreach ($taskDirectory in $Directories) {
        foreach ($taskProject in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Filter '*.csproj') { $taskQueue.Enqueue($taskProject.FullName) }
    }
    $taskVisited = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    while ($taskQueue.Count -gt 0) {
        $taskProjectPath = [IO.Path]::GetFullPath($taskQueue.Dequeue())
        if (-not $taskVisited.Add($taskProjectPath)) { continue }
        if (-not $taskProjectPath.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Declared project dependency escapes this source checkout.' }
        $taskParent = Split-Path $taskProjectPath -Parent
        $null = $taskFound.Add([IO.Path]::GetRelativePath($taskRoot, $taskParent).Replace('\', '/'))
        [xml]$taskProjectXml = [IO.File]::ReadAllText($taskProjectPath)
        foreach ($taskReference in $taskProjectXml.SelectNodes('//ProjectReference')) {
            $taskReferenced = [IO.Path]::GetFullPath([string]$taskReference.Include, $taskParent)
            if (-not (Test-Path -LiteralPath $taskReferenced -PathType Leaf)) { throw ('Declared project dependency missing: ' + $taskReferenced) }
            $taskQueue.Enqueue($taskReferenced)
        }
    }
    @($taskFound | Sort-Object -CaseSensitive)
}
$taskSourceDirectories = @('src/Engine.Core','src/Engine.Contracts','src/Engine.Simulation','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Development','src/Engine.Development.Probe','src/Engine.Reload.CoreClr','src/Engine.DebugConsole','src/Engine.Gameplay.SdkGenerator','src/Engine.Cli','src/Samples.PhysicsMutable','src/Engine.Physics.Lab','assets/templates/physics-mutable-development','assets/templates/physics-mutable-development-legacy-v1','assets/templates/physics-mutable-development-legacy-v2')
$taskSourceFiles = @('Directory.Build.props','global.json','NuGet.Config','eng/engine.ps1','eng/physics-console.ps1','eng/launch-physics-console.ps1','eng/physics-lab.ps1','eng/verify-physics-authoring-development.ps1','eng/verify-physics-mutable-development.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json')
$taskSharedDirectories = @('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Gameplay','assets/shaders')
$taskDependencies = @(Get-MDevProjectDirectories $taskSourceDirectories)
$taskSourceDirectories = @($taskSourceDirectories + @($taskDependencies | Where-Object { $_ -cnotin $taskSharedDirectories }) | Sort-Object -Unique)
$taskBefore = @(Get-MDevInventory $taskSourceDirectories $taskSourceFiles); $taskSharedBefore = @(Get-MDevInventory $taskSharedDirectories)
Write-MDevJson (Join-Path $taskOutput 'source-before.json') $taskBefore
Write-MDevJson (Join-Path $taskOutput 'shared-dependency-before.json') $taskSharedBefore
Write-MDevJson (Join-Path $taskOutput 'declared-project-dependencies.json') $taskDependencies
$taskProductsBefore=@(); $taskCaptures=[Collections.Generic.List[object]]::new(); $taskPrograms=@{}; $taskProjects=@{}
function Assert-AuthoringResources($Resources,[string]$Name) {
    if ($null -eq $Resources -or $Resources.live -ne 0 -or $Resources.allocationBytes -ne 0 -or $Resources.created -ne $Resources.destroyed -or $Resources.poisoned) { throw ('Unrecovered or poisoned native resources: '+$Name) }
}
function Confirm-AuthoringSdk([string]$Directory,[string]$Template,[int]$Version,[string]$Name,[bool]$Current) {
    $taskManifest=Get-Content -LiteralPath (Join-Path $Directory 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    $taskDescriptor=Get-Content -LiteralPath (Join-Path $Template 'sdk-template.json') -Raw | ConvertFrom-Json
    $taskTuple=@{5=@('physics-mutable-v1','DEVHOST1/MUTGAME1/RIGSES12');6=@('physics-mutable-v2','DEVHOST1/MUTGAME2/RIGSES13');7=@('physics-mutable-v3','DEVHOST1/MUTGAME3/RIGSES14')}[$Version]
    if($taskManifest.schemaVersion -ne $Version -or $taskManifest.templateId -cne $taskTuple[0] -or $taskManifest.serializer -cne $taskTuple[1] -or $taskManifest.templateSha256 -cne (Get-MDevHash (Join-Path $Template 'sdk-template.json'))){throw 'SDK exact tuple or descriptor hash differs.'}
    foreach($taskSource in $taskDescriptor.sourceFiles){
        $taskOriginal=Join-Path $Template $taskSource; $taskTarget=$taskSource.Replace('.template','')
        if($Current -and (Get-MDevHash $taskOriginal) -cne (Get-MDevHash (Join-Path $taskRoot ('src/Samples.PhysicsMutable/'+$taskTarget)))){throw ('Stale SDK7 template: '+$taskSource)}
        if([IO.File]::ReadAllText($taskOriginal).Replace('namespace Samples.PhysicsMutable;','namespace Generated.'+$Name+';') -cne [IO.File]::ReadAllText((Join-Path $Directory $taskTarget))){throw ('Generated source transformation: '+$taskSource)}
    }
    foreach($taskFile in $taskManifest.files){if((Get-MDevHash (Join-Path $Directory $taskFile.path)) -cne $taskFile.sha256){throw 'Generated file SHA differs from manifest.'}}
}
try {
    $taskCli=Build-MDev 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'CoreCLR'
    $taskConsole=Build-MDev 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') 'CoreCLR'
    $taskSdk=Join-Path $taskOutput 'AuthoringSdk'
    $null=Run-MDev 'create-sdk7' $taskCli @('project','create','--name','AuthoringSdk','--path',$taskSdk,'--template','PhysicsMutableDevelopment','--engine-root',$taskRoot)
    Confirm-AuthoringSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'AuthoringSdk' $true
    $taskProjects.Sample=Join-Path $taskRoot 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj'; $taskProjects.Sdk=Join-Path $taskSdk 'AuthoringSdk.csproj'
    $taskGenerator=Join-Path (Split-Path $taskCli -Parent) 'Engine.Gameplay.SdkGenerator.dll'
    foreach($taskVersion in @(5,6)){
        $taskName='LegacySdk'+$taskVersion; $taskDirectory=Join-Path $taskOutput $taskName
        $taskTemplate=Join-Path $taskRoot ('assets/templates/physics-mutable-development-legacy-v'+($taskVersion-4))
        $null=Run-MDev ('create-'+$taskName) $taskGenerator @('--template',$taskTemplate,'--engineRoot',$taskRoot,'--name',$taskName,'--output',$taskDirectory)
        Confirm-AuthoringSdk $taskDirectory $taskTemplate $taskVersion $taskName $false
        $taskProjects[$taskName]=Join-Path $taskDirectory ($taskName+'.csproj')
    }
    $taskGeneratedBefore=@(Get-MDevProducts | Where-Object category -ceq 'generated-sdk-input');Write-MDevJson (Join-Path $taskOutput 'generated-sdk-before-build.json') $taskGeneratedBefore
    foreach($taskGoldenDirectory in @('artifacts/physics-joints/integration-v4/LegacySdk-CoreCLR','artifacts/physics-joints/integration-v4/Sample-CoreCLR')) {
        foreach($taskFile in @('payload.tsv','states.tsv','pending.devhost','continuation.tsv','events.tsv','final.devhost')) { if (-not (Test-Path -LiteralPath (Join-Path $taskRoot ($taskGoldenDirectory+'/'+$taskFile)) -PathType Leaf)) { throw ('Required historical golden missing: '+$taskGoldenDirectory+'/'+$taskFile) } }
    }
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        foreach($taskProfile in @('Sample','Sdk')){$taskPrograms[$taskProfile+'-'+$taskRuntime]=Build-MDev ($taskProfile+'-'+$taskRuntime) $taskProjects[$taskProfile] $taskRuntime}
        foreach($taskProjectName in @('Lab','Boundary')){
            $taskProject=Join-Path $taskRoot $(if($taskProjectName -ceq 'Lab'){'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj'}else{'src/Engine.Development.Probe/Engine.Development.Probe.csproj'})
            $taskPrograms[$taskProjectName+'-'+$taskRuntime]=Build-MDev ($taskProjectName+'-'+$taskRuntime) $taskProject $taskRuntime
        }
    }
    foreach($taskName in @('LegacySdk5','LegacySdk6')){$taskPrograms[$taskName+'-CoreCLR']=Build-MDev ($taskName+'-CoreCLR') $taskProjects[$taskName] 'CoreCLR'}
    $taskGeneratedAfter=@(Get-MDevProducts | Where-Object category -ceq 'generated-sdk-input');Write-MDevJson (Join-Path $taskOutput 'generated-sdk-after-build.json') $taskGeneratedAfter
    if (@(Compare-MDevInventory $taskGeneratedBefore $taskGeneratedAfter).Count -ne 0) { throw 'Generated SDK inputs changed during Build.' }
    Confirm-AuthoringSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'AuthoringSdk' $true
    foreach($taskVersion in @(5,6)) { Confirm-AuthoringSdk (Join-Path $taskOutput ('LegacySdk'+$taskVersion)) (Join-Path $taskRoot ('assets/templates/physics-mutable-development-legacy-v'+($taskVersion-4))) $taskVersion ('LegacySdk'+$taskVersion) $false }
    $taskShaders=$null;if($Gpu){$taskShaders=Join-Path $taskOutput 'shaders';$null=Invoke-MDev 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    $taskProductsBefore=@(Get-MDevProducts); Write-MDevJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel=$taskProfile+'-'+$taskRuntime; $taskRun=Join-Path $taskOutput $taskLabel
        $taskCommand=Run-MDev ('authoring-'+$taskLabel) $taskPrograms[$taskLabel] @('--authoring-verify','--output',$taskRun)
        $taskReport=Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        $taskResume=Join-Path $taskOutput ($taskLabel+'-resume')
        $taskCommand=Run-MDev ('resume-'+$taskLabel) $taskPrograms[$taskLabel] @('--authoring-resume',(Join-Path $taskRun 'pending.devhost'),'--output',$taskResume)
        $taskResumeReport=Read-MDevReport ($taskLabel+'-resume') $taskResume $taskRuntime $taskCommand
        if($taskReport.processId -eq $taskResumeReport.processId){throw 'Authoring resume uses the producer PID.'}
        foreach($taskFile in @('states.tsv','events.tsv','final.devhost')){Compare-MDev ($taskLabel+'-resume-'+$taskFile) (Join-Path $taskRun $taskFile) (Join-Path $taskResume $taskFile)}
        $taskResumes.Add([ordered]@{name=$taskLabel;mainPid=$taskReport.processId;resumePid=$taskResumeReport.processId;ticks=128})
        if($taskLabel -cne 'Sample-CoreCLR'){foreach($taskFile in @('payload.tsv','states.tsv','events.tsv','pending.devhost','final.devhost')){Compare-MDev ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Sample-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}}
    }}
    foreach($taskProfile in @('Sample','LegacySdk5','LegacySdk6')){
        $taskLabel=$taskProfile+'-CoreCLR'; $taskRun=Join-Path $taskOutput ('Old-'+$taskLabel)
        $taskCommand=Run-MDev ('old-'+$taskLabel) $taskPrograms[$taskLabel] @('--development-verify','--output',$taskRun)
        $taskReport=Read-MDevReport ('Old-'+$taskLabel) $taskRun 'CoreCLR' $taskCommand
        $taskGolden=Join-Path $taskRoot $(if($taskProfile -ceq 'LegacySdk5'){'artifacts/physics-joints/integration-v4/LegacySdk-CoreCLR'}else{'artifacts/physics-joints/integration-v4/Sample-CoreCLR'})
        if(Test-Path -LiteralPath $taskGolden){foreach($taskFile in @('payload.tsv','states.tsv','pending.devhost','continuation.tsv','events.tsv','final.devhost')){Compare-MDev ($taskLabel+'-golden-'+$taskFile) (Join-Path $taskGolden $taskFile) (Join-Path $taskRun $taskFile)}}
    }
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){foreach($taskVersion in @(5,6)){
        $taskInput=Join-Path $taskOutput ('Old-LegacySdk'+$taskVersion+'-CoreCLR');$taskLabel=$taskProfile+'-'+$taskRuntime+'-old'+$taskVersion;$taskRun=Join-Path $taskOutput $taskLabel
        $taskCommand=Run-MDev $taskLabel $taskPrograms[$taskProfile+'-'+$taskRuntime] @('--development-resume',(Join-Path $taskInput 'pending.devhost'),'--domain',$(if($taskVersion -eq 5){'legacy'}else{'normal'}),'--output',$taskRun)
        $taskReport=Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        $taskMain=@($taskReports | Where-Object name -ceq ('Old-LegacySdk'+$taskVersion+'-CoreCLR'))[0]
        if($taskMain.processId -eq $taskReport.processId){throw 'Old profile resume uses the producer PID.'}
        Compare-MDev ($taskLabel+'-states') (Join-Path $taskInput 'continuation.tsv') (Join-Path $taskRun 'states.tsv')
        foreach($taskFile in @('events.tsv','final.devhost')){Compare-MDev ($taskLabel+'-'+$taskFile) (Join-Path $taskInput $taskFile) (Join-Path $taskRun $taskFile)}
        $taskResumes.Add([ordered]@{name=$taskLabel;mainPid=$taskMain.processId;resumePid=$taskReport.processId;ticks=128;domain=('SDK'+$taskVersion)})
    }}}
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel='Boundary-'+$taskRuntime;$taskRun=Join-Path $taskOutput $taskLabel;$taskCommand=Run-MDev $taskLabel $taskPrograms[$taskLabel] @('--output',$taskRun)
        $null=Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        if($taskRuntime -ceq 'NativeAOT'){Compare-MDev 'boundary-runtime-payload' (Join-Path $taskOutput 'Boundary-CoreCLR/payload.tsv') (Join-Path $taskRun 'payload.tsv')}
        $taskLabel='Lab-'+$taskRuntime;$taskRun=Join-Path $taskOutput $taskLabel;$taskCommand=Run-MDev $taskLabel $taskPrograms[$taskLabel] @('--authoring-only','--output',$taskRun)
        $taskReport=Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        $taskResume=Join-Path $taskOutput ($taskLabel+'-resume');$taskCommand=Run-MDev ($taskLabel+'-resume') $taskPrograms[$taskLabel] @('--resume-mutable',(Join-Path $taskRun 'authoring-resume.phylab'),'--output',$taskResume)
        $taskResumeReport=Read-MDevReport ($taskLabel+'-resume') $taskResume $taskRuntime $taskCommand
        if($taskReport.processId -eq $taskResumeReport.processId){throw 'Lab resume uses producer PID.'}
        Compare-MDev ($taskLabel+'-resume-states') (Join-Path $taskRun 'authoring-resume-expected.tsv') (Join-Path $taskResume 'states.tsv')
        Compare-MDev ($taskLabel+'-resume-final') (Join-Path $taskRun 'authoring-resume-final.phylab') (Join-Path $taskResume 'final.phylab')
        $taskResumes.Add([ordered]@{name=$taskLabel;mainPid=$taskReport.processId;resumePid=$taskResumeReport.processId;ticks=128})
        if($taskRuntime -ceq 'NativeAOT'){foreach($taskFile in @('states.tsv','authoring-resume.phylab','authoring-resume-expected.tsv','authoring-resume-final.phylab','authoring-current.phylab')){Compare-MDev ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Lab-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}}
        if($Gpu){
            $taskGpuRun=Join-Path $taskOutput ($taskLabel+'-gpu');$taskCommand=Run-MDev ($taskLabel+'-gpu') $taskPrograms[$taskLabel] @('--authoring-gpu-smoke','--shaders',(Join-Path $taskShaders 'a'),'--output',$taskGpuRun)
            $taskReport=Read-MDevReport ($taskLabel+'-gpu') $taskGpuRun $taskRuntime $taskCommand;Assert-AuthoringResources $taskReport.window.resources $taskLabel
            if($taskReport.gpuStatus -cne 'passed' -or @($taskReport.window.captureObservations).Count -lt 2){throw 'Lab GPU capture generations were not observed.'}
            foreach($taskCapture in $taskReport.window.captureObservations){Assert-AuthoringResources $taskCapture.resources ($taskLabel+' capture');$taskCaptures.Add($taskCapture)}
            if($taskRuntime -ceq 'NativeAOT'){foreach($taskFile in @('session.phylab','gpu-session.phylab','gpu-final.png')){Compare-MDev ('Lab-gpu-'+$taskFile) (Join-Path $taskOutput ('Lab-CoreCLR-gpu/'+$taskFile)) (Join-Path $taskGpuRun $taskFile)}}
        }
    }
    $taskCases=@(@{profile='Sample';runtime='CoreCLR'},@{profile='Sample';runtime='NativeAOT'},@{profile='Sdk';runtime='CoreCLR'},@{profile='Sdk';runtime='NativeAOT'},@{profile='LegacySdk5';runtime='CoreCLR'},@{profile='LegacySdk6';runtime='CoreCLR'})
    foreach($taskCase in $taskCases){
        $taskProfile=$taskCase.profile;$taskRuntime=$taskCase.runtime;$taskLabel=$taskProfile+'-'+$taskRuntime;$taskRun=Join-Path $taskOutput ('Console-'+$taskLabel)
        $taskArgs=@('--physics-development','--profile','mutable','--root',$taskRoot,'--project',$taskProjects[$taskProfile],'--program',$taskPrograms[$taskLabel],'--runtime',$taskRuntime,'--verify','--output',$taskRun)
        if($taskProfile -cin @('Sample','Sdk')){$taskArgs+=@('--game-profile','authoring','--legacy-snapshot',(Join-Path $taskOutput 'Old-LegacySdk5-CoreCLR/pending.devhost'))}
        if($Gpu){$taskArgs+=@('--shaders',(Join-Path $taskShaders 'a'))}
        $taskConsoleBefore=@(Get-MDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles);Write-MDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-before.json')) $taskConsoleBefore
        $taskCommand=Run-MDev ('Console-'+$taskLabel) $taskConsole $taskArgs;$null=Read-MDevReport ('Console-'+$taskLabel) $taskRun $taskRuntime $taskCommand
        $taskConsoleAfter=@(Get-MDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles);Write-MDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-after.json')) $taskConsoleAfter
        $taskChanges=@(Compare-MDevInventory $taskConsoleBefore $taskConsoleAfter);$taskConsoleSourceChecks.Add([ordered]@{name=$taskLabel;sources=$taskConsoleBefore.Count;changes=$taskChanges;passed=($taskChanges.Count -eq 0)})
        if($taskChanges.Count -ne 0){throw ('Console inputs changed: '+$taskLabel)}
        $taskAborted=0
        foreach($taskRunner in Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'runner-*'){
            $taskExit=Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'exit.json') -Raw | ConvertFrom-Json
            if($taskExit.status -cne 'passed' -or $taskExit.runtime -cne $taskRuntime){throw 'Runner exit failed.'}
            if($Gpu){Assert-AuthoringResources $taskExit.resources $taskRunner.Name;foreach($taskCapture in $taskExit.captures){Assert-AuthoringResources $taskCapture.resources $taskRunner.Name;$taskCaptures.Add($taskCapture);if(-not $taskCapture.accepted){$taskAborted++}}}
            if($taskRuntime -ceq 'CoreCLR'){$taskUnload=Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'module-unload.json') -Raw | ConvertFrom-Json;if(-not $taskUnload.unloaded -or @($taskUnload.registrationsAfter).Count -ne 0){throw 'Collectible game module remains registered.'}}
        }
        if($Gpu -and $taskProfile -cin @('Sample','Sdk') -and $taskAborted -lt 1){throw 'Actual isolated late-IO candidate retirement was not observed.'}
        if($taskProfile -cin @('Sample','Sdk') -and $taskLabel -cne 'Sample-CoreCLR'){
            Compare-MDev ('Console-'+$taskLabel+'-final') (Join-Path $taskOutput 'Console-Sample-CoreCLR/final.devhost') (Join-Path $taskRun 'final.devhost')
            if($Gpu){Compare-MDev ('Console-'+$taskLabel+'-image') (Join-Path $taskOutput 'Console-Sample-CoreCLR/console-game.png') (Join-Path $taskRun 'console-game.png')}
        }
    }
} catch {$taskFailure=$_.Exception.ToString()}
$taskAfter=@(Get-MDevInventory $taskSourceDirectories $taskSourceFiles);$taskSharedAfter=@(Get-MDevInventory $taskSharedDirectories);$taskProductsAfter=@(Get-MDevProducts)
$taskSourceChanges=@(Compare-MDevInventory $taskBefore $taskAfter);$taskSharedChanges=@(Compare-MDevInventory $taskSharedBefore $taskSharedAfter);$taskProductChanges=@()
if($taskProductsBefore.Count -gt 0){$taskProductChanges=@(Compare-MDevInventory $taskProductsBefore $taskProductsAfter)}
Write-MDevJson (Join-Path $taskOutput 'source-after.json') $taskAfter;Write-MDevJson (Join-Path $taskOutput 'shared-dependency-after.json') $taskSharedAfter;Write-MDevJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
if(($taskSourceChanges.Count -ne 0 -or $taskSharedChanges.Count -ne 0) -and -not $taskFailure){$taskFailure='Declared inputs changed during verification.'}
if($taskProductChanges.Count -ne 0 -and -not $taskFailure){$taskFailure='Private products or dependency graphs changed during execution.'}
[long]$taskComparedBytes=0;foreach($taskComparison in $taskComparisons){if($taskComparison.passed){$taskComparedBytes+=[long]$taskComparison.bytes}}
Write-MDevJson (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$Gpu.IsPresent;sourceCount=$taskBefore.Count;sourceChanges=$taskSourceChanges;sharedDependencySourceCount=$taskSharedBefore.Count;sharedDependencySourceChanges=$taskSharedChanges;productCount=$taskProductsBefore.Count;productChanges=$taskProductChanges;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();resumes=$taskResumes.ToArray();consoleSourceWindows=$taskConsoleSourceChecks.ToArray();byteComparisons=$taskComparisons.ToArray();comparedBytes=$taskComparedBytes;captures=$taskCaptures.ToArray();gpuScope=$(if($Gpu){'Actual GPU asset exchange/late IO abort/normal retirement verified'}else{'GPU not verified'});scope='Windows x64 Game3/SDK7/Lab14 authoring, full owned save/event and separate-PID 128-Tick resume, SDK5/6 Core compatibility and new-code old-profile continuation, staged capture metadata guards ; GPU coverage is reported separately in gpuScope, actual CoreCLR Method or NativeAOT publish-restart. Console host is CoreCLR; readback display, no direct GPU Present or long-term performance/other Target/controller/G5/full regression/clone/CI/formal saved checkpoint claim.'})
if($taskFailure){Write-Error $taskFailure;exit 1};Write-Host ('Authoring development verification passed: '+$taskOutput)
