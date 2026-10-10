#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SdkRoot,$taskRoot))
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$OutputDirectory=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory,$taskRoot))
if(-not $IsWindows){throw 'These junction guards are verified on Windows only.'}
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh path-guard verifier output directory.'}
if(-not $OutputDirectory.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Verifier evidence must stay in the workspace.'}
if($OutputDirectory -ieq $SdkRoot -or $OutputDirectory.StartsWith($SdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Verifier fixtures must be outside the exported SDK.'}
$taskWrapper=Join-Path $SdkRoot 'build-game.ps1'
if(-not [IO.File]::Exists($taskWrapper) -or -not [IO.File]::Exists($Dotnet)){throw 'The exported SDK build wrapper and existing dotnet executable are required.'}

function Import-PathGuardFunction([string]$Path,[string]$Name){
    $taskTokens=$null;$taskErrors=$null
    $taskAst=[Management.Automation.Language.Parser]::ParseFile($Path,[ref]$taskTokens,[ref]$taskErrors)
    if($taskErrors.Count){throw ('Helper parse failed: '+$Path)}
    $taskDefinition=@($taskAst.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false) | Where-Object Name -CEQ $Name)
    if($taskDefinition.Count -ne 1){throw ('A unique pure helper definition is required: '+$Name)}
    # Install only this declaration. Exporter setup, package loading, Build and
    # publication command bodies are never evaluated.
    $taskPrefix='function '+$Name
    $taskDeclaration=$taskDefinition[0].Extent.Text
    if(-not $taskDeclaration.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected function declaration prefix.'}
    . ([scriptblock]::Create(('function script:'+$Name+$taskDeclaration.Substring($taskPrefix.Length))))
}
Import-PathGuardFunction (Join-Path $taskRoot 'eng/private/build-product-cache.ps1') 'Assert-EngineBuildDirectory'
Import-PathGuardFunction (Join-Path $taskRoot 'eng/export-binary-sdk.ps1') 'Get-SdkReferencePaths'
Assert-EngineBuildDirectory $OutputDirectory $taskRoot -SkipSubtree
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskResults=[Collections.Generic.List[object]]::new();$taskCommands=[Collections.Generic.List[object]]::new();$taskFailure=$null
$script:PathGuardJunctions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
$script:PathGuardBuildCalls=0;$script:PathGuardExportCopies=0
# A future accidental dependency on an exporter mutation must fail this fixture.
function Get-EngineCliProduct {$script:PathGuardBuildCalls++;throw 'PATH_GUARD_FORBIDS_BUILD'}
function Invoke-EngineCliBuildStage {$script:PathGuardBuildCalls++;throw 'PATH_GUARD_FORBIDS_MSBUILD'}
function Copy-SdkFile {$script:PathGuardExportCopies++;throw 'PATH_GUARD_FORBIDS_EXPORT_COPY'}
function Assert-PathGuard([bool]$Passed,[string]$Message){if(-not $Passed){throw $Message}}
function Get-PathGuardHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Assert-PathGuardPrivatePath([string]$Path,[switch]$AllowLeafJunction){
    $taskAbsolute=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Path))
    if(-not $taskAbsolute.StartsWith($OutputDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Private fixture operation escaped its output boundary.'}
    $taskAncestor=$taskAbsolute
    while($taskAncestor){
        if(([IO.File]::Exists($taskAncestor) -or [IO.Directory]::Exists($taskAncestor)) -and ([IO.File]::GetAttributes($taskAncestor) -band [IO.FileAttributes]::ReparsePoint)){
            if(-not $AllowLeafJunction -or $taskAncestor -ine $taskAbsolute){throw 'Private fixture operation has a redirected ancestor.'}
        }
        $taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)
    }
    return $taskAbsolute
}
function New-PathGuardJunction([string]$Path,[string]$Target){
    $taskPath=Assert-PathGuardPrivatePath $Path;$taskTarget=Assert-PathGuardPrivatePath $Target
    Assert-PathGuard ([IO.Directory]::Exists($taskTarget) -and -not(Test-Path -LiteralPath $taskPath)) 'A new junction and existing private target are required.'
    $null=New-Item -ItemType Junction -Path $taskPath -Target $taskTarget
    $script:PathGuardJunctions.Add($taskPath,$taskTarget)
    Assert-PathGuard (([IO.File]::GetAttributes($taskPath) -band [IO.FileAttributes]::ReparsePoint) -ne 0) 'The junction fixture was not created.'
    return $taskPath
}
function Remove-PathGuardJunction([string]$Path){
    $taskPath=Assert-PathGuardPrivatePath $Path -AllowLeafJunction
    Assert-PathGuard ($script:PathGuardJunctions.ContainsKey($taskPath)) 'Cleanup may remove only a junction created by this verifier.'
    $taskTarget=Assert-PathGuardPrivatePath $script:PathGuardJunctions[$taskPath]
    $taskLink=Get-Item -LiteralPath $taskPath -Force
    $taskRecordedTarget=[string]@($taskLink.Target)[0]
    if($taskRecordedTarget.StartsWith('\\?\',[StringComparison]::Ordinal) -or $taskRecordedTarget.StartsWith('\??\',[StringComparison]::Ordinal)){$taskRecordedTarget=$taskRecordedTarget.Substring(4)}
    Assert-PathGuard ($taskLink.LinkType -ceq 'Junction' -and @($taskLink.Target).Count -eq 1 -and [IO.Path]::GetFullPath($taskRecordedTarget) -ieq $taskTarget) 'The private junction identity changed before cleanup.'
    # Delete the checked junction itself, never recursively traverse its target.
    [IO.Directory]::Delete($taskPath,$false)
    $null=$script:PathGuardJunctions.Remove($taskPath)
    Assert-PathGuard ([IO.Directory]::Exists($taskTarget)) 'Junction cleanup removed its target.'
}
function Invoke-PathGuardCase([string]$Name,[scriptblock]$Action){
    $taskError=$null
    try{& $Action}catch{$taskError=$_.Exception.ToString()}
    $taskResults.Add([ordered]@{name=$Name;passed=($null -eq $taskError);failure=$taskError})
}
function Assert-PathGuardSourceRejection([string]$Root){
    $taskError=$null
    try{$null=@(Get-SdkReferencePaths $Root)}catch{$taskError=$_.Exception.Message}
    Assert-PathGuard ($taskError -match 'redirected source|must not be redirected') ('The source walker did not reject the redirected path: '+$taskError)
    Assert-PathGuard ($script:PathGuardBuildCalls -eq 0 -and $script:PathGuardExportCopies -eq 0) 'Source validation reached Build or export copy.'
}
function Invoke-PathGuardWrapper([string]$Name,[string]$Output,[string]$HostPath,[string]$ExpectedDiagnostic){
    # Dummy has no binarySdk binding. Even unexpected path-guard fallthrough
    # stops at binding validation, before verify, Restore or Build.
    $taskStart=[Diagnostics.ProcessStartInfo]::new('pwsh');$taskStart.WorkingDirectory=$OutputDirectory
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskArguments=@('-NoProfile','-File',$taskWrapper,'-Project',$taskDummyProject,'-Runtime','CoreCLR','-OutputDirectory',$Output,'-Dotnet',$HostPath)
    foreach($taskArgument in $taskArguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{
        $taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
        if(-not $taskProcess.WaitForExit(60000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw 'Path-guard wrapper timed out.'}
        $taskExit=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskError.GetAwaiter().GetResult()
    }finally{$taskProcess.Dispose()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskStdout)
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskStderr)
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;arguments=$taskArguments;exitCode=$taskExit;diagnostic=$taskStderr.Trim();stdout=$Name+'.stdout.log';stderr=$Name+'.stderr.log'})
    Assert-PathGuard ($taskExit -eq 1 -and $taskStderr -match $ExpectedDiagnostic) ('Wrapper rejected at the wrong boundary: '+$taskStderr)
    Assert-PathGuard (-not [IO.Directory]::Exists($Output) -and -not [IO.File]::Exists($Output)) 'Wrapper produced output before path/binding rejection.'
    Assert-PathGuard (-not [IO.File]::Exists($taskToolMarker)) 'Wrapper invoked a tool before the path/binding guard.'
}

$taskSourceFiles=@('eng/export-binary-sdk.ps1','eng/private/build-product-cache.ps1') | ForEach-Object {[ordered]@{path=$_;sha256=(Get-PathGuardHash (Join-Path $taskRoot $_))}}
$taskWrapperHash=Get-PathGuardHash $taskWrapper
try{
    $taskFixture=Assert-PathGuardPrivatePath (Join-Path $OutputDirectory 'source-root')
    foreach($taskDirectory in @('src/Engine.Fixture','src/IgnoredSample','spec','plans')){$null=[IO.Directory]::CreateDirectory((Join-Path $taskFixture $taskDirectory))}
    foreach($taskFile in @('src/Engine.Fixture/Reference.cs','src/IgnoredSample/Excluded.cs','spec/Contract.md','plans/Plan.md','AGENTS.md','global.json','Directory.Build.props','NuGet.Config')){[IO.File]::WriteAllText((Join-Path $taskFixture $taskFile),('Path guard fixture: '+$taskFile))}
    [IO.File]::WriteAllText((Join-Path $taskFixture 'spec/HiddenReference.md'),'Hidden AI reference fixture');[IO.File]::SetAttributes((Join-Path $taskFixture 'spec/HiddenReference.md'),[IO.FileAttributes]::Hidden)
    $taskForeign=Assert-PathGuardPrivatePath (Join-Path $OutputDirectory 'foreign-sources');$null=[IO.Directory]::CreateDirectory($taskForeign)
    $taskForeignSentinel=Join-Path $taskForeign 'Foreign.md';[IO.File]::WriteAllText($taskForeignSentinel,'Foreign target must remain unchanged.');$taskForeignHash=Get-PathGuardHash $taskForeignSentinel
    $taskGame=Assert-PathGuardPrivatePath (Join-Path $OutputDirectory 'game');$null=[IO.Directory]::CreateDirectory($taskGame)
    $taskDummyProject=Join-Path $taskGame 'Dummy.csproj';[IO.File]::WriteAllText($taskDummyProject,'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $taskGame 'game-sdk-manifest.json'),'{"gameName":"Dummy"}')
    $taskToolMarker=Join-Path $OutputDirectory 'tool-invocations.txt';$taskToolSpy=Join-Path $OutputDirectory 'dotnet-spy.ps1'
    [IO.File]::WriteAllText($taskToolSpy,"[IO.File]::AppendAllText((Join-Path `$PSScriptRoot 'tool-invocations.txt'),'unexpected tool invocation');exit 86")
    $taskHeldSdk=Assert-PathGuardPrivatePath (Join-Path $OutputDirectory 'held-sdk-like');$null=[IO.Directory]::CreateDirectory($taskHeldSdk)
    $taskHeldSentinel=Join-Path $taskHeldSdk 'Retained.dll';[IO.File]::WriteAllText($taskHeldSentinel,'Private output target sentinel');$taskHeldHash=Get-PathGuardHash $taskHeldSentinel
    Invoke-PathGuardCase 'normal-reference-source-root' {
        $taskPaths=@(Get-SdkReferencePaths $taskFixture)
        Assert-PathGuard ($taskPaths.Count -eq 8 -and (Join-Path $taskFixture 'spec/HiddenReference.md') -in $taskPaths -and (Join-Path $taskFixture 'src/IgnoredSample/Excluded.cs') -notin $taskPaths) 'Normal source roots or hidden/filter semantics changed.'
        Assert-PathGuard (@($taskPaths | Where-Object {-not [IO.File]::Exists($_)}).Count -eq 0) 'The normal walker emitted nonexistent fixture inputs.'
    }
    foreach($taskBase in @('src','spec','plans')){
        $taskCase='redirected-source-base-'+$taskBase
        Invoke-PathGuardCase $taskCase {
            $taskPath=Assert-PathGuardPrivatePath (Join-Path $taskFixture $taskBase);$taskHeld=Assert-PathGuardPrivatePath (Join-Path $OutputDirectory ('held-'+$taskBase))
            [IO.Directory]::Move($taskPath,$taskHeld)
            try{$taskJunction=New-PathGuardJunction $taskPath $taskForeign;try{Assert-PathGuardSourceRejection $taskFixture}finally{Remove-PathGuardJunction $taskJunction}}
            finally{[IO.Directory]::Move((Assert-PathGuardPrivatePath $taskHeld),(Assert-PathGuardPrivatePath $taskPath))}
            Assert-PathGuard ((Get-PathGuardHash $taskForeignSentinel) -ceq $taskForeignHash) 'Source base junction changed its target.'
        }
    }
    Invoke-PathGuardCase 'redirected-source-root-ancestor' {
        $taskJunction=New-PathGuardJunction (Join-Path $OutputDirectory 'source-root-alias') $taskFixture
        try{Assert-PathGuardSourceRejection $taskJunction}finally{Remove-PathGuardJunction $taskJunction}
    }
    Invoke-PathGuardCase 'redirected-nested-engine-source' {
        $taskJunction=New-PathGuardJunction (Join-Path $taskFixture 'src/Engine.Fixture/Nested') $taskForeign
        try{Assert-PathGuardSourceRejection $taskFixture}finally{Remove-PathGuardJunction $taskJunction}
    }
    Invoke-PathGuardCase 'normal-output-reaches-binding-guard' {Invoke-PathGuardWrapper 'normal-output-reaches-binding-guard' (Join-Path $OutputDirectory 'normal-products') $Dotnet 'Game is not bound to this binary SDK'}
    Invoke-PathGuardCase 'normal-output-spy-no-tool' {Invoke-PathGuardWrapper 'normal-output-spy-no-tool' (Join-Path $OutputDirectory 'normal-spy-products') $taskToolSpy 'Game is not bound to this binary SDK'}
    $taskOutputJunction=New-PathGuardJunction (Join-Path $OutputDirectory 'output-alias') $taskHeldSdk
    try{
        Invoke-PathGuardCase 'redirected-output-parent' {Invoke-PathGuardWrapper 'redirected-output-parent' (Join-Path $taskOutputJunction 'products') $Dotnet 'redirected output ancestors'}
        Invoke-PathGuardCase 'redirected-output-ancestor' {Invoke-PathGuardWrapper 'redirected-output-ancestor' (Join-Path $taskOutputJunction 'deeper/products') $Dotnet 'redirected output ancestors'}
        Invoke-PathGuardCase 'redirected-output-spy-no-tool' {Invoke-PathGuardWrapper 'redirected-output-spy-no-tool' (Join-Path $taskOutputJunction 'spy-products') $taskToolSpy 'redirected output ancestors'}
    }finally{Remove-PathGuardJunction $taskOutputJunction}
    Invoke-PathGuardCase 'junction-targets-and-fixtures-retained' {
        Assert-PathGuard ((Get-PathGuardHash $taskForeignSentinel) -ceq $taskForeignHash -and (Get-PathGuardHash $taskHeldSentinel) -ceq $taskHeldHash) 'A private junction target changed.'
        Assert-PathGuard (@([IO.Directory]::EnumerateFileSystemEntries($taskHeldSdk)).Count -eq 1 -and @([IO.Directory]::EnumerateFileSystemEntries($taskForeign)).Count -eq 1) 'Unexpected products were created through a junction.'
        Assert-PathGuard ($script:PathGuardJunctions.Count -eq 0 -and $script:PathGuardBuildCalls -eq 0 -and $script:PathGuardExportCopies -eq 0 -and -not [IO.File]::Exists($taskToolMarker)) 'A junction, Build, export copy or tool invocation remained.'
        Assert-PathGuard (@(Get-SdkReferencePaths $taskFixture).Count -eq 8) 'The restored normal source fixture changed.'
    }
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    foreach($taskRemaining in @($script:PathGuardJunctions.Keys)){try{Remove-PathGuardJunction $taskRemaining}catch{if(-not $taskFailure){$taskFailure=$_.Exception.ToString()}}}
    $taskSourcesAfter=@('eng/export-binary-sdk.ps1','eng/private/build-product-cache.ps1') | ForEach-Object {[ordered]@{path=$_;sha256=(Get-PathGuardHash (Join-Path $taskRoot $_))}}
    $taskStable=(($taskSourceFiles | ConvertTo-Json -Compress) -ceq ($taskSourcesAfter | ConvertTo-Json -Compress)) -and (Get-PathGuardHash $taskWrapper) -ceq $taskWrapperHash
    if(-not $taskStable -and -not $taskFailure){$taskFailure='Source helper or SDK wrapper changed during verification.'}
    $taskFailed=@($taskResults | Where-Object {-not $_.passed}).Count
    $taskReport=[ordered]@{schema=1;status=$(if($taskFailure -or $taskFailed){'failed'}else{'passed'});noBuild=$true;actualMsBuildCalls=0;actualGameBuildCalls=0;mockedBuildCalls=$script:PathGuardBuildCalls;exportCopyCalls=$script:PathGuardExportCopies;toolSpyInvoked=([IO.File]::Exists($taskToolMarker));sdkRoot=$SdkRoot;dotnet=$Dotnet;wrapper=$taskWrapper;wrapperSha256=$taskWrapperHash;sourceHelpers=$taskSourceFiles;sourceHelpersAfter=$taskSourcesAfter;helpersStable=$taskStable;checks=$taskResults.Count;passed=@($taskResults | Where-Object passed).Count;failed=$taskFailed;remainingJunctions=$script:PathGuardJunctions.Count;results=$taskResults.ToArray();commands=$taskCommands.ToArray();failure=$taskFailure;scope='Pure AST-imported source walker and packaged build-game preflight only. Dummy game has no binarySdk binding; controls stop before tools. Private junction endpoints stay in this evidence directory; nonrecursive junction removal preserves targets. No export, Restore, game Build, Publish or Runner.'}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'report.json'),($taskReport | ConvertTo-Json -Depth 16)+"`n")
}
if($taskFailure -or @($taskResults | Where-Object {-not $_.passed}).Count){throw ('Binary SDK path-guard verification failed. See '+(Join-Path $OutputDirectory 'report.json'))}
