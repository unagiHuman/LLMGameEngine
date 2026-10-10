#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$Publish,
    [string]$PackagesRoot,
    [string]$OutputDirectory = ('artifacts/build-speed/native-environment-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must remain inside the workspace.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'Use an empty evidence directory.' }
$null = New-Item -ItemType Directory -Path $taskOutput -Force
if (-not $PackagesRoot) { $PackagesRoot = $(if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $taskRoot '.cache/nuget/packages' }) }
$taskPackages = [IO.Path]::GetFullPath($PackagesRoot)
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
. (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
$taskBefore = @{}
foreach ($taskName in @('PATH', 'LIB', 'IlcUseEnvironmentalTools', 'ENGINE_NATIVE_BUILD_ENVIRONMENT_V1')) { $taskBefore[$taskName] = [Environment]::GetEnvironmentVariable($taskName, 'Process') }
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCommands = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'
$taskFailure = $null
function Confirm-NativeEnvironment([string]$Name, [bool]$Passed, [object]$Observed = $null) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed; observed = $Observed })
    if (-not $Passed) { throw ('Native environment verification failed: ' + $Name) }
}
function Record-NativeEnvironmentCommand([string]$Name, [object]$Result) {
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $Result.StandardOutput)
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $Result.StandardError)
    $taskCommands.Add([ordered]@{
        name = $Name; exitCode = $Result.ExitCode; wallClockMilliseconds = $Result.WallClockMilliseconds
        childWallClockMilliseconds = $(if ($Result.PSObject.Properties['ChildWallClockMilliseconds']) { $Result.ChildWallClockMilliseconds } else { $Result.WallClockMilliseconds })
    })
    if ($Result.ExitCode -ne 0) { throw ($Name + ' failed; see captured output.') }
}
try {
    $taskFirst = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $taskPackages
    $taskSecond = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $taskPackages
    Confirm-NativeEnvironment 'initial-discovery-or-checked-import' ($taskFirst.Origin -in @('discovery', 'inherited-checked')) $taskFirst
    Confirm-NativeEnvironment 'same-process-checked-reuse' ($taskSecond.Origin -ceq 'process-cache') $taskSecond
    $taskChildSource = @'
param([string]$Helper,[string]$Root,[string]$Packages)
$ErrorActionPreference='Stop'
. $Helper
$taskValue=Get-EngineNativeBuildEnvironment -Root $Root -PackagesRoot $Packages
[ordered]@{origin=$taskValue.Origin;fingerprint=$taskValue.Fingerprint;toolsDirectory=$taskValue.ToolsDirectory;libraryPath=$taskValue.LibraryPath;environmentalTools=$env:IlcUseEnvironmentalTools;preparationMilliseconds=$taskValue.PreparationMilliseconds} | ConvertTo-Json -Compress
'@
    $taskChildPath = Join-Path $taskOutput 'environment-child.ps1'
    [IO.File]::WriteAllText($taskChildPath, $taskChildSource)
    $taskChildArguments = @('-NoProfile', '-File', $taskChildPath, '-Helper', (Join-Path $PSScriptRoot 'private/native-build-environment.ps1'), '-Root', $taskRoot, '-Packages', $taskPackages)
    $taskChild = Invoke-EngineNativeBuildCommand -Environment $taskSecond -Executable $taskPwsh -Arguments $taskChildArguments -WorkingDirectory $taskRoot
    Record-NativeEnvironmentCommand 'child-import' $taskChild
    $taskChildValue = $taskChild.StandardOutput | ConvertFrom-Json
    Confirm-NativeEnvironment 'child-rechecks-inherited-receipt' ($taskChildValue.origin -ceq 'inherited-checked' -and $taskChildValue.toolsDirectory -ceq $taskSecond.ToolsDirectory -and $taskChildValue.libraryPath -ceq $taskSecond.LibraryPath -and $taskChildValue.environmentalTools -ceq 'true') $taskChildValue
    Confirm-NativeEnvironment 'fingerprint-identical-cold-reuse-and-child-import' ($taskFirst.Fingerprint -cmatch '^[0-9a-f]{64}$' -and $taskFirst.Fingerprint -ceq $taskSecond.Fingerprint -and $taskFirst.Fingerprint -ceq $taskChildValue.fingerprint) $taskFirst.Fingerprint
    $taskNonzero = Invoke-EngineNativeBuildCommand -Environment $taskSecond -Executable $taskPwsh -Arguments @('-NoProfile', '-Command', 'exit 7') -WorkingDirectory $taskRoot
    Confirm-NativeEnvironment 'child-exit-code-preserved' ($taskNonzero.ExitCode -eq 7) $taskNonzero.ExitCode
    # A synthetic bad hash is private test state; real installed tools are never mutated.
    $script:taskNativeBuildEnvironments[$taskSecond.Key].Files[0].Sha256 = ('0' * 64)
    $taskRejected = $false
    try { $null = Invoke-EngineNativeBuildCommand -Environment $taskSecond -Executable $taskPwsh -Arguments @('-NoProfile', '-Command', 'exit 0') -WorkingDirectory $taskRoot }
    catch { $taskRejected = $_.Exception.Message.Contains('changed before the build') }
    Confirm-NativeEnvironment 'changed-tool-proof-rejected-before-child' $taskRejected
    $taskRecovered = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $taskPackages
    Confirm-NativeEnvironment 'invalidated-proof-rediscovered' ($taskRecovered.Origin -eq 'discovery') $taskRecovered
    foreach ($taskName in $taskBefore.Keys) {
        Confirm-NativeEnvironment ('parent-environment-preserved-' + $taskName) ([Environment]::GetEnvironmentVariable($taskName, 'Process') -ceq $taskBefore[$taskName])
    }
    if ($Publish) {
        $taskFixture = Join-Path $taskOutput 'fixture'
        $null = New-Item -ItemType Directory -Path $taskFixture -Force
        [IO.File]::WriteAllText((Join-Path $taskFixture 'Directory.Build.props'), '<Project />')
        [IO.File]::WriteAllText((Join-Path $taskFixture 'Directory.Build.targets'), '<Project />')
        $taskProject = Join-Path $taskFixture 'NativeBuildSmoke.csproj'
        $taskSdkVersion = [string]([xml](Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.WindowsSdkPackageVersion
        $taskSdkRoot = [Security.SecurityElement]::Escape((Join-Path $taskPackages ('microsoft.windows.sdk.cpp.x64/' + $taskSdkVersion + '/c')))
        [IO.File]::WriteAllText($taskProject, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><PublishAot>true</PublishAot><NuGetAudit>false</NuGetAudit><RestorePackagesWithLockFile>false</RestorePackagesWithLockFile></PropertyGroup><ItemGroup><AdditionalNativeLibraryDirectories Include="' + $taskSdkRoot + '/um/x64" /><AdditionalNativeLibraryDirectories Include="' + $taskSdkRoot + '/ucrt/x64" /></ItemGroup></Project>')
        [IO.File]::WriteAllText((Join-Path $taskFixture 'Program.cs'), 'using System; using System.Runtime.CompilerServices; int sum=0; for(int i=0;i<100;i++) sum+=i; Console.WriteLine("{\"status\":\"passed\",\"dynamicCodeSupported\":" + RuntimeFeature.IsDynamicCodeSupported.ToString().ToLowerInvariant() + ",\"sum\":" + sum + "}");')
        $taskArtifacts = Join-Path $taskOutput 'native-artifacts'
        $taskProducts = Join-Path $taskOutput 'products'
        $taskVariables = @{
            DOTNET_CLI_HOME = (Join-Path $taskRoot '.cache/dotnet-home'); NUGET_PACKAGES = $taskPackages
            DOTNET_NOLOGO = '1'; DOTNET_CLI_TELEMETRY_OPTOUT = '1'; DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
            IlcUseEnvironmentalTools = 'false'; ENGINE_NATIVE_BUILD_ENVIRONMENT_V1 = ''
        }
        Record-NativeEnvironmentCommand 'fixture-restore' (Invoke-EngineNativeProcess $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '--source', $taskPackages, '--artifacts-path', $taskArtifacts) $taskRoot $taskVariables)
        $taskPublishArguments = @('publish', $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', '--artifacts-path', $taskArtifacts, '-o', $taskProducts, '-clp:PerformanceSummary')
        Record-NativeEnvironmentCommand 'normal-first-publish' (Invoke-EngineNativeProcess $taskDotnet $taskPublishArguments $taskRoot $taskVariables)
        $taskExe = Join-Path $taskProducts 'NativeBuildSmoke.exe'
        $taskNormal = Invoke-EngineNativeProcess $taskExe @() $taskRoot
        Record-NativeEnvironmentCommand 'normal-smoke' $taskNormal
        Record-NativeEnvironmentCommand 'normal-unchanged-publish' (Invoke-EngineNativeProcess $taskDotnet $taskPublishArguments $taskRoot $taskVariables)
        # Package/CLI variables are already established by callers such as verify.ps1.
        # Here the fixed fixture passes NuGetPackageRoot without mutating the parent.
        $taskSharedArguments = $taskPublishArguments + @('-p:IlcUseEnvironmentalTools=true', ('-p:NuGetPackageRoot=' + $taskPackages.TrimEnd('\', '/') + '\'))
        $taskVariables.Remove('IlcUseEnvironmentalTools')
        $taskVariables.Remove('ENGINE_NATIVE_BUILD_ENVIRONMENT_V1')
        Record-NativeEnvironmentCommand 'shared-unchanged-publish' (Invoke-EngineNativeBuildCommand -Environment $taskRecovered -Executable $taskDotnet -Arguments $taskSharedArguments -WorkingDirectory $taskRoot -Variables $taskVariables)
        $taskIntermediate = [IO.Path]::GetFullPath((Join-Path $taskArtifacts 'bin/NativeBuildSmoke/release_win-x64/native/NativeBuildSmoke.exe'))
        if (-not $taskIntermediate.StartsWith($taskOutput + '\', [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $taskIntermediate -PathType Leaf)) { throw 'Expected private fixture intermediate is missing or outside the evidence directory.' }
        Remove-Item -LiteralPath $taskIntermediate
        Record-NativeEnvironmentCommand 'shared-relink-publish' (Invoke-EngineNativeBuildCommand -Environment $taskRecovered -Executable $taskDotnet -Arguments $taskSharedArguments -WorkingDirectory $taskRoot -Variables $taskVariables)
        $taskShared = Invoke-EngineNativeProcess $taskExe @() $taskRoot
        Record-NativeEnvironmentCommand 'shared-smoke' $taskShared
        $taskSmoke = $taskShared.StandardOutput | ConvertFrom-Json
        Confirm-NativeEnvironment 'normal-and-shared-native-smoke-identical' ($taskShared.StandardOutput -ceq $taskNormal.StandardOutput -and $taskSmoke.status -ceq 'passed' -and $taskSmoke.dynamicCodeSupported -eq $false -and $taskSmoke.sum -eq 4950) $taskSmoke
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    [ordered]@{
        schemaVersion = 1; status = $taskStatus; failure = $taskFailure; nativePublishRequested = [bool]$Publish
        checks = @($taskChecks.ToArray()); commands = @($taskCommands.ToArray())
        scope = 'Windows x64 process-tree tool reuse, checked inherited receipt, parent environment isolation, optional independent BCL NativeAOT smoke. Selected tool files are SHA256-checked and read-locked; library/directory checks cover metadata, not every Windows SDK byte. Initial discovery and checked-reuse preparations are separate measurements; no complete engine suite or GPU certification.'
    } | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output (Join-Path $taskOutput 'report.json')
