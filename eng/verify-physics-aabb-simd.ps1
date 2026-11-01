#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Verify','Cost')][string]$Action='Verify',
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [string]$OutputDirectory='artifacts/physics-large-world/aabb-simd',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskUtf8=[Text.UTF8Encoding]::new($false)
function Assert-TaskPath([string]$Path,[string]$Parent){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    $taskPrefix=[IO.Path]::GetFullPath($Parent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
    if(!$taskAbsolute.StartsWith($taskPrefix+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Path must stay inside the private task directory'}
    $taskAncestor=$taskAbsolute
    while($taskAncestor -and $taskAncestor.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){
        if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked task paths are not supported'}
        if($taskAncestor -eq $taskPrefix){break};$taskAncestor=Split-Path -Parent $taskAncestor
    }
    return $taskAbsolute
}
$taskOutput=Assert-TaskPath ([IO.Path]::GetFullPath($OutputDirectory,$taskRoot)) $taskRoot
$taskWork=Assert-TaskPath (Join-Path $taskOutput '.work') $taskOutput
$taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
$taskProducts=Assert-TaskPath (Join-Path $taskOutput 'products') $taskOutput
$taskCore=Assert-TaskPath (Join-Path $taskProducts 'CoreCLR') $taskProducts
$taskNative=Assert-TaskPath (Join-Path $taskProducts 'NativeAOT') $taskProducts
$taskDllProduct=Assert-TaskPath (Join-Path $taskProducts 'NativeLibrary') $taskProducts
$taskDll=Join-Path $taskDllProduct 'Engine.Physics.AabbNative.dll'
$taskCoreDll=Join-Path $taskCore 'Engine.Physics.AabbProbe.dll'
$taskNativeExe=Join-Path $taskNative 'Engine.Physics.AabbProbe.exe'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT
$env:DOTNET_HOST_PATH=$taskDotnet
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskCommands=[Collections.Generic.List[object]]::new()
function Invoke-TaskCommand([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$LogDirectory){
    [IO.Directory]::CreateDirectory($LogDirectory)|Out-Null
    Write-Host ('AABB '+$Name)
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()})
    $taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $LogDirectory ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit){throw ($Name+' failed; see '+$LogDirectory)}
}
function Get-TaskInventory([string]$Directory){
    return @(Get-ChildItem -LiteralPath $Directory -Recurse -File|Sort-Object FullName|ForEach-Object{
        [ordered]@{path=[IO.Path]::GetRelativePath($Directory,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
}
$taskStatus='failed';$taskFailure=$null;$taskSource=@();$taskProductRows=@();$taskToolchain=$null;$taskLock=$null;$taskProductLedgerHash=$null
Push-Location -LiteralPath $taskRoot
try{
    if($Action -eq 'Build'){
        if((Test-Path -LiteralPath $taskWork)-or(Test-Path -LiteralPath $taskProducts)){throw 'Build requires a new private output'}
        [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
        $taskFiles=@('Directory.Build.props','global.json','NuGet.Config','eng/verify-physics-aabb-simd.ps1',
            'src/Engine.Physics/AabbBatchKernel.cs','src/Engine.Physics.AabbNative/Engine.Physics.AabbNative.csproj','src/Engine.Physics.AabbNative/NativeExports.cs',
            'src/Engine.Physics.AabbProbe/Engine.Physics.AabbProbe.csproj','src/Engine.Physics.AabbProbe/Program.cs',
            'src/Engine.Core/Jobs/JobScheduler.cs','src/Engine.Core/Jobs/JobGraph.cs','src/Engine.Core/Jobs/JobHandle.cs','src/Engine.Core/Jobs/JobCompletion.cs')
        foreach($taskRelative in $taskFiles){
            $taskDestination=Assert-TaskPath (Join-Path $taskMirror $taskRelative) $taskMirror
            [IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null
            Copy-Item -LiteralPath (Assert-TaskPath (Join-Path $taskRoot $taskRelative) $taskRoot) -Destination $taskDestination
        }
        $taskSource=Get-TaskInventory $taskMirror
        $taskSdkVersion=([xml](Get-Content -LiteralPath (Join-Path $taskMirror 'Directory.Build.props') -Raw)).Project.PropertyGroup.WindowsSdkPackageVersion
        $taskSdkRoot=Join-Path $env:NUGET_PACKAGES ('microsoft.windows.sdk.cpp.x64/'+$taskSdkVersion+'/c')
        foreach($taskLib in @('um/x64/AdvAPI32.Lib','ucrt/x64/ucrt.lib')){if(!(Test-Path -LiteralPath (Join-Path $taskSdkRoot $taskLib))){throw 'Pinned Windows SDK native libraries are missing; do not download in this helper'}}
        $taskVswhere='C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe'
        if(!(Test-Path -LiteralPath $taskVswhere)){throw 'Visual Studio VC toolchain discovery is unavailable'}
        $taskVs=@(& $taskVswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
        if($LASTEXITCODE -or $taskVs.Count -ne 1 -or !$taskVs[0]){throw 'NativeAOT needs the installed x64 VC tools'}
        $taskToolchain=[ordered]@{visualStudio=$taskVs[0];windowsSdkVersion=$taskSdkVersion;windowsSdkRoot=$taskSdkRoot;nativeInstructionSet='avx2';target='win-x64 AVX2-specific'}
        $taskProbe=Join-Path $taskMirror 'src/Engine.Physics.AabbProbe/Engine.Physics.AabbProbe.csproj'
        $taskLibrary=Join-Path $taskMirror 'src/Engine.Physics.AabbNative/Engine.Physics.AabbNative.csproj'
        $taskEntries=@(@{name='coreclr';project=$taskProbe;aot='false';directory=$taskCore},
            @{name='native-library';project=$taskLibrary;aot='true';directory=$taskDllProduct},
            @{name='native-probe';project=$taskProbe;aot='true';directory=$taskNative})
        foreach($taskEntry in $taskEntries){
            $taskArtifacts=Assert-TaskPath (Join-Path $taskWork ('build-'+$taskEntry.name)) $taskWork
            $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskArtifacts,('-p:PublishAot='+$taskEntry.aot),'-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifacts 'unused.lock.json')))
            Invoke-TaskCommand ($taskEntry.name+'-restore') $taskDotnet (@('restore',$taskEntry.project)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal')) $taskWork
            $taskVerb=if($taskEntry.aot -eq 'true'){'publish'}else{'build'}
            Invoke-TaskCommand ($taskEntry.name+'-'+$taskVerb) $taskDotnet (@($taskVerb,$taskEntry.project)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskEntry.directory,'-v:minimal')) $taskWork
            if($taskEntry.name -eq 'coreclr'){
                $taskCaps=Assert-TaskPath (Join-Path $taskOutput 'coreclr-capabilities') $taskOutput
                Invoke-TaskCommand 'coreclr-capabilities' $taskDotnet @($taskCoreDll,'--case','capabilities','--runtime','CoreCLR','--output',$taskCaps) $taskWork
                $taskCapability=Get-Content -LiteralPath (Join-Path $taskCaps 'report.json') -Raw|ConvertFrom-Json
                if(!$taskCapability.vector256HardwareAccelerated -or !$taskCapability.avx2Supported){throw 'The actual CoreCLR probe does not support the AVX2-specific NativeAOT target'}
                $taskToolchain['coreclrCapabilities']=$taskCapability
            }
        }
        $taskProductRows=Get-TaskInventory $taskProducts
        $taskStatus='passed'
    }else{
        if(!(Test-Path -LiteralPath $taskDll)-or!(Test-Path -LiteralPath $taskCoreDll)-or!(Test-Path -LiteralPath $taskNativeExe)){throw 'Build both runtimes and the shared DLL first'}
        $taskProductLedger=Join-Path $taskOutput 'product.json'
        $taskFrozen=Get-Content -LiteralPath $taskProductLedger -Raw|ConvertFrom-Json
        if($taskFrozen.status -ne 'passed'){throw 'A passed frozen build ledger is required'}
        foreach($taskInventory in @(@{rows=$taskFrozen.source;root=$taskMirror},@{rows=$taskFrozen.products;root=$taskProducts})){
            foreach($taskRow in $taskInventory.rows){
                $taskFrozenPath=Assert-TaskPath (Join-Path $taskInventory.root $taskRow.path) $taskInventory.root
                if(!(Test-Path -LiteralPath $taskFrozenPath)-or(Get-FileHash -LiteralPath $taskFrozenPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Frozen source/product changed after build'}
            }
        }
        $taskProductLedgerHash=(Get-FileHash -LiteralPath $taskProductLedger -Algorithm SHA256).Hash.ToLowerInvariant()
        if(![System.Runtime.Intrinsics.Vector256]::IsHardwareAccelerated -or ![System.Runtime.Intrinsics.X86.Avx2]::IsSupported){throw 'This process cannot safely run the AVX2-specific NativeAOT products'}
        $taskRun=Assert-TaskPath (Join-Path (Join-Path $taskOutput $RunName) $Action.ToLowerInvariant()) $taskOutput
        if(Test-Path -LiteralPath $taskRun){throw 'Use a new run folder'}
        [IO.Directory]::CreateDirectory($taskRun)|Out-Null
        $taskLockPath=Assert-TaskPath (Join-Path $taskOutput '.measurement.lock') $taskOutput
        $taskLock=[IO.File]::Open($taskLockPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        $taskRuntimes=if($Runtime -eq 'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)}
        foreach($taskMode in $taskRuntimes){
            $taskResult=Assert-TaskPath (Join-Path (Join-Path $taskRun $taskMode) 'result') $taskRun
            $taskArgs=@('--case',$Action.ToLowerInvariant(),'--runtime',$taskMode,'--native-library',$taskDll,'--output',$taskResult)
            if($taskMode -eq 'CoreCLR'){Invoke-TaskCommand 'probe' $taskDotnet (@($taskCoreDll)+$taskArgs) (Split-Path -Parent $taskResult)}
            else{Invoke-TaskCommand 'probe' $taskNativeExe $taskArgs (Split-Path -Parent $taskResult)}
        }
        # Sequential child execution only. The process-lifetime native library
        # dies with each probe process; it is never unloaded through FreeLibrary.
        $taskStatus='passed'
    }
}catch{$taskFailure=$_.Exception.Message;throw}
finally{
    if($taskLock){$taskLock.Dispose();Remove-Item -LiteralPath $taskLockPath}
    if(Test-Path -LiteralPath $taskOutput){
        $taskRevision=@(& git -c ('safe.directory='+$taskRoot) rev-parse HEAD)
        $taskRecord=[ordered]@{status=$taskStatus;failure=$taskFailure;action=$Action;runtime=$Runtime;gitHead=($taskRevision -join '');configuration='Release';rid='win-x64';nativeAotTarget='AVX2-specific; not portable baseline';toolchain=$taskToolchain;commands=$taskCommands.ToArray();source=$taskSource;products=$taskProductRows;productLedgerSha256=$taskProductLedgerHash;scope='One frozen private source mirror: common kernel linked into a shared NativeAOT DLL and CoreCLR/NativeAOT probes; existing four Core Jobs files linked, no engine project reference. Offline shared NuGet cache, pinned Windows SDK, native VC linker. Source/product SHA256 ledger; run actions verify the frozen inventory first and refer to its exact ledger hash. Actual CoreCLR SIMD/AVX2 capabilities checked before native publish. Runs sequential, normal JIT flags unset and natural GC, process-lifetime NativeAOT DLL without unload. No C++, Sample/World/GPU/SDK/full solution.'}
        $taskRecordPath=if($Action -eq 'Build'){Join-Path $taskOutput 'product.json'}elseif($taskRun){Join-Path $taskRun 'run.json'}else{Join-Path $taskOutput ('failed-'+$Action.ToLowerInvariant()+'.json')}
        if(!(Test-Path -LiteralPath $taskRecordPath)){
            [IO.File]::WriteAllText($taskRecordPath,($taskRecord|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
        }
    }
    Pop-Location
}
