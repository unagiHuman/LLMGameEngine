$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskUtf8=[Text.UTF8Encoding]::new($false)
$taskCoreRunPath=Join-Path $PSScriptRoot 'run.json'
$taskCoreReportPath=Join-Path $PSScriptRoot 'report.json'
$taskCoreRun=Get-Content -LiteralPath $taskCoreRunPath -Raw|ConvertFrom-Json
$taskCoreReport=Get-Content -LiteralPath $taskCoreReportPath -Raw|ConvertFrom-Json
$taskCoreRunSha=(Get-FileHash -LiteralPath $taskCoreRunPath -Algorithm SHA256).Hash.ToLowerInvariant()
$taskCoreReportSha=(Get-FileHash -LiteralPath $taskCoreReportPath -Algorithm SHA256).Hash.ToLowerInvariant()
if($taskCoreRun.status -ne 'passed' -or !$taskCoreRun.frozenAuditPassed -or $taskCoreReport.status -ne 'passed') {throw 'The original frozen Core boundary success is required'}
if(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'run-native.json')){throw 'The original Native run must not be overwritten'}
$taskWork=Join-Path $PSScriptRoot '.work-native'
$taskProducts=Join-Path $PSScriptRoot 'products-native'
$taskReport=Join-Path $PSScriptRoot 'report-native.json'
$taskRuntimePath=Join-Path $PSScriptRoot 'runtime-native.json'
if((Test-Path -LiteralPath $taskWork) -or (Test-Path -LiteralPath $taskProducts) -or (Test-Path -LiteralPath $taskReport)){throw 'A new private Native build/run is required'}
[IO.Directory]::CreateDirectory($taskWork)|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT;$env:DOTNET_HOST_PATH=$taskDotnet
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:PHYSICS_BOX_BOUNDARY_RUNTIME_METADATA=$taskRuntimePath
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops','ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskSdkVersion='10.0.26100.9169'
$taskSdkRoot=Join-Path $env:NUGET_PACKAGES ('microsoft.windows.sdk.cpp.x64/'+$taskSdkVersion+'/c')
foreach($taskLibrary in @('um/x64/AdvAPI32.Lib','ucrt/x64/ucrt.lib')){if(!(Test-Path -LiteralPath (Join-Path $taskSdkRoot $taskLibrary))){throw 'The fixed Windows SDK library is missing; do not download'}}
$taskVsWhere='C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe'
$taskVs=@(& $taskVsWhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
if($LASTEXITCODE -or $taskVs.Count -ne 1 -or !$taskVs[0]){throw 'Installed x64 VC tools are required'}
$taskMetadataPath=Join-Path $taskWork 'RuntimeMetadata.cs'
$taskMetadata=@'
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class BoundaryRuntimeMetadata
{
    [ModuleInitializer]
    internal static void Observe()
    {
        var path = Environment.GetEnvironmentVariable("PHYSICS_BOX_BOUNDARY_RUNTIME_METADATA");
        if (path is null) throw new InvalidOperationException("Boundary runtime metadata path missing");
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteBoolean("dynamicCodeSupported", RuntimeFeature.IsDynamicCodeSupported);
        writer.WriteBoolean("dynamicCodeCompiled", RuntimeFeature.IsDynamicCodeCompiled);
        writer.WriteString("framework", RuntimeInformation.FrameworkDescription);
        writer.WriteString("processArchitecture", RuntimeInformation.ProcessArchitecture.ToString());
        writer.WriteNumber("processId", Environment.ProcessId); writer.WriteEndObject(); writer.Flush();
    }
}
'@
[IO.File]::WriteAllText($taskMetadataPath,$taskMetadata+"`n",$taskUtf8)
$taskTargetsPath=Join-Path $taskWork 'Native.Library.targets'
$taskTargets=@'
<Project>
  <PropertyGroup>
    <_LockedWindowsSdkRoot>$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c</_LockedWindowsSdkRoot>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$(BoundaryRuntimeMetadataSource)" Link="BoundaryRuntimeMetadata.cs" />
    <AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/um/x64" />
    <AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/ucrt/x64" />
  </ItemGroup>
  <Target Name="CheckLockedBoundaryWindowsSdk" BeforeTargets="LinkNative">
    <Error Condition="!Exists('$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib') or !Exists('$(_LockedWindowsSdkRoot)/ucrt/x64/ucrt.lib')" Text="Pinned SDK libraries required; do not download." />
  </Target>
</Project>
'@
[IO.File]::WriteAllText($taskTargetsPath,$taskTargets+"`n",$taskUtf8)
$taskSupplement=@(foreach($taskPath in @($taskMetadataPath,$taskTargetsPath,(Join-Path $PSScriptRoot 'native-run.ps1'))){
    $taskItem=Get-Item -LiteralPath $taskPath
    [ordered]@{path=$taskPath;bytes=$taskItem.Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
})
$taskCommands=[Collections.Generic.List[object]]::new()
function Assert-TaskFrozen{
    if((Get-FileHash -LiteralPath $taskCoreRunPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskCoreRunSha -or
       (Get-FileHash -LiteralPath $taskCoreReportPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskCoreReportSha){throw 'Original Core raw evidence changed'}
    foreach($taskRow in $taskCoreRun.engineDlls){
        if((Get-FileHash -LiteralPath $taskRow.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Original Core engine IL changed'}
    }
    foreach($taskRow in $taskCoreRun.probeSource){
        if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $taskRow.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Original Core probe source changed'}
    }
    $taskFrozen=Split-Path -Parent $taskCoreRun.sourceProductLedger
    foreach($taskRow in $taskCoreRun.engineSource){
        if((Get-FileHash -LiteralPath (Join-Path $taskFrozen ('.work/source/'+$taskRow.path)) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Frozen engine source changed'}
    }
    foreach($taskRow in $taskSupplement){
        if((Get-FileHash -LiteralPath $taskRow.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Native metadata/build supplement changed'}
    }
}
function Invoke-Task([string]$Name,[string]$Executable,[string[]]$Arguments){
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $taskWork ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit -and $Name -ne 'boundary'){throw ($Name+' failed; original log retained')}
    return $taskExit
}
$taskStatus='failed';$taskFailure=$null;$taskAudit=$false;$taskAuthoritiesEqual=$false;$taskQualityEqual=$false;$taskCompleteReportEqual=$false
try{
    Assert-TaskFrozen
    $taskProject=Join-Path $PSScriptRoot 'BoundaryProbe.csproj'
    $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',(Join-Path $taskWork 'build'),'-p:PublishAot=true','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskWork 'unused.lock.json')),('-p:DirectoryBuildTargetsPath='+$taskTargetsPath),('-p:BoundaryRuntimeMetadataSource='+$taskMetadataPath))
    $null=Invoke-Task 'restore-native' $taskDotnet (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal'))
    $null=Invoke-Task 'publish-native' $taskDotnet (@('publish',$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProducts,'-v:minimal'))
    $taskExit=Invoke-Task 'boundary' (Join-Path $taskProducts 'PhysicsBoxBoundaryProbe.exe') @($taskReport)
    if($taskExit){throw 'Native boundary quality or fixture validity failed'}
    $taskResult=Get-Content -LiteralPath $taskReport -Raw|ConvertFrom-Json
    $taskRuntime=Get-Content -LiteralPath $taskRuntimePath -Raw|ConvertFrom-Json
    if($taskResult.status -ne 'passed' -or $taskRuntime.dynamicCodeSupported -or $taskRuntime.dynamicCodeCompiled){throw 'Native runtime/quality contract failed'}
    $taskAuthoritiesEqual=($taskResult.authorityHashes|ConvertTo-Json -Depth 5 -Compress) -ceq ($taskCoreReport.authorityHashes|ConvertTo-Json -Depth 5 -Compress)
    $taskQualityEqual=($taskResult.quality|ConvertTo-Json -Depth 10 -Compress) -ceq ($taskCoreReport.quality|ConvertTo-Json -Depth 10 -Compress)
    $taskCompleteReportEqual=(Get-FileHash -LiteralPath $taskReport -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskCoreReportSha
    if(!$taskAuthoritiesEqual -or !$taskQualityEqual -or !$taskCompleteReportEqual){throw 'Native/Core fixed authority/quality/fixture/checks differ'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    try{Assert-TaskFrozen;$taskAudit=$true}catch{$taskStatus='failed';$taskFailure=$_.Exception.Message}
    $taskProductRows=@(if(Test-Path -LiteralPath $taskProducts){Get-ChildItem -LiteralPath $taskProducts -File|Sort-Object Name|ForEach-Object{[ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}})
    $taskRun=[ordered]@{status=$taskStatus;failure=$taskFailure;runtime='NativeAOT';configuration='Release';sdk='10.0.401';runtimeVersion='10.0.12';rid='win-x64';nativeAotTarget='default portable x64; no IlcInstructionSet override';visualStudio=$taskVs[0];windowsSdkVersion=$taskSdkVersion;coreRunSha256=$taskCoreRunSha;coreReportSha256=$taskCoreReportSha;inputEngineDlls=$taskCoreRun.engineDlls;frozenEngineSource=$taskCoreRun.engineSource;frozenProbeSource=$taskCoreRun.probeSource;nativeSupplement=$taskSupplement;products=$taskProductRows;commands=@($taskCommands);frozenAuditPassed=$taskAudit;authorityHashesCompared=($taskCoreReport.authorityHashes.PSObject.Properties|Measure-Object).Count;authorityHashesEqual=$taskAuthoritiesEqual;qualityEqual=$taskQualityEqual;completeQualityFixtureChecksReportEqual=$taskCompleteReportEqual;reportSha256=$(if(Test-Path -LiteralPath $taskReport){(Get-FileHash -LiteralPath $taskReport -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null});runtimeMetadataSha256=$(if(Test-Path -LiteralPath $taskRuntimePath){(Get-FileHash -LiteralPath $taskRuntimePath -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null});scope='One Native boundary publish/run from the original frozen Core engine IL and unchanged Program/csproj. Native metadata supplement only; runtime separate from fixed report. Core original evidence retained, offline/analyzers/portable x64, no Core rerun/engine rebuild/NativeCost/old820 suite.'}
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'run-native.json'),($taskRun|ConvertTo-Json -Depth 15)+"`n",$taskUtf8)
}
Write-Output ('Boundary Native '+$taskStatus+': '+$taskFailure)
if($taskStatus -ne 'passed'){exit 1}
