#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineHelperPath,
    [string]$OutputDirectory=('artifacts/build-speed/publication-comparison-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [ValidateRange(1,5)][int]$Repeats=3,
    [switch]$BuildDiagnostics
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
# Graph discovery and fixture copying always use the current implementation.
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$taskBaselineSource=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($BaselineHelperPath)){$BaselineHelperPath}else{Join-Path $taskRoot $BaselineHelperPath}))
if(-not(Test-Path -LiteralPath $taskBaselineSource -PathType Leaf)){throw 'BaselineHelperPath must name the previous build-product-cache helper with timing-only instrumentation.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskFixture=Join-Path $taskOutput 'workspace'
$taskBaseline=Join-Path $taskOutput 'baseline-helper.ps1'
$taskCurrent=Join-Path $taskFixture 'eng/private/build-product-cache.ps1'
$taskDriver=Join-Path $taskOutput 'case-driver.ps1'
$taskPwsh=(Get-Process -Id $PID).Path
$taskProject='src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskAssembly='Engine.GraphicsShowcase'
$taskRows=[Collections.Generic.List[object]]::new()
$taskHelpers=[Collections.Generic.List[object]]::new()
$taskInputs=@();$taskOriginalFiles=@();$taskOriginalKey=$null;$taskOriginalSourceKey=$null
$taskOriginalUnchanged=$false;$taskSourceUnchanged=$false
$taskStatus='failed';$taskFailure=$null;$taskGraph=$null;$taskSource=$null;$taskSourceTime=$null
$taskEnvironmentNames=@('DOTNET_CLI_HOME','NUGET_PACKAGES','DOTNET_NOLOGO','DOTNET_CLI_TELEMETRY_OPTOUT')
$taskSavedEnvironment=@{}
foreach($taskName in $taskEnvironmentNames){$taskSavedEnvironment[$taskName]=[Environment]::GetEnvironmentVariable($taskName,'Process')}

function Get-PublicationMetric($Result,[string]$Name){
    $taskProperty=$Result.PSObject.Properties[$Name]
    if($taskProperty){return $taskProperty.Value}
    return $null
}
function Invoke-PublicationCase([string]$Name,[string]$Side,[string]$Phase,[int]$Iteration,[string]$SourceKey){
    # Each case gets a fresh process, including any lazy Add-Type compilation.
    # Neither side changes the fixture's helper bytes in the shared input key.
    $taskSelectedHelper=if($Side -ceq 'before'){$taskBaseline}else{$taskCurrent}
    $taskCache=Join-Path $taskFixture ('.cache/comparison-'+$Side)
    $taskEvidence=Join-Path $taskOutput ('cases/'+$Name)
    $null=New-Item -ItemType Directory -Path $taskEvidence -Force
    $taskResultPath=Join-Path $taskEvidence 'result.json'
    $taskChildInfo=[Diagnostics.ProcessStartInfo]::new($taskPwsh)
    $taskChildInfo.WorkingDirectory=$taskFixture;$taskChildInfo.UseShellExecute=$false;$taskChildInfo.CreateNoWindow=$true
    $taskChildInfo.RedirectStandardOutput=$true;$taskChildInfo.RedirectStandardError=$true
    # Inherit the parent's environment, identically for before and after.
    foreach($taskArgument in @('-NoProfile','-File',$taskDriver,'-HelperPath',$taskSelectedHelper,'-Root',$taskFixture,'-Project',$taskProject,'-CacheDirectory',$taskCache,'-EvidenceDirectory',$taskEvidence,'-ResultPath',$taskResultPath,'-Assembly',$taskAssembly)){
        $taskChildInfo.ArgumentList.Add($taskArgument)
    }
    if($BuildDiagnostics){$taskChildInfo.ArgumentList.Add('-BuildDiagnostics')}
    $taskChildWatch=[Diagnostics.Stopwatch]::StartNew()
    $taskChild=[Diagnostics.Process]::Start($taskChildInfo)
    try{
        $taskChildOut=$taskChild.StandardOutput.ReadToEndAsync();$taskChildError=$taskChild.StandardError.ReadToEndAsync()
        $taskChild.WaitForExit();$taskChildStdout=$taskChildOut.GetAwaiter().GetResult();$taskChildStderr=$taskChildError.GetAwaiter().GetResult()
        $taskChildExitCode=$taskChild.ExitCode;$taskChildWatch.Stop()
    }finally{$taskChild.Dispose()}
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'child.stdout.log'),$taskChildStdout,[Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'child.stderr.log'),$taskChildStderr,[Text.UTF8Encoding]::new($false))
    if($taskChildExitCode -ne 0){throw ('Publication case '+$Name+' failed (child exit '+$taskChildExitCode+'); see '+$taskEvidence+'.')}
    if(-not(Test-Path -LiteralPath $taskResultPath -PathType Leaf)){throw ('Publication case did not save a result: '+$Name)}
    $taskResult=Get-Content -LiteralPath $taskResultPath -Raw -Encoding utf8 | ConvertFrom-Json
    $taskTiming=[ordered]@{}
    foreach($taskMetric in @('TotalMs','RestoreMs','InputMs','StateMs','BuildMs','PublicationMs','PublicationSourceMs','ProductScanMs','MoveCheckMs','ProjectStateMs','ReceiptMs')){
        $taskTiming[$taskMetric]=Get-PublicationMetric $taskResult $taskMetric
    }
    $taskTiming['ChildProcessMs']=$taskChildWatch.Elapsed.TotalMilliseconds
    $taskRow=[ordered]@{
        name=$Name;side=$Side;phase=$Phase;iteration=$Iteration;order=($taskRows.Count+1)
        sourceKey=$SourceKey;inputKey=$taskResult.InputKey;cacheDirectory=$taskCache;products=$taskResult.Products
        cacheHit=$taskResult.CacheHit;reuseSupported=(Get-PublicationMetric $taskResult 'ReuseSupported')
        invalidatedProjects=@(Get-PublicationMetric $taskResult 'InvalidatedProjects');timing=$taskTiming
        totalMs=$taskTiming.TotalMs;restoreMs=$taskTiming.RestoreMs;inputMs=$taskTiming.InputMs;stateMs=$taskTiming.StateMs
        buildMs=$taskTiming.BuildMs;publicationMs=$taskTiming.PublicationMs;publicationSourceMs=$taskTiming.PublicationSourceMs
        productScanMs=$taskTiming.ProductScanMs;moveCheckMs=$taskTiming.MoveCheckMs;projectStateMs=$taskTiming.ProjectStateMs;receiptMs=$taskTiming.ReceiptMs
        childProcessMs=$taskTiming.ChildProcessMs;childExitCode=$taskChildExitCode;childResultPath=$taskResultPath
        evidenceDirectory=$taskEvidence;validationExitCode=$null;validationOutputSha256=$null;validationStatus='failed'
    }
    $taskRows.Add($taskRow)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
    $taskInfo.WorkingDirectory=$taskFixture;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.ArgumentList.Add((Join-Path $taskResult.Products ($taskAssembly+'.dll')));$taskInfo.ArgumentList.Add('--help')
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{
        $taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit();$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskError.GetAwaiter().GetResult()
        $taskRow.validationExitCode=$taskProcess.ExitCode
    }finally{$taskProcess.Dispose()}
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'validation.stdout.log'),$taskStdout,[Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'validation.stderr.log'),$taskStderr,[Text.UTF8Encoding]::new($false))
    $taskRow.validationOutputSha256=Get-EngineBuildHash @($taskStdout,$taskStderr)
    # The real Showcase host rejects --help with exit 2 before creating a renderer.
    if($taskRow.validationExitCode -ne 2){throw 'Showcase argument validation changed.'}
    if(($Phase -ceq 'warm') -ne [bool]$taskResult.CacheHit){throw ('Unexpected product-cache outcome for '+$Name+'.')}
    if($taskRow.reuseSupported -ne $true){throw 'Comparison fixture fell back to an unsupported full build.'}
    $taskRow.validationStatus='passed'
}
function Invoke-PublicationPair([string]$Phase,[int]$Iteration,[bool]$BeforeFirst){
    $taskSourceKey=Get-EngineBuildFileKey $taskFixtureInputs 'same-comparison-source'
    foreach($taskSide in $(if($BeforeFirst){@('before','after')}else{@('after','before')})){
        $taskCaseName=$taskSide+'-'+$Phase+$(if($Iteration){'-'+$Iteration}else{''})
        Invoke-PublicationCase $taskCaseName $taskSide $Phase $Iteration $taskSourceKey
        if((Get-EngineBuildFileKey $taskFixtureInputs 'same-comparison-source') -cne $taskSourceKey){throw 'Fixture source changed during a comparison pair.'}
    }
    $taskPair=@($taskRows | Where-Object {$_.phase -ceq $Phase -and $_.iteration -eq $Iteration})
    if($taskPair.Count -ne 2 -or $taskPair[0].inputKey -cne $taskPair[1].inputKey){throw 'Before/after helpers did not use the same input key.'}
}

