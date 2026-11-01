#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$CliCoreClrDirectory,
    [Parameter(Mandatory)][string]$CliExecutable,
    [switch]$UpdateLocks
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Repository evidence must stay inside the workspace.' }
if (Test-Path -LiteralPath $taskOutput) { throw 'Repository verification requires a new directory.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskBenchmarks = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null; $taskPerformanceStatus = 'unmeasured'
$taskFormal = $null; $taskFixtureIndex = $null; $taskJunction = $null
$taskRawPayload = ''; $taskRawFingerprint = $null
function Write-RepositoryJson {
    param([string]$Path, $Value)
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 70) + [Environment]::NewLine, $taskUtf8)
}
function Get-RepositoryHash {
    param([string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Get-RepositoryTextHash {
    param([string]$Text)
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($Text))).ToLowerInvariant()
}
function Confirm-RepositoryCheck {
    param([string]$Name, [bool]$Passed, $Observed)
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if (-not $Passed) { throw ('Repository check failed: ' + $Name) }
}
function Invoke-RepositoryCommand {
    param([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExit=0, [string]$InputText=$null)
    Write-Host ('Running repository ' + $Name)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    $taskInfo.StandardOutputEncoding = $taskUtf8; $taskInfo.StandardErrorEncoding = $taskUtf8
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    if ($null -ne $InputText) { $taskInfo.RedirectStandardInput = $true; $taskInfo.StandardInputEncoding = $taskUtf8 }
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo
    $taskClock = [Diagnostics.Stopwatch]::StartNew()
    try {
        if (-not $taskProcess.Start()) { throw ('Could not start ' + $Name) }
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if ($null -ne $InputText) { $taskProcess.StandardInput.Write($InputText); $taskProcess.StandardInput.Close() }
        $taskProcess.WaitForExit(); $taskClock.Stop()
        $taskOut = $taskStdout.GetAwaiter().GetResult(); $taskErr = $taskStderr.GetAwaiter().GetResult(); $taskExit = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.txt')), $taskOut, $taskUtf8)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.txt')), $taskErr, $taskUtf8)
        $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExit;passed=($taskExit -eq $ExpectedExit);wallMilliseconds=$taskClock.Elapsed.TotalMilliseconds;timingClassification='host observation only'})
        if ($taskExit -ne $ExpectedExit) { throw ($Name+' returned '+$taskExit+'; see stdout/stderr.') }
        return $taskOut.TrimEnd([char[]]@([char]13,[char]10))
    }
    finally { $taskProcess.Dispose() }
}
function Invoke-RepositoryCli {
    param([string]$Mode, [string]$Name, [string[]]$Arguments, [int]$ExpectedExit=0, [string]$InputText=$null)
    $taskExecutable = $(if ($Mode -ceq 'coreclr') { $taskDotnet } else { $CliExecutable })
    [string[]]$taskPrefix = @(if ($Mode -ceq 'coreclr') { Join-Path $CliCoreClrDirectory 'Engine.Cli.dll' })
    return Invoke-RepositoryCommand ($Mode+'-'+$Name) $taskExecutable ($taskPrefix+$Arguments) $ExpectedExit $InputText
}
function Confirm-RepositorySuite {
    param([string]$Name, $Report, [int]$Count)
    Confirm-RepositoryCheck ($Name+'-status-count') ($Report.schemaVersion -eq 1 -and $Report.event -ceq 'engine.repository.test' -and
        $Report.suiteVersion -ceq 'w13-w16-repository-v1' -and $Report.status -ceq 'passed' -and
        $Report.fixtureSha256 -ceq 'c36d8d270de7902330a671917c5962f0fdead698040ed515a9797aff84fcc8d9' -and
        @($Report.checks).Count -eq $Count -and $Report.passedCases -eq $Count -and $Report.failedCases -eq 0 -and
        @($Report.checks | Where-Object {-not $_.passed}).Count -eq 0) @{status=$Report.status;checks=@($Report.checks).Count}
    Confirm-RepositoryCheck ($Name+'-raw-payload-hash') ((Get-RepositoryTextHash $Report.rawPayload) -ceq $Report.rawFingerprint) $Report.rawFingerprint
}
function Confirm-RepositoryPacket {
    param([string]$Name, [string]$Text, $Index, [Nullable[int]]$Budget=$null)
    $taskPacket = $Text | ConvertFrom-Json
    Confirm-RepositoryCheck ($Name+'-metadata') ($taskPacket.schemaVersion -eq 1 -and $taskPacket.event -ceq 'engine.repository.query' -and
        $taskPacket.status -ceq 'passed' -and $taskPacket.indexRevision -ceq $Index.indexRevision -and $taskPacket.scopeHash -ceq $Index.scopeHash -and
        $taskPacket.sourceRevision -ceq $Index.sourceRevision -and $taskPacket.worktreeStatus -ceq $Index.worktreeStatus) $taskPacket.operation
    if ($null -ne $Budget) {
        Confirm-RepositoryCheck ($Name+'-full-json-budget') ($taskUtf8.GetByteCount($Text) -le $Budget -and $taskPacket.maximumBytes -eq $Budget -and $taskPacket.maximumTokens -eq $Budget) @{bytes=$taskUtf8.GetByteCount($Text);budget=$Budget;cursor=$taskPacket.cursor}
    }
    $taskBindings = 0
    foreach ($taskHit in $taskPacket.results) {
        if ($null -eq $taskHit.location) { continue }
        $taskLocation = $taskHit.location; $taskFile = $Index.files | Where-Object path -CEQ $taskLocation.file
        if (@($taskFile).Count -ne 1 -or $taskFile.sha256 -cne $taskLocation.fileHash -or $taskLocation.start -lt 0 -or $taskLocation.length -lt 0 -or
            $taskLocation.start+$taskLocation.length -gt $taskFile.text.Length) { throw ('Invalid saved-source range in '+$Name) }
        if ($taskPacket.operation -ceq 'context' -and $taskHit.kind -cne 'diagnostic' -and $taskFile.text.Substring($taskLocation.start,$taskLocation.length) -cne $taskHit.text) { throw ('Context differs from source UTF-16 slice in '+$Name) }
        $taskBindings++
    }
    Confirm-RepositoryCheck ($Name+'-source-range-bindings') $true @{ranges=$taskBindings;units='UTF-16; one-based line/column; exclusive end'}
    return $taskPacket
}
Push-Location $taskRoot
try {
    $taskSdk = Invoke-RepositoryCommand 'sdk-version' $taskDotnet @('--version')
    Confirm-RepositoryCheck 'fixed-sdk' ($taskSdk -ceq '10.0.401') $taskSdk
    $taskFixture = Join-Path $taskRoot 'tests/repository/vectors-repository-v1.json'
    Confirm-RepositoryCheck 'frozen-semantic-fixture' ((Get-RepositoryHash $taskFixture) -ceq 'c36d8d270de7902330a671917c5962f0fdead698040ed515a9797aff84fcc8d9') (Get-RepositoryHash $taskFixture)
    # Shared libraries use the existing win-x64/AOT restore graph. Restore does not build/publish
    # the cooker; its PrepareForBuild guard still rejects PublishAot=true execution builds.
    [string[]]$taskRestore = @('restore','src/Engine.Repository.Indexer/Engine.Repository.Indexer.csproj','-r','win-x64','-p:PublishAot=true')
    $taskRestore += $(if ($UpdateLocks) { '--force-evaluate' } else { '--locked-mode' })
    $null = Invoke-RepositoryCommand 'cooker-restore' $taskDotnet $taskRestore
    $taskCookerDirectory = Join-Path $taskOutput 'cooker'
    $null = Invoke-RepositoryCommand 'cooker-build' $taskDotnet @('build','src/Engine.Repository.Indexer/Engine.Repository.Indexer.csproj','-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','--output',$taskCookerDirectory)
    $taskCooker = Join-Path $taskCookerDirectory 'Engine.Repository.Indexer.dll'
    $taskCookerSuite = Join-Path $taskOutput 'cooker-suite'
    $taskSuiteText = Invoke-RepositoryCommand 'cooker-selftest' $taskDotnet @($taskCooker,'selftest','--fixture',$taskFixture,'--output',$taskCookerSuite)
    $taskSuite = $taskSuiteText | ConvertFrom-Json; Confirm-RepositorySuite 'cooker' $taskSuite 48
    [IO.File]::WriteAllText((Join-Path $taskOutput 'cooker-selftest.json'),$taskSuiteText,$taskUtf8)
    $taskFixtureRoot = Join-Path $taskCookerSuite 'workspace'; $taskFixtureIndexDirectory = Join-Path $taskCookerSuite 'index-a'
    $taskFixtureIndex = Get-Content -LiteralPath (Join-Path $taskFixtureIndexDirectory 'index.json') -Raw | ConvertFrom-Json
    $taskQueryReports = @{}
    foreach ($taskMode in @('coreclr','nativeaot')) {
        $taskReportText = Invoke-RepositoryCli $taskMode 'fixture-test' @('repository','test','--root',$taskFixtureRoot,'--index',$taskFixtureIndexDirectory,'--fixture',$taskFixture,'--output',(Join-Path $taskOutput ('query-'+$taskMode)))
        $taskReport = $taskReportText | ConvertFrom-Json; Confirm-RepositorySuite $taskMode $taskReport 43; $taskQueryReports[$taskMode]=$taskReport
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'-query-test.json')),$taskReportText,$taskUtf8)
    }
    Confirm-RepositoryCheck 'runtime-all-query-test-bytes' ($taskQueryReports.coreclr.rawPayload -ceq $taskQueryReports.nativeaot.rawPayload -and $taskQueryReports.coreclr.rawFingerprint -ceq $taskQueryReports.nativeaot.rawFingerprint) $taskQueryReports.coreclr.rawFingerprint
    foreach ($taskFileName in @('search.json','context.json','impact.json')) {
        Confirm-RepositoryCheck ('runtime-fixture-packet-'+$taskFileName) ((Get-RepositoryHash (Join-Path $taskOutput ('query-coreclr/'+$taskFileName))) -ceq (Get-RepositoryHash (Join-Path $taskOutput ('query-nativeaot/'+$taskFileName)))) $taskFileName
    }
    # The link is in the declared Code scope. Both link and sibling target remain in this new run.
    $taskJunction = [IO.Path]::GetFullPath((Join-Path $taskFixtureRoot 'Code/reparse-control'))
    $taskJunctionTarget = [IO.Path]::GetFullPath((Join-Path $taskOutput 'junction-target'))
    if (-not $taskJunction.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or
        -not $taskJunctionTarget.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Controlled junction escaped this run.' }
    New-Item -ItemType Directory -Path $taskJunctionTarget | Out-Null
    [IO.File]::WriteAllText((Join-Path $taskJunctionTarget 'OutsideScope.cs'),'// controlled sibling target',$taskUtf8)
    try {
        New-Item -ItemType Junction -Path $taskJunction -Target $taskJunctionTarget | Out-Null
        $taskReject = Invoke-RepositoryCommand 'junction-rejected' $taskDotnet @($taskCooker,'check','--root',$taskFixtureRoot,'--index',$taskFixtureIndexDirectory) 1
        $taskRejectReport = $taskReject | ConvertFrom-Json
        Confirm-RepositoryCheck 'junction-exact-rejection' ($taskRejectReport.error -ceq 'REPOSITORY_REPARSE') $taskRejectReport.error
    }
    finally {
        if (Test-Path -LiteralPath $taskJunction) {
            $taskLink = Get-Item -LiteralPath $taskJunction -Force
            if (($taskLink.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { throw 'Refusing to remove a non-link junction control.' }
            Remove-Item -LiteralPath $taskJunction
        }
        $taskJunction = $null
    }
    Confirm-RepositoryCheck 'junction-target-preserved' (Test-Path -LiteralPath (Join-Path $taskJunctionTarget 'OutsideScope.cs')) $taskJunctionTarget
    $taskFormalDirectories = @((Join-Path $taskOutput 'formal-a'),(Join-Path $taskOutput 'formal-b'))
    foreach ($taskIndexNumber in 0..1) {
        $null = Invoke-RepositoryCommand ('formal-cook-'+$taskIndexNumber) $taskDotnet @($taskCooker,'build','--root',$taskRoot,'--profile','tests/repository/formal-profile-v1.json','--output',$taskFormalDirectories[$taskIndexNumber])
    }
    Confirm-RepositoryCheck 'formal-independent-cook-all-bytes' ((Get-RepositoryHash (Join-Path $taskFormalDirectories[0] 'index.json')) -ceq (Get-RepositoryHash (Join-Path $taskFormalDirectories[1] 'index.json'))) (Get-RepositoryHash (Join-Path $taskFormalDirectories[0] 'index.json'))
    $taskFormal = Get-Content -LiteralPath (Join-Path $taskFormalDirectories[0] 'index.json') -Raw | ConvertFrom-Json
    Confirm-RepositoryCheck 'formal-cooker-versions' ($taskFormal.sdkVersion -ceq '10.0.401' -and $taskFormal.roslynVersion -ceq '5.9.0.0') @{sdk=$taskFormal.sdkVersion;roslyn=$taskFormal.roslynVersion}
    Confirm-RepositoryCheck 'formal-revision-provenance' ($taskFormal.sourceRevision -cmatch '^[0-9a-f]{40}$' -and $taskFormal.revisionOrigin -ceq 'observed git rev-parse HEAD; current file state compared separately' -and $taskFormal.worktreeStatus -cin @('indexed files match observed commit','indexed scope differs from commit; scopeHash/fileHashes bind worktree content')) @{sourceRevision=$taskFormal.sourceRevision;origin=$taskFormal.revisionOrigin;worktree=$taskFormal.worktreeStatus;committedFiles=@($taskFormal.committedFileHashes).Count}
    foreach ($taskFile in $taskFormal.files) {
        $taskActualPath = Join-Path $taskRoot $taskFile.path
        if ((Get-RepositoryHash $taskActualPath) -cne $taskFile.sha256 -or ([IO.FileInfo]::new($taskActualPath)).Length -ne $taskFile.byteLength -or
            $taskUtf8.GetString([IO.File]::ReadAllBytes($taskActualPath)) -cne $taskFile.text) { throw ('Formal saved source binding failed: '+$taskFile.path) }
    }
    Confirm-RepositoryCheck 'formal-entire-snapshot-bytes' $true @{files=@($taskFormal.files).Count;scopeHash=$taskFormal.scopeHash;excluded='plans/README/AGENTS and declared excluded build/cache paths'}
    $taskStep = @($taskFormal.symbols | Where-Object {$_.projectId -ceq 'course' -and $_.qualifiedName -ceq 'Engine.Course.CourseSession.Step'})
    Confirm-RepositoryCheck 'formal-real-step-symbol' ($taskStep.Count -eq 1) @($taskStep.id)
    $taskStepId = $taskStep[0].id; $taskDomain = 'course-rule:kinematic-course-v1'
    $taskQueries = @(
        @{name='search';tool='repository_search';cli=@('code','search','--query','CourseSession');arguments=@{query='CourseSession'}},
        @{name='symbols';tool='repository_symbols';cli=@('code','symbols','--query','CourseSession.Step');arguments=@{query='CourseSession.Step'}},
        @{name='definition';tool='repository_definition';cli=@('code','definition','--symbol',$taskStepId);arguments=@{symbol=$taskStepId}},
        @{name='references';tool='repository_references';cli=@('code','references','--symbol',$taskStepId);arguments=@{symbol=$taskStepId}},
        @{name='hierarchy';tool='repository_hierarchy';cli=@('code','hierarchy','--symbol',$taskStepId);arguments=@{symbol=$taskStepId}},
        @{name='calls';tool='repository_calls';cli=@('code','calls','--symbol',$taskStepId);arguments=@{symbol=$taskStepId}},
        @{name='impact';tool='repository_impact';cli=@('project','impact','--id',$taskDomain);arguments=@{id=$taskDomain}},
        @{name='context';tool='repository_context';cli=@('context','build','--id',$taskDomain,'--maxBytes','65536','--maxTokens','65536');arguments=@{id=$taskDomain;maxBytes=65536;maxTokens=65536}}
    )
    $taskPackets = @{}
    foreach ($taskMode in @('coreclr','nativeaot')) {
        foreach ($taskQuery in $taskQueries) {
            $taskText = Invoke-RepositoryCli $taskMode ('formal-'+$taskQuery.name) ($taskQuery.cli+@('--root',$taskRoot,'--index',$taskFormalDirectories[0]))
            $taskBudget = $(if ($taskQuery.name -ceq 'context') { 65536 } else { $null })
            $null = Confirm-RepositoryPacket ($taskMode+'-'+$taskQuery.name) $taskText $taskFormal $taskBudget
            $taskPackets[$taskMode+'-'+$taskQuery.name] = $taskText
            [IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'-formal-'+$taskQuery.name+'.json')),$taskText,$taskUtf8)
        }
        $taskRequests = [Collections.Generic.List[string]]::new()
        $taskRequests.Add((@{jsonrpc='2.0';id=1;method='initialize';params=@{protocolVersion='2025-06-18';capabilities=@{};clientInfo=@{name='engine-acceptance';version='1'}}} | ConvertTo-Json -Depth 20 -Compress))
        $taskRequests.Add((@{jsonrpc='2.0';method='notifications/initialized'} | ConvertTo-Json -Compress))
        $taskRequests.Add((@{jsonrpc='2.0';id=2;method='tools/list'} | ConvertTo-Json -Compress))
        for ($taskIndexNumber=0; $taskIndexNumber -lt $taskQueries.Count; $taskIndexNumber++) {
            $taskQuery = $taskQueries[$taskIndexNumber]
            $taskRequests.Add((@{jsonrpc='2.0';id=($taskIndexNumber+3);method='tools/call';params=@{name=$taskQuery.tool;arguments=$taskQuery.arguments}} | ConvertTo-Json -Depth 20 -Compress))
        }
        $taskRequests.Add((@{jsonrpc='2.0';id=11;method='tools/call';params=@{name='shell';arguments=@{}}} | ConvertTo-Json -Depth 20 -Compress))
        $taskRequests.Add((@{jsonrpc='2.0';id=12;method='tools/list';params=@{cursor='unsupported'}} | ConvertTo-Json -Depth 20 -Compress))
        $taskInput = ($taskRequests -join "`n")+"`n"
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'-mcp.requests.jsonl')),$taskInput,$taskUtf8)
        $taskMcpText = Invoke-RepositoryCli $taskMode 'mcp-transcript' @('mcp','--root',$taskRoot,'--index',$taskFormalDirectories[0]) 0 $taskInput
        $taskResponses = @($taskMcpText -split '\r?\n' | ForEach-Object { $_ | ConvertFrom-Json })
        Confirm-RepositoryCheck ($taskMode+'-mcp-lifecycle-eight-tools') ($taskResponses.Count -eq 12 -and $taskResponses[0].result.protocolVersion -ceq '2025-06-18' -and @($taskResponses[1].result.tools).Count -eq 8 -and @($taskResponses[1].result.tools.name | Where-Object {$_ -notin $taskQueries.tool}).Count -eq 0) @{responses=$taskResponses.Count;tools=@($taskResponses[1].result.tools.name)}
        for ($taskIndexNumber=0; $taskIndexNumber -lt $taskQueries.Count; $taskIndexNumber++) {
            $taskQuery = $taskQueries[$taskIndexNumber]; $taskResponse = $taskResponses[$taskIndexNumber+2]
            Confirm-RepositoryCheck ($taskMode+'-mcp-exact-api-'+$taskQuery.name) ($taskResponse.id -eq $taskIndexNumber+3 -and -not $taskResponse.result.isError -and @($taskResponse.result.content).Count -eq 1 -and $taskResponse.result.content[0].text -ceq $taskPackets[$taskMode+'-'+$taskQuery.name]) (Get-RepositoryTextHash $taskResponse.result.content[0].text)
        }
        Confirm-RepositoryCheck ($taskMode+'-mcp-prohibited-mutations-and-list-cursor') ($taskResponses[10].error.code -eq -32602 -and $taskResponses[11].error.message -ceq 'MCP_ARGUMENTS') 'shell and unsupported tools/list cursor rejected'
        $taskBadInput = (@{jsonrpc='2.0';id=1;method='tools/list'} | ConvertTo-Json -Compress)+"`n"+(@{jsonrpc='2.0';id=2;method='initialize';params=@{protocolVersion='unsupported';capabilities=@{};clientInfo=@{name='negative';version='1'}}} | ConvertTo-Json -Depth 20 -Compress)+"`n"
        $taskBadResponses = @( (Invoke-RepositoryCli $taskMode 'mcp-invalid-lifecycle' @('mcp','--root',$taskRoot,'--index',$taskFormalDirectories[0]) 0 $taskBadInput) -split '\r?\n' | ForEach-Object { $_ | ConvertFrom-Json })
        Confirm-RepositoryCheck ($taskMode+'-mcp-uninitialized-and-protocol-rejected') ($taskBadResponses.Count -eq 2 -and @($taskBadResponses | Where-Object {$_.error.message -cne 'MCP_INITIALIZATION'}).Count -eq 0) 'two initialization errors'
    }
    foreach ($taskQuery in $taskQueries) {
        Confirm-RepositoryCheck ('runtime-entire-formal-packet-'+$taskQuery.name) ($taskPackets['coreclr-'+$taskQuery.name] -ceq $taskPackets['nativeaot-'+$taskQuery.name]) (Get-RepositoryTextHash $taskPackets['coreclr-'+$taskQuery.name])
    }
    [IO.File]::WriteAllText((Join-Path $taskOutput 'diagnosis-context.json'),$taskPackets['coreclr-context'],$taskUtf8)
    [IO.File]::WriteAllText((Join-Path $taskOutput 'diagnosis-search.json'),$taskPackets['coreclr-search'],$taskUtf8)
    $taskDiagnosis = $taskPackets['coreclr-context'] | ConvertFrom-Json
    Confirm-RepositoryCheck 'diagnosis-code-scene-test-binding' (@($taskDiagnosis.results | Where-Object {$_.kind -ceq 'code' -and $_.id -ceq $taskStepId}).Count -gt 0 -and
        @($taskDiagnosis.results | Where-Object {$_.location.file -ceq 'tests/course/course.jsonc'}).Count -gt 0 -and
        @($taskDiagnosis.results | Where-Object {$_.location.file -ceq 'tests/course/vectors-course-v1.json'}).Count -gt 0) @{root=$taskDomain;step=$taskStepId;cursor=$taskDiagnosis.cursor;unresolved=@($taskDiagnosis.unresolved).Count}
    $taskSynthetic = Join-Path $taskOutput 'synthetic-100k'
    $null = Invoke-RepositoryCommand 'synthetic-source' $taskDotnet @($taskCooker,'synthetic','--output',$taskSynthetic)
    $taskSyntheticIndex = Join-Path $taskOutput 'synthetic-index'
    $null = Invoke-RepositoryCommand 'synthetic-cook' $taskDotnet @($taskCooker,'build','--root',$taskSynthetic,'--profile','profile.json','--output',$taskSyntheticIndex)
    foreach ($taskMode in @('coreclr','nativeaot')) {
        $taskMeasurementText = Invoke-RepositoryCli $taskMode 'synthetic-benchmark' @('repository','benchmark','--root',$taskSynthetic,'--index',$taskSyntheticIndex,'--query','AlphaNeedle')
        $taskMeasurement = $taskMeasurementText | ConvertFrom-Json
        Confirm-RepositoryCheck ($taskMode+'-synthetic-exact-size-and-samples') ($taskMeasurement.event -ceq 'engine.repository.benchmark' -and $taskMeasurement.status -ceq 'passed' -and
            $taskMeasurement.sourceFiles -eq 100 -and $taskMeasurement.sourceLines -eq 100000 -and $taskMeasurement.warmup -eq 5 -and $taskMeasurement.iterations -eq 40 -and @($taskMeasurement.samplesMilliseconds).Count -eq 40 -and
            $taskMeasurement.p95Milliseconds -ge 0 -and $taskMeasurement.p50Milliseconds -ge 0 -and $taskMeasurement.performanceStatus -cin @('met','not-met')) @{sourceLines=$taskMeasurement.sourceLines;p50=$taskMeasurement.p50Milliseconds;p95=$taskMeasurement.p95Milliseconds;performanceStatus=$taskMeasurement.performanceStatus}
        $taskBenchmarks.Add([ordered]@{mode=$taskMode;report=$taskMeasurement})
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'-benchmark.json')),$taskMeasurementText,$taskUtf8)
    }
    Confirm-RepositoryCheck 'runtime-synthetic-query-packet-hash' ($taskBenchmarks[0].report.packetSha256 -ceq $taskBenchmarks[1].report.packetSha256) $taskBenchmarks[0].report.packetSha256
    $taskPerformanceStatus = $(if (@($taskBenchmarks | Where-Object {$_.report.performanceStatus -cne 'met'}).Count -eq 0) { 'met' } else { 'not-met' })
    $taskRawLines = @('windows-w13-w16-v1','c36d8d270de7902330a671917c5962f0fdead698040ed515a9797aff84fcc8d9',$taskFormal.indexRevision,$taskFormal.scopeHash,$taskQueryReports.coreclr.rawFingerprint)
    foreach ($taskQuery in $taskQueries) { $taskRawLines += $taskQuery.name+'|'+(Get-RepositoryTextHash $taskPackets['coreclr-'+$taskQuery.name]) }
    $taskRawLines += 'synthetic|'+$taskBenchmarks[0].report.packetSha256
    $taskRawPayload = ($taskRawLines -join "`n")+"`n"; $taskRawFingerprint = Get-RepositoryTextHash $taskRawPayload
    # Timings remain observations even when the original <=1s budget is unmet; report both outcomes.
    $taskStatus = 'passed'
}
catch { $taskFailure = $_.Exception.Message; Write-Warning $taskFailure }
finally {
    if ($null -ne $taskJunction -and (Test-Path -LiteralPath $taskJunction)) {
        $taskLink = Get-Item -LiteralPath $taskJunction -Force
        if ($taskJunction.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -and ($taskLink.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Remove-Item -LiteralPath $taskJunction }
        else { $taskFailure = 'Controlled link cleanup could not be verified.'; $taskStatus='failed' }
    }
    $taskArtifacts = @()
    foreach ($taskArtifact in Get-ChildItem -LiteralPath $taskOutput -File -Recurse | Sort-Object FullName) {
        $taskArtifacts += [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskArtifact.FullName).Replace('\','/');length=$taskArtifact.Length;sha256=(Get-RepositoryHash $taskArtifact.FullName);classification='saved verification evidence'}
    }
    $taskReport = [ordered]@{schemaVersion=1;event='engine.repository.verification';suiteVersion='windows-w13-w16-v1';status=$taskStatus;failure=$taskFailure;
        passedChecks=@($taskChecks | Where-Object passed).Count;failedChecks=@($taskChecks | Where-Object {-not $_.passed}).Count;checks=$taskChecks.ToArray();commands=$taskCommands.ToArray();
        sourceRevision=$taskFormal.sourceRevision;indexRevision=$taskFormal.indexRevision;scopeHash=$taskFormal.scopeHash;worktreeStatus=$taskFormal.worktreeStatus;coverage=$taskFormal.coverage;
        fixtureSha256='c36d8d270de7902330a671917c5962f0fdead698040ed515a9797aff84fcc8d9';semanticFixtureSymbols=14;semanticFixtureCalls=5;semanticFixtureHierarchy=2;
        rawPayload=$taskRawPayload;rawFingerprint=$taskRawFingerprint;rawClassification='Ordered canonical packet fingerprints; full packet files saved; runtime/time/path observations excluded';
        performanceStatus=$taskPerformanceStatus;performanceBudgetMilliseconds=1000;benchmarks=$taskBenchmarks.ToArray();performanceClassification='100000 generated LOC; reused API warmup5/sample40; freshness check included; host timing excluded from query packets';
        gpuStatus='unverified; repository tests are CPU-only';cookerMode='CoreCLR';restoreContext='win-x64/PublishAot=true shared lock graph; build PublishAot=false';mcpProtocolVersion='2025-06-18';tokenBudgetPolicy='UTF-8 packet bytes, metadata and cursor included; 1 byte = 1 conservative unit; actual LLM tokens unmeasured';
        artifacts=$taskArtifacts;limitations=@('Explicit compile profile; no general MSBuild project loading.','Partial semantic bindings and unsupported prefab relations remain explicit.','Dynamic dispatch/runtime causality and actual LLM workflow metrics remain unverified.','Windows x64 only; ARM64/mobile unverified.')}
    Write-RepositoryJson (Join-Path $taskOutput 'report.json') $taskReport
    Pop-Location
}
if ($taskStatus -cne 'passed') { throw ('Repository verification failed; see '+(Join-Path $taskOutput 'report.json')) }
Write-Host ('Repository verification passed; performance budget: '+$taskPerformanceStatus+'; evidence: '+$taskOutput)
