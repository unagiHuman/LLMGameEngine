#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BinarySdkRoot,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$BinarySdkRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($BinarySdkRoot,$taskRoot))
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
if(-not $OutputDirectory.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Compatibility output must stay in this workspace.'}
$taskFirst=[IO.Path]::GetRelativePath($taskRoot,$OutputDirectory).Split([IO.Path]::DirectorySeparatorChar)[0]
if($taskFirst -in @('src','spec','plans','assets','eng','tests','third_party','.cache','.tools','.git')){throw 'Compatibility output cannot overlap engine inputs or compiler caches.'}
Assert-EngineBuildDirectory $OutputDirectory $taskRoot -SkipSubtree
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh compatibility output directory.'}
if(-not(Test-Path -LiteralPath $BinarySdkRoot -PathType Container) -or -not(Test-Path -LiteralPath $Dotnet -PathType Leaf)){throw 'An exported binary SDK and existing dotnet executable are required.'}
if($OutputDirectory -ieq $BinarySdkRoot -or $OutputDirectory.StartsWith($BinarySdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Compatibility output must be outside the binary SDK.'}
Assert-EngineBuildDirectory $BinarySdkRoot $BinarySdkRoot -SkipSubtree
$taskGit=(Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$taskCurrentTool=Join-Path $BinarySdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'
$taskGameplay=Join-Path $BinarySdkRoot 'lib/gravity/coreclr/Engine.Gameplay.dll'
$taskCore=Join-Path $BinarySdkRoot 'lib/gravity/coreclr/Engine.Core.dll'
foreach($taskInput in @($taskCurrentTool,$taskGameplay,$taskCore)){
    Assert-EngineBuildDirectory $taskInput $BinarySdkRoot -SkipSubtree
    if(-not(Test-Path -LiteralPath $taskInput -PathType Leaf)){throw 'A required SDK generator or engine DLL is missing.'}
}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskBaseline=Join-Path $OutputDirectory 'baseline-generator'
$null=[IO.Directory]::CreateDirectory($taskBaseline)
$taskResults=[Collections.Generic.List[object]]::new()
$taskCommands=[Collections.Generic.List[object]]::new()
$taskBaselineSources=[Collections.Generic.List[object]]::new()
$taskFailure=$null
$taskBaselineRevision=$null
$taskInputs=@()

function Get-CompatHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-CompatText([string]$Path,[string]$Text){[IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($false))}
function Invoke-CompatCommand {
    param([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$WorkingDirectory,[string]$BinaryOutputPath,[int]$TimeoutMilliseconds=180000)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable)
    $taskStart.WorkingDirectory=$WorkingDirectory;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['GIT_OPTIONAL_LOCKS']='0'
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskOutputStream=$null;$taskProcess=$null;$taskExit=$null;$taskOut='';$taskError='';$taskPid=$null
    $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{
        if($BinaryOutputPath){$taskOutputStream=[IO.File]::Open($BinaryOutputPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)}
        $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskPid=$taskProcess.Id
        $taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if($taskOutputStream){$taskStdout=$taskProcess.StandardOutput.BaseStream.CopyToAsync($taskOutputStream)}
        else{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync()}
        if(-not $taskProcess.WaitForExit($TimeoutMilliseconds)){
            $taskProcess.Kill($true);$taskProcess.WaitForExit();throw ($Name+' timed out.')
        }
        $taskExit=$taskProcess.ExitCode
        if($taskOutputStream){$taskStdout.GetAwaiter().GetResult();$taskOutputStream.Flush($true)}
        else{$taskOut=$taskStdout.GetAwaiter().GetResult()}
        $taskError=$taskStderr.GetAwaiter().GetResult()
    }finally{
        if($taskOutputStream){$taskOutputStream.Dispose()}
        if($taskProcess){$taskProcess.Dispose()};$taskWatch.Stop()
        Write-CompatText (Join-Path $OutputDirectory ($Name+'.stdout.log')) $taskOut
        Write-CompatText (Join-Path $OutputDirectory ($Name+'.stderr.log')) $taskError
        $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;workingDirectory=$WorkingDirectory;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;stdout=$Name+'.stdout.log';stderr=$Name+'.stderr.log';binaryOutput=$BinaryOutputPath})
    }
    if($taskExit -ne 0){throw ($Name+' failed with exit '+$taskExit+': '+$taskError.Trim())}
    return $taskOut
}
function Get-CompatFiles([string]$Directory){
    # Enumerate only private generated outputs or fixed source template trees.
    # Reject redirected entries before entering directories or reading files.
    $taskFound=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $taskPending=[Collections.Generic.Stack[string]]::new();$taskPending.Push($Directory)
    while($taskPending.Count){
        $taskDirectory=$taskPending.Pop()
        foreach($taskEntry in [IO.Directory]::EnumerateFileSystemEntries($taskDirectory)){
            $taskAttributes=[IO.File]::GetAttributes($taskEntry)
            if($taskAttributes -band [IO.FileAttributes]::ReparsePoint){throw 'Compatibility inputs and outputs must not contain redirected entries.'}
            if($taskAttributes -band [IO.FileAttributes]::Directory){$taskPending.Push($taskEntry);continue}
            $taskRelative=[IO.Path]::GetRelativePath($Directory,$taskEntry).Replace('\','/')
            $taskFound.Add($taskRelative,[ordered]@{path=$taskRelative;sha256=(Get-CompatHash $taskEntry);bytes=([IO.FileInfo]::new($taskEntry)).Length})
        }
    }
    return ,$taskFound
}
function Get-CompatInventoryKey($Files){
    (@($Files.Keys | Sort-Object -CaseSensitive | ForEach-Object {$_+':'+$Files[$_].bytes+':'+$Files[$_].sha256}) -join "`n")
}

try{
    $taskBaselineRevision=(Invoke-CompatCommand 'baseline-revision' $taskGit @('-c',('safe.directory='+$taskRoot.Replace('\','/')),'-C',$taskRoot,'rev-parse','4d9fe1b^{commit}') $taskRoot).Trim()
    $taskInputs=@(@($taskCurrentTool,$taskGameplay,$taskCore) | ForEach-Object {[ordered]@{path=$_;sha256=(Get-CompatHash $_);bytes=([IO.FileInfo]::new($_)).Length}})
    foreach($taskName in @('Program.cs','PhysicsWalkTemplate.cs','PhysicsWalkDevelopmentTemplate.cs','PhysicsMutableDevelopmentTemplate.cs','PhysicsMutableControllerDevelopmentTemplate.cs')){
        $taskSource=Join-Path $taskBaseline $taskName
        $null=Invoke-CompatCommand ('baseline-source-'+[IO.Path]::GetFileNameWithoutExtension($taskName)) $taskGit @('-c',('safe.directory='+$taskRoot.Replace('\','/')),'-C',$taskRoot,'show',($taskBaselineRevision+':src/Engine.Gameplay.SdkGenerator/'+$taskName)) $taskRoot -BinaryOutputPath $taskSource
        $taskBaselineSources.Add([ordered]@{path=$taskName;sha256=(Get-CompatHash $taskSource);bytes=([IO.FileInfo]::new($taskSource)).Length})
    }
    $taskProject=Join-Path $taskBaseline 'SourceSdkBaseline.csproj'
    $taskGameplayXml=[Security.SecurityElement]::Escape($taskGameplay)
    $taskCoreXml=[Security.SecurityElement]::Escape($taskCore)
    Write-CompatText $taskProject @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>14.0</LangVersion>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <Deterministic>true</Deterministic><UseAppHost>false</UseAppHost><EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup><Compile Include="*.cs" /></ItemGroup>
  <ItemGroup>
    <Reference Include="Engine.Gameplay"><HintPath>$taskGameplayXml</HintPath><Private>true</Private></Reference>
    <Reference Include="Engine.Core"><HintPath>$taskCoreXml</HintPath><Private>true</Private></Reference>
  </ItemGroup>
</Project>
"@
    Write-CompatText (Join-Path $taskBaseline 'global.json') '{"sdk":{"version":"10.0.401","rollForward":"disable","allowPrerelease":false}}'
    Write-CompatText (Join-Path $taskBaseline 'Directory.Build.props') '<Project />'
    Write-CompatText (Join-Path $taskBaseline 'Directory.Build.targets') '<Project />'
    Write-CompatText (Join-Path $taskBaseline 'NuGet.Config') '<configuration><packageSources><clear /></packageSources></configuration>'
    # The only compilation in this helper is the five-file baseline generator.
    # Neither the engine sources nor any generated game is restored/built/published.
    $null=Invoke-CompatCommand 'baseline-generator-build' $Dotnet @('build',$taskProject,'-c','Release','-v','minimal','-p:NuGetAudit=false') $taskBaseline -TimeoutMilliseconds 300000
    $taskBaselineTool=Join-Path $taskBaseline 'bin/Release/net10.0/SourceSdkBaseline.dll'
    if(-not(Test-Path -LiteralPath $taskBaselineTool -PathType Leaf)){throw 'Baseline generator build did not produce its tool.'}
    foreach($taskDirectory in @('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development')){
        $taskCaseFailure=$null;$taskComparisons=[Collections.Generic.List[object]]::new();$taskTemplateBefore=$null;$taskDescriptor=$null
        $taskOriginalFiles=$null;$taskCurrentFiles=$null
        try{
            $taskTemplate=Join-Path $taskRoot ('assets/templates/'+$taskDirectory)
            Assert-EngineBuildDirectory $taskTemplate $taskRoot -SkipSubtree
            $taskTemplateBefore=Get-CompatFiles $taskTemplate
            $taskDescriptor=Get-Content -LiteralPath (Join-Path $taskTemplate 'sdk-template.json') -Raw | ConvertFrom-Json
            $taskOriginalOutput=Join-Path $OutputDirectory ('original/'+$taskDirectory)
            $taskCurrentOutput=Join-Path $OutputDirectory ('current/'+$taskDirectory)
            $taskGameName='SourceCompatibilityGame'
            $taskCommon=@('--template',$taskTemplate,'--engineRoot',$taskRoot,'--name',$taskGameName)
            $null=Invoke-CompatCommand ($taskDirectory+'-original-generate') $Dotnet (@($taskBaselineTool)+$taskCommon+@('--output',$taskOriginalOutput)) $taskBaseline
            $null=Invoke-CompatCommand ($taskDirectory+'-current-generate') $Dotnet (@($taskCurrentTool)+$taskCommon+@('--output',$taskCurrentOutput)) $taskBaseline
            $taskOriginalFiles=Get-CompatFiles $taskOriginalOutput;$taskCurrentFiles=Get-CompatFiles $taskCurrentOutput
            $taskPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach($taskPath in $taskOriginalFiles.Keys){$null=$taskPaths.Add($taskPath)}
            foreach($taskPath in $taskCurrentFiles.Keys){$null=$taskPaths.Add($taskPath)}
            foreach($taskPath in ($taskPaths | Sort-Object -CaseSensitive)){
                $taskOriginalEntry=$null;$taskCurrentEntry=$null;$taskSameBytes=$false
                $taskHasOriginal=$taskOriginalFiles.TryGetValue($taskPath,[ref]$taskOriginalEntry)
                $taskHasCurrent=$taskCurrentFiles.TryGetValue($taskPath,[ref]$taskCurrentEntry)
                if($taskHasOriginal -and $taskHasCurrent){
                    $taskOriginalBytes=[IO.File]::ReadAllBytes((Join-Path $taskOriginalOutput $taskPath))
                    $taskCurrentBytes=[IO.File]::ReadAllBytes((Join-Path $taskCurrentOutput $taskPath))
                    # Base64 is an injective comparison of the complete byte arrays;
                    # hashes remain report metadata, not a substitute for byte equality.
                    $taskSameBytes=[Convert]::ToBase64String($taskOriginalBytes) -ceq [Convert]::ToBase64String($taskCurrentBytes)
                }
                $taskComparisons.Add([ordered]@{path=$taskPath;original=$taskOriginalEntry;current=$taskCurrentEntry;sameBytes=$taskSameBytes})
            }
            if(-not $taskOriginalFiles.ContainsKey('game-sdk-manifest.json') -or -not $taskCurrentFiles.ContainsKey('game-sdk-manifest.json')){throw 'A generated game manifest is missing.'}
            if(@($taskComparisons | Where-Object {-not $_.sameBytes}).Count){throw 'Generated source game file sets or bytes differ from 4d9fe1b.'}
            if((Get-CompatInventoryKey $taskTemplateBefore) -cne (Get-CompatInventoryKey (Get-CompatFiles $taskTemplate))){throw 'Source template inputs changed during comparison.'}
        }catch{$taskCaseFailure=$_.Exception.ToString()}
        $taskResults.Add([ordered]@{templateDirectory=$taskDirectory;templateId=$taskDescriptor.id;schemaVersion=$taskDescriptor.schemaVersion;passed=($null -eq $taskCaseFailure);originalFileCount=$(if($taskOriginalFiles){$taskOriginalFiles.Count}else{0});currentFileCount=$(if($taskCurrentFiles){$taskCurrentFiles.Count}else{0});comparedBytes=(@($taskComparisons | Where-Object sameBytes | ForEach-Object {$_.original.bytes}) | Measure-Object -Sum).Sum;templateInputs=$(if($taskTemplateBefore){@($taskTemplateBefore.Values | Sort-Object path -CaseSensitive)}else{@()});files=@($taskComparisons);failure=$taskCaseFailure})
    }
    foreach($taskInput in $taskInputs){if((Get-CompatHash $taskInput.path) -cne $taskInput.sha256){throw 'SDK generator or baseline reference DLL changed during comparison.'}}
    if($taskResults.Count -ne 8 -or @($taskResults | Where-Object {-not $_.passed}).Count){throw 'Source SDK compatibility requires all eight templates to match.'}
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    $taskReport=[ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});scope='Source SDK generated-file compatibility against 4d9fe1b; only baseline generator compiled; engine and generated games were not built';baselineRevision=$taskBaselineRevision;engineRoot=$taskRoot;binarySdkRoot=$BinarySdkRoot;dotnet=$Dotnet;expectedTemplates=8;passedTemplates=@($taskResults | Where-Object passed).Count;baselineSources=@($taskBaselineSources);sdkInputs=$taskInputs;commands=@($taskCommands);templates=@($taskResults);failure=$taskFailure}
    Write-CompatText (Join-Path $OutputDirectory 'report.json') (($taskReport | ConvertTo-Json -Depth 20)+"`n")
}
if($taskFailure){throw $taskFailure}
Write-Output ('Source SDK compatibility passed: '+$taskResults.Count+'/8 templates; report '+(Join-Path $OutputDirectory 'report.json'))