try{
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $taskGraph=Get-EngineCliInputGraph $taskRoot (Join-Path $taskRoot $taskProject) $taskDotnet
    $taskInputs=@($taskGraph.Projects.Files | Sort-Object -Unique -CaseSensitive)
    $taskControls=@('global.json','Directory.Build.props','Directory.Build.targets','Directory.Packages.props','NuGet.Config','nuget.config','.editorconfig')
    $taskControlFiles=@($taskControls | ForEach-Object {Join-Path $taskRoot $_} | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf} | Sort-Object -Unique)
    $taskHelperFiles=@('cli-build-cache.ps1','build-product-cache.ps1','native-build-environment.ps1' | ForEach-Object {Join-Path $PSScriptRoot ('private/'+$_)})
    $taskOriginalFiles=@(@($taskInputs)+@($taskControlFiles)+@($taskHelperFiles)+@($taskBaselineSource,$PSCommandPath) | Sort-Object -Unique -CaseSensitive)
    $taskOriginalKey=Get-EngineBuildFileKey $taskOriginalFiles 'original-comparison-inputs'
    $taskOriginalSourceKey=Get-EngineBuildFileKey $taskInputs 'original-comparison-source'
    $null=New-Item -ItemType Directory -Path $taskFixture
    foreach($taskFile in @(@($taskInputs)+@($taskControlFiles)+@($taskHelperFiles) | Sort-Object -Unique)){
        $taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskFile)
        if([IO.Path]::IsPathRooted($taskRelative) -or $taskRelative -match '^\.\.([\\/]|$)'){throw 'Fixture input escaped repository.'}
        $taskDestination=Join-Path $taskFixture $taskRelative
        $null=New-Item -ItemType Directory -Path (Split-Path $taskDestination -Parent) -Force
        [IO.File]::Copy($taskFile,$taskDestination,$false)
        [IO.File]::SetLastWriteTimeUtc($taskDestination,[IO.File]::GetLastWriteTimeUtc($taskFile))
        if((Get-FileHash -LiteralPath $taskFile).Hash -cne (Get-FileHash -LiteralPath $taskDestination).Hash){throw 'Fixture input copy changed.'}
    }
    [IO.File]::Copy($taskBaselineSource,$taskBaseline,$false)
    $taskDriverText=@'
