#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Dotnet,[ValidateSet('CoreCLR','NativeAOT')][string[]]$Runtime=@('CoreCLR','NativeAOT'))
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(-not$Dotnet){$Dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'};$Dotnet=[IO.Path]::GetFullPath($Dotnet)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
if(-not$OutputDirectory.StartsWith((Join-Path $taskRoot 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use an evidence directory under artifacts.'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
. (Join-Path $PSScriptRoot 'sdk-temp-workspace.ps1')
$taskSdkTemp=New-SdkTempWorkspace -Prefix 'lh7' -EvidenceDirectory $OutputDirectory
$taskConsumer=$taskSdkTemp.Root
try {
if($taskConsumer.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Consumer must be outside the engine checkout.'}
$taskSdk=Join-Path $taskConsumer 'S';$taskPackages=Join-Path $taskConsumer 'P';$taskCliHome=Join-Path $taskConsumer 'H'
$null=New-Item -ItemType Directory -Path $taskSdk,$taskPackages,$taskCliHome
$taskTemplates=@('scene-host')
$taskManifest=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
if($taskManifest.contract-cne'engine-binary-sdk-v1'-or@($taskManifest.profiles|Where-Object{$_.templateId-in@($taskTemplates|ForEach-Object{$_+'-v1'})}).Count-ne1){throw 'SDK_Host_PROFILES_REQUIRED'}
foreach($taskFile in $taskManifest.files){
    if([IO.Path]::IsPathRooted($taskFile.path)-or$taskFile.path.Contains('\')-or$taskFile.path.Split('/')-contains'..'){throw 'SDK_FILE_PATH'}
    $taskSource=Join-Path $SdkRoot $taskFile.path;$taskTarget=[IO.Path]::GetFullPath((Join-Path $taskSdk $taskFile.path))
    if(-not$taskTarget.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SDK_FILE_PATH'}
    if((Get-Item -LiteralPath $taskSource).Length-ne$taskFile.bytes-or(Get-FileHash -LiteralPath $taskSource).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'SDK_FILE_HASH'}
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget));[IO.File]::Copy($taskSource,$taskTarget,$false)
}
[IO.File]::Copy((Join-Path $SdkRoot 'binary-sdk.json'),(Join-Path $taskSdk 'binary-sdk.json'),$false)
if((Test-Path -LiteralPath (Join-Path $taskSdk 'sources'))-or(Test-Path -LiteralPath (Join-Path $taskSdk 'src'))){throw 'ENGINE_SOURCE_WAS_COPIED'}
if(@(Get-ChildItem -LiteralPath $taskPackages -Force).Count-ne0){throw 'CONSUMER_CACHE_NOT_EMPTY'}
$taskPwsh=(Get-Command pwsh -CommandType Application|Select-Object -First 1).Source
$taskCommands=[Collections.Generic.List[object]]::new();$taskRuns=[Collections.Generic.List[object]]::new();$taskPairs=[Collections.Generic.List[object]]::new();$taskPng=[Collections.Generic.List[object]]::new()
function Invoke-HostSdkProcess([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Output ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$taskConsumer;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['DOTNET_CLI_HOME']=$taskCliHome
    $taskStart.Environment['NUGET_HTTP_CACHE_PATH']=Join-Path $taskCliHome 'HTTP';$taskStart.Environment['NUGET_SCRATCH']=Join-Path $taskCliHome 'Scratch'
    $taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1';$null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskOutText=$taskOut.GetAwaiter().GetResult();$taskErrText=$taskErr.GetAwaiter().GetResult()}
    finally{$taskProcess.Dispose();$taskWatch.Stop()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskOutText);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskErrText)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;nugetPackages=$taskPackages})
    if($taskExit-ne0){throw ($Name+' failed: '+$taskOutText+$taskErrText)}
}
try{
    foreach($taskTemplate in $taskTemplates){
        $taskKey=$taskTemplate.Substring(6);$taskName='HostSdkGame'
        $taskCompile=3
        $taskResultFile=($taskKey+'.json')
        foreach($taskRuntime in $Runtime){
            $taskRun=$taskKey+'-'+$taskRuntime.ToLowerInvariant()
            $taskGame=Join-Path $taskConsumer ('G/'+$taskRun)
            $taskPackages=Join-Path $taskConsumer ('P/'+$taskRun);$taskCliHome=Join-Path $taskConsumer ('H/'+$taskRun)
            $null=New-Item -ItemType Directory -Path $taskPackages,$taskCliHome
            if(@(Get-ChildItem -LiteralPath $taskPackages -Force).Count-ne0-or@(Get-ChildItem -LiteralPath $taskCliHome -Force).Count-ne0){throw 'PER_GAME_CACHE_NOT_EMPTY'}
            Invoke-HostSdkProcess ($taskRun+'-generate') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'new-game.ps1'),'-Template',$taskTemplate,'-Name',$taskName,'-OutputDirectory',$taskGame,'-Dotnet',$Dotnet)
            [xml]$taskProject=Get-Content -LiteralPath (Join-Path $taskGame ($taskName+'.csproj')) -Raw
            if($taskProject.SelectNodes('//ProjectReference').Count){throw 'ENGINE_PROJECT_REFERENCE'}
            $taskGameManifest=Get-Content -LiteralPath (Join-Path $taskGame 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
            if($taskGameManifest.engineRoot-cne''-or$taskGameManifest.publicProjectReferences.Count-ne0-or$taskGameManifest.binarySdk.profileId-cne($taskTemplate+'-v1')){throw 'GAME_MANIFEST_BINDING'}
            $taskProduct=Join-Path $taskConsumer ('B/'+$taskRun)
            Invoke-HostSdkProcess ($taskRun+'-build') $taskPwsh @('-NoProfile','-File',(Join-Path $taskSdk 'build-game.ps1'),'-Project',$taskGame,'-Runtime',$taskRuntime,'-Dotnet',$Dotnet,'-OutputDirectory',$taskProduct,'-BinaryLog',(Join-Path $OutputDirectory ($taskRun+'.binlog')))
            $taskAssets=Get-Content -LiteralPath (Join-Path $taskGame 'obj/project.assets.json') -Raw|ConvertFrom-Json
            $taskPackageFolders=@($taskAssets.packageFolders.PSObject.Properties.Name)
            if($taskPackageFolders.Count-ne1-or[IO.Path]::TrimEndingDirectorySeparator($taskPackageFolders[0])-ine$taskPackages){throw 'CONSUMER_PACKAGE_FALLBACK'}
            $taskPackageMetadata=@(Get-ChildItem -LiteralPath $taskPackages -Filter '.nupkg.metadata' -File -Recurse)
            if(-not$taskPackageMetadata.Count){throw 'CONSUMER_PACKAGE_PROOF_MISSING'}
            foreach($taskMetadata in $taskPackageMetadata){
                $taskPackage=Get-Content -LiteralPath $taskMetadata.FullName -Raw|ConvertFrom-Json
                if([IO.Path]::TrimEndingDirectorySeparator($taskPackage.source)-ine(Join-Path $taskSdk 'packages')){throw 'CONSUMER_PACKAGE_SOURCE'}
            }
            if($taskRuntime-ceq'CoreCLR'){$taskExecutable=$Dotnet;$taskPrefix=@((Join-Path $taskProduct ($taskName+'.dll')))}else{$taskExecutable=Join-Path $taskProduct ($taskName+'.exe');$taskPrefix=@()}
            $taskWindow=Join-Path $OutputDirectory ($taskRun+'-window')
            Invoke-HostSdkProcess ($taskRun+'-window') $taskExecutable ($taskPrefix+@((Join-Path $taskSdk 'shaders'),$taskWindow,'--self-test'))
            $taskGpu=Get-Content -LiteralPath (Join-Path $taskWindow $taskResultFile) -Raw|ConvertFrom-Json
            if($taskGpu.status-cne'passed'-or$taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or
                $taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed-or$taskGpu.handlesOpened-ne$taskGpu.handlesClosed-or$taskGpu.fontAcquired-ne$taskGpu.fontReleased){throw 'SDK_Host_RESOURCE_RESULT'}
            $taskFont=@{};foreach($taskLine in Get-Content (Join-Path $taskWindow 'font.txt')){if($taskLine-match '^(acquired|released|live)=([0-9]+)$'){$taskFont[$matches[1]]=[long]$matches[2]}}
            if($taskFont.Count-ne3-or$taskFont.live-ne0-or$taskFont.acquired-ne$taskFont.released){throw 'HOST_FONT_RESULT'}
            $taskGpu|Add-Member -NotePropertyName fontAcquired -NotePropertyValue $taskFont.acquired; $taskGpu|Add-Member -NotePropertyName fontReleased -NotePropertyValue $taskFont.released
            $taskFrames=180
            if($taskGpu.frames-ne$taskFrames-or$taskGpu.updates-ne138-or$taskGpu.tick-ne126-or$taskGpu.shots-ne4-or$taskGpu.score-ne4-or$taskGpu.failedCandidates-ne1){throw 'SDK_Host_WINDOW_RESULT'}
            # Feature-specific failure paths, GPU pixel probes and interaction invariants are also asserted inside each generated self-test.
            if(-not$taskGpu.restoredExactly){throw 'SDK_Host_RESTORE_RESULT'}
            $taskCaptures=@(Get-ChildItem -LiteralPath $taskWindow -Filter '*.png')
            $taskExpectedCaptures=11
            if($taskCaptures.Count-ne$taskExpectedCaptures){throw 'SDK_Host_CAPTURE_COUNT'}
            Invoke-HostSdkProcess ($taskRun+'-graph') $Dotnet @('msbuild',(Join-Path $taskGame ($taskName+'.csproj')),('-p:PublishAot='+($taskRuntime-ceq'NativeAOT').ToString().ToLowerInvariant()),'-p:RuntimeIdentifier=win-x64','-getItem:Compile,ProjectReference')
            $taskGraph=Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskRun+'-graph.stdout.log')) -Raw|ConvertFrom-Json
            if($taskGraph.Items.ProjectReference.Count-ne0-or$taskGraph.Items.Compile.Count-ne$taskCompile){throw 'CONSUMER_COMPILE_GRAPH'}
            foreach($taskSource in $taskGraph.Items.Compile){if(-not$taskSource.FullPath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'ENGINE_SOURCE_COMPILED'}}
            Invoke-HostSdkProcess ($taskRun+'-references') $Dotnet @('msbuild',(Join-Path $taskGame ($taskName+'.csproj')),('-p:PublishAot='+($taskRuntime-ceq'NativeAOT').ToString().ToLowerInvariant()),'-p:RuntimeIdentifier=win-x64','-getItem:ReferencePath','-target:ResolveReferences')
            $taskReferences=Get-Content -LiteralPath (Join-Path $OutputDirectory ($taskRun+'-references.stdout.log')) -Raw|ConvertFrom-Json
            $taskEngineRefs=@($taskReferences.Items.ReferencePath|Where-Object{$_.Filename.StartsWith('Engine.',[StringComparison]::Ordinal)})
            if($taskEngineRefs.Count-ne11){throw 'CONSUMER_ENGINE_REFERENCE_COUNT'}
            foreach($taskReference in $taskEngineRefs){if(-not$taskReference.FullPath.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'CONSUMER_ENGINE_REFERENCE_OUTSIDE_SDK'}}
            $taskRuns.Add([ordered]@{template=$taskTemplate;runtime=$taskRuntime;product=$taskProduct;game=$taskGame;window=$taskWindow;compileItems=$taskCompile;engineProjectReferences=0;engineAssemblyReferences=11;referenceSourcesPresent=$false;initialNugetCacheEmpty=$true;nugetPackages=$taskPackages;cliHome=$taskCliHome;restoredPackages=$taskPackageMetadata.Count;packageSource=(Join-Path $taskSdk 'packages');captures=$taskCaptures.Name;gpu=$taskGpu})
        }
        if($Runtime.Count-eq2){
            $taskA=Join-Path $OutputDirectory ($taskKey+'-coreclr-window');$taskB=Join-Path $OutputDirectory ($taskKey+'-nativeaot-window')
            foreach($taskFile in Get-ChildItem -LiteralPath $taskA -File|Where-Object{$_.Extension-in@('.bin','.json','.txt')-and$_.Name-cne$taskResultFile}){
                $taskHashA=(Get-FileHash -LiteralPath $taskFile.FullName).Hash.ToLowerInvariant();$taskHashB=(Get-FileHash -LiteralPath (Join-Path $taskB $taskFile.Name)).Hash.ToLowerInvariant()
                $taskPairs.Add([ordered]@{template=$taskTemplate;file=$taskFile.Name;sha256=$taskHashA;equal=($taskHashA-ceq$taskHashB)})
                if($taskHashA-cne$taskHashB){throw ('CORECLR_NATIVE_STATE_DIFFERS: '+$taskKey+'/'+$taskFile.Name)}
            }
            foreach($taskFile in Get-ChildItem -LiteralPath $taskA -Filter '*.png'){
                $taskHashA=(Get-FileHash -LiteralPath $taskFile.FullName).Hash.ToLowerInvariant();$taskHashB=(Get-FileHash -LiteralPath (Join-Path $taskB $taskFile.Name)).Hash.ToLowerInvariant()
                $taskPng.Add([ordered]@{template=$taskTemplate;file=$taskFile.Name;coreclrSha256=$taskHashA;nativeaotSha256=$taskHashB;equal=($taskHashA-ceq$taskHashB)})
            }
        }
    }
    [ordered]@{status='passed';templates=$taskTemplates;consumer=$taskConsumer;sdk=$taskSdk;engineSourceAbsent=$true;referenceSourceAbsent=$true;initialNugetCacheEmpty=$true;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray();stateComparisons=$taskPairs.ToArray();pngComparisons=$taskPng.ToArray()}|
        ConvertTo-Json -Depth 11|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output ('Host SDK verified: '+$OutputDirectory)
}catch{
    [ordered]@{status='failed';consumer=$taskConsumer;diagnostic=$_.Exception.Message;runs=$taskRuns.ToArray();commands=$taskCommands.ToArray();stateComparisons=$taskPairs.ToArray();pngComparisons=$taskPng.ToArray()}|ConvertTo-Json -Depth 11|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    throw
}
} finally {
    $null=Complete-SdkTempWorkspace -Workspace $taskSdkTemp -EvidenceDirectory $OutputDirectory
}
