#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$UpdateLocks)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Component evidence must stay inside the workspace.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'Component evidence requires a new directory.' }
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskProducts = [Collections.Generic.List[object]]::new()
$taskPositiveControls = [Collections.Generic.List[object]]::new()
$taskNegativeControls = [Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null
function Invoke-ComponentCommand {
    param([string]$Name,[string[]]$Arguments,[int]$ExpectedExit=0)
    Write-Host ('Running components ' + $Name)
    $taskLines=@(& $taskDotnet @Arguments 2>&1 | ForEach-Object {$_.ToString()})
    $taskExit=$LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name+'.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{name=$Name;executable=$taskDotnet;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExit;passed=($taskExit -eq $ExpectedExit)})
    if ($taskExit -ne $ExpectedExit) { throw ($Name+' failed; see its log.') }
    return ($taskLines -join [Environment]::NewLine)
}
function Copy-ComponentFixture {
    param([string]$Root,[string]$RelativeFile,[string]$Destination)
    $taskFixtureSource=[IO.Path]::GetFullPath((Join-Path $Root $RelativeFile))
    if (-not $taskFixtureSource.StartsWith($Root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {throw 'Component fixture path escapes its source directory.'}
    New-Item -ItemType Directory -Path (Split-Path $Destination -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $taskFixtureSource -Destination $Destination
    return $Destination
}
function Assert-GeneratorSuccess {
    param([object]$Generation,[string]$Definition,[string]$Directory,[string[]]$ExpectedNames)
    if ($Generation.status -cne 'passed' -or $Generation.sdkVersion -cne '10.0.403' -or $Generation.roslynVersion -cne '5.9.0.0' -or
        $Generation.definitionSha256 -cne (Get-FileHash -LiteralPath $Definition -Algorithm SHA256).Hash.ToLowerInvariant() -or
        @($Generation.diagnostics).Count -ne 0 -or @($Generation.files).Count -ne $ExpectedNames.Count -or
        @(Get-ChildItem -LiteralPath $Directory -File).Count -ne $ExpectedNames.Count -or @(Get-ChildItem -LiteralPath $Directory -Directory).Count -ne 0) {throw 'Generator metadata does not match the locked source/tool/products.'}
    foreach ($taskExpectedName in $ExpectedNames) {
        $taskGeneratedPath=Join-Path $Directory $taskExpectedName
        $taskActualProductHash=(Get-FileHash -LiteralPath $taskGeneratedPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $taskReportedProduct=@($Generation.files | Where-Object name -ceq $taskExpectedName)
        if ($taskReportedProduct.Count -ne 1 -or $taskReportedProduct[0].sha256 -cne $taskActualProductHash) {throw 'Generated product hash differs from metadata.'}
    }
}
Push-Location $taskRoot
try {
    $taskProject='src/Engine.Generators/Engine.Generators.csproj'
    $taskRestoreMode=$(if ($UpdateLocks) {'--force-evaluate'} else {'--locked-mode'})
    $null=Invoke-ComponentCommand 'restore' @('restore',$taskProject,$taskRestoreMode)
    $null=Invoke-ComponentCommand 'build' @('build',$taskProject,'-c','Release','--no-restore','-o',(Join-Path $taskOutput 'compiler'))
    $taskDll=Join-Path $taskOutput 'compiler/Engine.Generators.dll'
    $taskDefinition='src/Engine.Contracts/Components/MotionComponent.cs'
    $taskExpectedNames=@('MotionComponent.generated.cs','MotionComponent.schema.json','MotionComponent.source-map.json')
    foreach ($taskPass in @('a','b')) {
        $taskDirectory=Join-Path $taskOutput $taskPass
        $taskJson=Invoke-ComponentCommand ('generate-'+$taskPass) @($taskDll,'--generate',$taskDefinition,$taskDirectory)
        $taskGeneration=$taskJson | ConvertFrom-Json
        Assert-GeneratorSuccess $taskGeneration $taskDefinition $taskDirectory $taskExpectedNames
        foreach ($taskName in $taskExpectedNames) {
            $taskFile=Join-Path $taskDirectory $taskName
            $taskHash=(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant()
            $taskReported=@($taskGeneration.files | Where-Object name -ceq $taskName)
            if ($taskReported.Count -ne 1 -or $taskReported[0].sha256 -cne $taskHash) {throw 'Generated product hash differs from metadata.'}
            $taskProducts.Add([ordered]@{pass=$taskPass;name=$taskName;sha256=$taskHash})
        }
    }
    foreach ($taskName in $taskExpectedNames) {
        $taskLeft=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('a/'+$taskName)))
        $taskRight=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('b/'+$taskName)))
        $taskCommitted=[IO.File]::ReadAllBytes((Join-Path $taskRoot ('src/Engine.Contracts/Generated/'+$taskName)))
        if (-not [Linq.Enumerable]::SequenceEqual[byte]($taskLeft,$taskRight) -or -not [Linq.Enumerable]::SequenceEqual[byte]($taskLeft,$taskCommitted)) { throw ('Generated drift: '+$taskName) }
    }
    $null=Invoke-ComponentCommand 'check-committed' @($taskDll,'--check',$taskDefinition,'src/Engine.Contracts/Generated')
    $taskTampered=Join-Path $taskOutput 'tampered-control'
    Copy-Item -LiteralPath (Join-Path $taskOutput 'a') -Destination $taskTampered -Recurse
    [IO.File]::AppendAllText((Join-Path $taskTampered 'MotionComponent.generated.cs'),"`n// Synthetic drift control; expected rejection.`n")
    $taskJson=Invoke-ComponentCommand 'reject-generated-drift' @($taskDll,'--check',$taskDefinition,$taskTampered) 1
    $taskDrift=$taskJson | ConvertFrom-Json
    if ($taskDrift.status -cne 'failed' -or @($taskDrift.diagnostics).Count -ne 1 -or $taskDrift.diagnostics[0].code -cne 'GEN_DRIFT' -or
        $taskDrift.diagnostics[0].path -cne '/MotionComponent.generated.cs' -or @($taskDrift.files).Count -ne 0) {throw 'Synthetic drift did not produce exactly GEN_DRIFT for the changed source product.'}
    $taskFixtureRoot=Join-Path $taskRoot 'tests/components'
    $taskNegativeManifest=Copy-ComponentFixture $taskFixtureRoot 'vectors-definitions-v1.json' (Join-Path $taskOutput 'fixtures/negative/vectors-definitions-v1.json')
    $taskDefinitionFixture=Get-Content -LiteralPath $taskNegativeManifest -Raw | ConvertFrom-Json
    [string[]]$taskExpectedNegativeIds=@('unknown-attribute','duplicate-field-id','unsupported-method','non-literal','unsupported-type','noncanonical-id','default-range','keyword-property','optional-raw','optional-name','record-member-property','record-clone-property','non-generic-constraint')
    [string[]]$taskExpectedNegativeCodes=@('GEN_UNKNOWN_ATTRIBUTE','GEN_DUPLICATE_ID','GEN_UNSUPPORTED_MEMBER','GEN_NON_LITERAL','GEN_FIELD_TYPE','GEN_ID_FORMAT','GEN_RANGE','GEN_PROPERTY_NAME','GEN_FIELD_REQUIRED','GEN_FIELD_REQUIRED','GEN_PROPERTY_NAME','GEN_PROPERTY_NAME','GEN_DEFINITION_SHAPE')
    if ($taskDefinitionFixture.schemaVersion -ne 1 -or $taskDefinitionFixture.suiteVersion -cne 'w9-component-definition-v1' -or @($taskDefinitionFixture.cases).Count -ne 13 -or
        -not [Linq.Enumerable]::SequenceEqual[string]([string[]]$taskDefinitionFixture.cases.id,$taskExpectedNegativeIds) -or
        -not [Linq.Enumerable]::SequenceEqual[string]([string[]]$taskDefinitionFixture.cases.expectedCode,$taskExpectedNegativeCodes)) {throw 'Unsupported frozen generator negative fixture: expected the exact thirteen cases/codes.'}
    foreach ($taskControl in $taskDefinitionFixture.cases) {
        $taskControlSource=Copy-ComponentFixture $taskFixtureRoot $taskControl.file (Join-Path (Split-Path $taskNegativeManifest -Parent) $taskControl.file)
        $taskControlOutput=Join-Path $taskOutput ('negative/'+$taskControl.id)
        $taskJson=Invoke-ComponentCommand ('reject-'+$taskControl.id) @($taskDll,'--generate',$taskControlSource,$taskControlOutput) 1
        $taskRejected=$taskJson | ConvertFrom-Json
        if ($taskRejected.status -cne 'failed' -or @($taskRejected.files).Count -ne 0 -or @($taskRejected.diagnostics).Count -ne 1 -or
            $taskRejected.diagnostics[0].code -cne $taskControl.expectedCode -or $taskRejected.diagnostics[0].path -cne '' -or
            (Test-Path -LiteralPath $taskControlOutput)) {throw ('Unexpected frozen generator diagnostic or partial output: '+$taskControl.expectedCode)}
        $taskNegativeControls.Add([ordered]@{id=$taskControl.id;expectedCode=$taskControl.expectedCode;actualCode=$taskRejected.diagnostics[0].code;definitionSha256=(Get-FileHash -LiteralPath $taskControlSource -Algorithm SHA256).Hash.ToLowerInvariant();passed=$true})
    }
    $taskPositiveManifest=Copy-ComponentFixture $taskFixtureRoot 'vectors-positive-definitions-v1.json' (Join-Path $taskOutput 'fixtures/positive/vectors-positive-definitions-v1.json')
    $taskPositiveFixture=Get-Content -LiteralPath $taskPositiveManifest -Raw | ConvertFrom-Json
    if ($taskPositiveFixture.schemaVersion -ne 1 -or $taskPositiveFixture.suiteVersion -cne 'w9-component-positive-definition-v1' -or @($taskPositiveFixture.cases).Count -ne 1 -or
        $taskPositiveFixture.cases[0].id -cne 'reference-local-collision' -or $taskPositiveFixture.cases[0].expectedStatus -cne 'passed' -or
        $taskPositiveFixture.cases[0].expectedProducts -ne 3 -or
        -not [Linq.Enumerable]::SequenceEqual[int]([int[]]$taskPositiveFixture.cases[0].expectedReferenceTemporaryOrdinals,[int[]]@(3,5,6))) {throw 'Unsupported frozen generator positive fixture.'}
    foreach ($taskPositive in $taskPositiveFixture.cases) {
        $taskCaseRoot=Join-Path $taskOutput ('positive/'+$taskPositive.id)
        $taskPositiveDefinition=Copy-ComponentFixture $taskFixtureRoot $taskPositive.file (Join-Path $taskCaseRoot 'fixture/Definition.cs')
        $taskPositiveGenerated=Join-Path $taskCaseRoot 'generated'
        $taskJson=Invoke-ComponentCommand ('positive-generate-'+$taskPositive.id) @($taskDll,'--generate',$taskPositiveDefinition,$taskPositiveGenerated)
        $taskGenerated=$taskJson | ConvertFrom-Json
        Assert-GeneratorSuccess $taskGenerated $taskPositiveDefinition $taskPositiveGenerated $taskExpectedNames
        $taskGeneratedText=[IO.File]::ReadAllText((Join-Path $taskPositiveGenerated 'MotionComponent.generated.cs'))
        foreach ($taskOrdinal in $taskPositive.expectedReferenceTemporaryOrdinals) {
            if (-not $taskGeneratedText.Contains(('out var __componentReference'+$taskOrdinal+')'),[StringComparison]::Ordinal)) {throw 'Reference temporary names differ from the frozen collision regression.'}
        }
        # Compile only snapshots of the four BCL-only support files, the accepted fixture and
        # its fresh generated source. The original Motion definition/products are not linked.
        $taskSemanticRoot=Join-Path $taskCaseRoot 'semantic'
        foreach ($taskSupport in @('StableIds.cs','SceneContracts.cs','Components/ContractAttributes.cs','Components/ComponentCodec.cs')) {
            $null=Copy-ComponentFixture (Join-Path $taskRoot 'src/Engine.Contracts') $taskSupport (Join-Path $taskSemanticRoot ('support/'+[IO.Path]::GetFileName($taskSupport)))
        }
        $taskSemanticProject=Join-Path $taskSemanticRoot 'PositiveSemantic.csproj'
        @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>14.0</LangVersion>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <Deterministic>true</Deterministic><EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <IsAotCompatible>false</IsAotCompatible><IsTrimmable>false</IsTrimmable>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><NuGetAudit>false</NuGetAudit>
    <JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="support/StableIds.cs" /><Compile Include="support/SceneContracts.cs" />
    <Compile Include="support/ContractAttributes.cs" /><Compile Include="support/ComponentCodec.cs" />
    <Compile Include="../fixture/Definition.cs" /><Compile Include="../generated/MotionComponent.generated.cs" />
    <Compile Include="Program.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath $taskSemanticProject -Encoding utf8
        '<Project />' | Set-Content -LiteralPath (Join-Path $taskSemanticRoot 'Directory.Build.props') -Encoding utf8
        '<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content -LiteralPath (Join-Path $taskSemanticRoot 'NuGet.Config') -Encoding utf8
        @'
{
  "version": 1,
  "dependencies": {
    "net10.0": {}
  }
}
'@ | Set-Content -LiteralPath (Join-Path $taskSemanticRoot 'packages.lock.json') -Encoding utf8
        @'
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;

if (args.Length != 3) return 2;
using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(args[0]));
JsonElement frozen = manifest.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("id").GetString() == args[1]);
string input = frozen.GetProperty("inputJson").GetString()!, expected = frozen.GetProperty("expectedCanonicalJson").GetString()!;
MotionComponent value = MotionComponentSerialization.Deserialize(input);
string actual = MotionComponentSerialization.Serialize(value);
using JsonDocument fields = JsonDocument.Parse(input);
JsonElement source = fields.RootElement;
bool typedFields = value.PositionRaw == long.Parse(source.GetProperty("positionRaw").GetString()!, CultureInfo.InvariantCulture) &&
    value.VelocityRaw == long.Parse(source.GetProperty("velocityRaw").GetString()!, CultureInfo.InvariantCulture) &&
    value.RadiusRaw == long.Parse(source.GetProperty("radiusRaw").GetString()!, CultureInfo.InvariantCulture) &&
    value.Name == source.GetProperty("name").GetString() && value.Root?.ToString() == source.GetProperty("root").GetString() &&
    value.Writer is null && source.GetProperty("writer").ValueKind == JsonValueKind.Null && value.Value?.ToString() == source.GetProperty("value").GetString();
bool canonical = actual == expected;
bool roundtrip = MotionComponentSerialization.Deserialize(actual) == value;
bool registered = GeneratedComponentRegistry.TryGetMotionRegistration(MotionComponentContract.Descriptor.Id, out var registration) &&
    registration is not null && registration.Serialize(registration.Deserialize(input)) == expected && registration.Deserialize(actual) == value;
bool passed = typedFields && canonical && roundtrip && registered && RuntimeFeature.IsDynamicCodeSupported;
Directory.CreateDirectory(args[2]);
File.WriteAllBytes(Path.Combine(args[2], "input.json"), Encoding.UTF8.GetBytes(input));
File.WriteAllBytes(Path.Combine(args[2], "expected.json"), Encoding.UTF8.GetBytes(expected));
File.WriteAllBytes(Path.Combine(args[2], "actual.json"), Encoding.UTF8.GetBytes(actual));
using var stream = new MemoryStream();
using (var writer = new Utf8JsonWriter(stream))
{
    writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("event", "engine.components.positive-roundtrip");
    writer.WriteString("suiteVersion", "w9-positive-semantic-roundtrip-v1"); writer.WriteString("caseId", args[1]);
    writer.WriteString("status", passed ? "passed" : "failed"); writer.WriteString("mode", "CoreCLR");
    writer.WriteString("definitionSha256", MotionComponentContract.DefinitionSha256); writer.WriteString("runtimeVersion", Environment.Version.ToString());
    writer.WriteBoolean("typedFieldsMatch", typedFields); writer.WriteBoolean("canonicalExact", canonical);
    writer.WriteBoolean("roundtripExact", roundtrip); writer.WriteBoolean("registrationExact", registered); writer.WriteBoolean("reflectionUsed", false);
    writer.WriteString("inputSha256", Hash(input)); writer.WriteString("expectedSha256", Hash(expected)); writer.WriteString("actualSha256", Hash(actual)); writer.WriteEndObject();
}
string report = Encoding.UTF8.GetString(stream.ToArray());
File.WriteAllBytes(Path.Combine(args[2], "report.json"), stream.ToArray()); Console.WriteLine(report);
return passed ? 0 : 1;
static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
'@ | Set-Content -LiteralPath (Join-Path $taskSemanticRoot 'Program.cs') -Encoding utf8
        $taskSemanticLock=Join-Path $taskSemanticRoot 'packages.lock.json'
        $taskSemanticLockHash=(Get-FileHash -LiteralPath $taskSemanticLock -Algorithm SHA256).Hash
        $null=Invoke-ComponentCommand ('positive-restore-'+$taskPositive.id) @('restore',$taskSemanticProject,'--locked-mode','--configfile',(Join-Path $taskSemanticRoot 'NuGet.Config'))
        if ((Get-FileHash -LiteralPath $taskSemanticLock -Algorithm SHA256).Hash -cne $taskSemanticLockHash) {throw 'The isolated no-package semantic lock changed.'}
        $taskSemanticAssets=Get-Content -LiteralPath (Join-Path $taskSemanticRoot 'obj/project.assets.json') -Raw | ConvertFrom-Json
        if (@($taskSemanticAssets.libraries.PSObject.Properties).Count -ne 0) {throw 'The positive semantic compile acquired package/project dependencies.'}
        $taskSemanticBuild=Join-Path $taskCaseRoot 'build'
        $null=Invoke-ComponentCommand ('positive-build-'+$taskPositive.id) @('build',$taskSemanticProject,'-c','Release','--no-restore','-warnaserror','-o',$taskSemanticBuild)
        $taskRoundtripDirectory=Join-Path $taskCaseRoot 'roundtrip'
        $taskJson=Invoke-ComponentCommand ('positive-roundtrip-'+$taskPositive.id) @((Join-Path $taskSemanticBuild 'PositiveSemantic.dll'),$taskPositiveManifest,$taskPositive.id,$taskRoundtripDirectory)
        $taskRoundtrip=$taskJson | ConvertFrom-Json
        $taskExpectedCanonicalBytes=[Text.Encoding]::UTF8.GetBytes($taskPositive.expectedCanonicalJson)
        $taskActualCanonicalBytes=[IO.File]::ReadAllBytes((Join-Path $taskRoundtripDirectory 'actual.json'))
        if ($taskRoundtrip.status -cne 'passed' -or $taskRoundtrip.event -cne 'engine.components.positive-roundtrip' -or $taskRoundtrip.caseId -cne $taskPositive.id -or
            $taskRoundtrip.definitionSha256 -cne $taskGenerated.definitionSha256 -or $taskRoundtrip.mode -cne 'CoreCLR' -or $taskRoundtrip.reflectionUsed -ne $false -or
            -not $taskRoundtrip.typedFieldsMatch -or -not $taskRoundtrip.canonicalExact -or -not $taskRoundtrip.roundtripExact -or -not $taskRoundtrip.registrationExact -or
            -not [Linq.Enumerable]::SequenceEqual[byte]($taskExpectedCanonicalBytes,$taskActualCanonicalBytes) -or
            $taskRoundtrip.actualSha256 -cne (Get-FileHash -LiteralPath (Join-Path $taskRoundtripDirectory 'actual.json') -Algorithm SHA256).Hash.ToLowerInvariant()) {throw 'Positive typed codec roundtrip differs from its frozen input/canonical expectation.'}
        $taskPositiveControls.Add([ordered]@{id=$taskPositive.id;definitionSha256=$taskGenerated.definitionSha256;files=@($taskGenerated.files);semanticCompilePassed=$true;
            sourceIsolation='Four BCL support snapshots + fixture definition + fresh generated source; original Motion/Generated excluded.';
            noPackageDependencies=$true;lockedRestore=$true;warningsAsErrors=$true;typedFieldsMatch=$true;roundtripExact=$true;canonicalExact=$true;registrationExact=$true;
            actualSha256=$taskRoundtrip.actualSha256;reflectionUsed=$false})
    }
    $null=Invoke-ComponentCommand 'reject-invalid-arguments' @($taskDll,'--invalid') 2
    $taskStatus='passed'
} catch {$taskFailure=$_.Exception.Message}
finally {
    [ordered]@{schemaVersion=1;suiteVersion='w9-component-generation-build-v1';status=$taskStatus;failure=$taskFailure;
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');commands=@($taskCommands.ToArray());products=@($taskProducts.ToArray());
        negativeCaseCount=$taskNegativeControls.Count;negativeControls=@($taskNegativeControls.ToArray());positiveCaseCount=$taskPositiveControls.Count;positiveControls=@($taskPositiveControls.ToArray());
        repeatedBuildBytesEqual=($taskStatus -eq 'passed');checkedInBytesEqual=($taskStatus -eq 'passed');driftRejected=($taskStatus -eq 'passed')
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') {throw $taskFailure}
Write-Output ('Component generation verification passed: '+$taskOutput)