#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HelperPath,
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$CacheDirectory,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][string]$ResultPath,
    [Parameter(Mandatory)][string]$Assembly,
    [switch]$BuildDiagnostics
)
$ErrorActionPreference='Stop'
try{
    . $HelperPath
    $taskCommand=Get-Command Get-EngineCliProduct -CommandType Function
    if(-not $taskCommand.Parameters.ContainsKey('CacheDirectory') -or -not $taskCommand.Parameters.ContainsKey('EvidenceDirectory')){throw 'Comparison requires the previous publication helper, not the legacy full-on-miss cache.'}
    $taskProductArguments=@{Root=$Root;Project=$Project;Identity='publication-showcase';Assembly=$Assembly;Runtime='CoreCLR';CacheDirectory=$CacheDirectory}
    if($BuildDiagnostics){$taskProductArguments.EvidenceDirectory=$EvidenceDirectory}
    $taskResult=Get-EngineCliProduct @taskProductArguments
    [IO.File]::WriteAllText($ResultPath,($taskResult | ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))
}catch{
    [Console]::Error.WriteLine($_.Exception.ToString())
    exit 1
}
'@
    [IO.File]::WriteAllText($taskDriver,$taskDriverText,[Text.UTF8Encoding]::new($false))
    foreach($taskHelperFile in $taskHelperFiles){
        $taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskHelperFile)
        $taskHelpers.Add([ordered]@{role='current';source=$taskHelperFile;snapshot=(Join-Path $taskFixture $taskRelative);sha256=(Get-FileHash -LiteralPath $taskHelperFile).Hash.ToLowerInvariant()})
    }
    $taskHelpers.Add([ordered]@{role='before';source=$taskBaselineSource;snapshot=$taskBaseline;sha256=(Get-FileHash -LiteralPath $taskBaseline).Hash.ToLowerInvariant()})
    $taskHelpers.Add([ordered]@{role='harness';source=$PSCommandPath;snapshot=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash.ToLowerInvariant()})
    $taskHelpers.Add([ordered]@{role='case-driver';source=$PSCommandPath;snapshot=$taskDriver;sha256=(Get-FileHash -LiteralPath $taskDriver).Hash.ToLowerInvariant()})
    $null=New-Item -ItemType Junction -Path (Join-Path $taskFixture '.tools') -Target (Join-Path $taskRoot '.tools')
    $taskFixtureInputs=@(@($taskInputs)+@($taskControlFiles)+@($taskHelperFiles) | Sort-Object -Unique | ForEach-Object {Join-Path $taskFixture ([IO.Path]::GetRelativePath($taskRoot,$_))})
    $taskSource=Join-Path $taskFixture 'src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs'
    $taskSourceOwners=@($taskGraph.Projects | Where-Object {$taskSource.Replace($taskFixture,$taskRoot) -cin $_.Files})
    if($taskSourceOwners.Count -ne 1 -or $taskSourceOwners[0].Path -cne (Join-Path $taskRoot $taskProject)){throw 'Measurement edit must belong only to the Showcase host.'}
    $taskSourceBytes=[IO.File]::ReadAllBytes($taskSource);$taskSourceTime=[IO.File]::GetLastWriteTimeUtc($taskSource)
    Invoke-PublicationPair 'cold' 0 $true
    Invoke-PublicationPair 'warm' 0 $false
    for($taskIteration=1;$taskIteration -le $Repeats;$taskIteration++){
        # Append to the original bytes, avoiding encoding changes. Only the copied
        # host source changes; preserve its timestamp to exercise content checks.
        $taskComment=[Text.Encoding]::UTF8.GetBytes("`n// Publication comparison host edit "+$taskIteration+"`n")
        $taskEdited=[byte[]]::new($taskSourceBytes.Length+$taskComment.Length)
        [Array]::Copy($taskSourceBytes,$taskEdited,$taskSourceBytes.Length);[Array]::Copy($taskComment,0,$taskEdited,$taskSourceBytes.Length,$taskComment.Length)
        [IO.File]::WriteAllBytes($taskSource,$taskEdited);[IO.File]::SetLastWriteTimeUtc($taskSource,$taskSourceTime)
        if([IO.File]::GetLastWriteTimeUtc($taskSource) -ne $taskSourceTime){throw 'Host edit timestamp was not preserved.'}
        Invoke-PublicationPair 'edit' $taskIteration ([bool]($taskIteration % 2))
    }
    if((Get-EngineBuildFileKey $taskOriginalFiles 'original-comparison-inputs') -cne $taskOriginalKey){throw 'Original source or helper changed during comparison.'}
    if(@($taskRows.validationOutputSha256 | Sort-Object -Unique).Count -ne 1){throw 'CLI argument validation output changed.'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    try{
        if($taskOriginalKey){$taskOriginalUnchanged=(Get-EngineBuildFileKey $taskOriginalFiles 'original-comparison-inputs') -ceq $taskOriginalKey}
        if($taskOriginalSourceKey){$taskSourceUnchanged=(Get-EngineBuildFileKey $taskInputs 'original-comparison-source') -ceq $taskOriginalSourceKey}
    }catch{$taskStatus='failed';if(-not $taskFailure){$taskFailure=$_.Exception.Message}}
    if($taskOriginalKey -and -not $taskOriginalUnchanged){$taskStatus='failed';if(-not $taskFailure){$taskFailure='Original source or helper changed during comparison.'}}
    foreach($taskName in $taskEnvironmentNames){[Environment]::SetEnvironmentVariable($taskName,$taskSavedEnvironment[$taskName],'Process')}
    [ordered]@{
        status=$taskStatus;failure=$taskFailure;baselineHelperPath=$taskBaselineSource;baselineSnapshot=$taskBaseline
        baselineLabel='Previous ad78a publication implementation with caller-supplied timing-only instrumentation'
        currentSnapshot=$taskCurrent;caseDriver=$taskDriver;childExecutable=$taskPwsh;freshProcessPerCase=$true
        repeats=$Repeats;fixture=$taskFixture;project=$taskProject;runtime='CoreCLR';buildDiagnostics=[bool]$BuildDiagnostics
        originalInputKey=$taskOriginalKey;originalInputsUnchanged=$taskOriginalUnchanged
        originalSourceKey=$taskOriginalSourceKey;originalSourceUnchanged=$taskSourceUnchanged;originalSourceFiles=$taskInputs
        projects=@($taskGraph.Projects | ForEach-Object {$_.Name});helpers=@($taskHelpers.ToArray())
        preservedTimestampUtc=$taskSourceTime;cases=@($taskRows.ToArray())
        scope='One copied real Rendering/Vulkan/Showcase source closure, separate before/after caches, and preserved-time host-only comment edits. BuildDiagnostics defaults off, omitting the Get-EngineCliProduct EvidenceDirectory and MSBuild performance summary/binlog options; enabling it applies identical diagnostics to both sides. Case stdout/stderr/result/validation logs are always retained. Every case runs in a fresh pwsh -NoProfile child inheriting the same parent environment; TotalMs includes any first Add-Type inside Get-EngineCliProduct, while ChildProcessMs also includes process startup, helper loading, and result serialization. Cold before/after, warm after/before, edits alternating. Before is the previous publication implementation, not the legacy full-on-miss cache. Argument rejection exit2 is checked separately before GPU construction. No GPU/frame timing or download-cold comparison.'
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
