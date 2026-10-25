[CmdletBinding()]param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$EmsdkRoot)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent;$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskNode=(Get-Command node).Source;$taskShell=(Get-Command pwsh).Source
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);$EmsdkRoot=[IO.Path]::GetFullPath($EmsdkRoot)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Output exists'};$null=New-Item -ItemType Directory -Path $OutputDirectory
. (Join-Path $PSScriptRoot 'sdk-temp-workspace.ps1')
$taskSdkTemp=New-SdkTempWorkspace -Prefix 'ws7' -EvidenceDirectory $OutputDirectory
$taskConsumer=$taskSdkTemp.Root
try {
$taskEmCache=Join-Path $taskConsumer 'E'
if(Test-Path -LiteralPath $taskEmCache){throw 'Emscripten cache must be new'}
$taskSdk=Join-Path $taskConsumer 'S';$null=New-Item -ItemType Directory -Path $taskSdk
$taskManifest=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
foreach($taskFile in $taskManifest.files){
    $taskFrom=Join-Path $SdkRoot $taskFile.path;$taskTo=[IO.Path]::GetFullPath((Join-Path $taskSdk $taskFile.path))
    if(-not$taskTo.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$taskFile.path.Contains('..')-or$taskFile.path.StartsWith('sources/')){throw 'Payload path'}
    if((Get-Item -LiteralPath $taskFrom).Length-ne$taskFile.bytes-or(Get-FileHash -LiteralPath $taskFrom).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Payload hash'}
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));[IO.File]::Copy($taskFrom,$taskTo,$false)
}
Copy-Item -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Destination $taskSdk
if((Test-Path -LiteralPath (Join-Path $taskSdk 'sources'))-or(Test-Path -LiteralPath (Join-Path $taskSdk 'src'))){throw 'Source copied'}
$taskCommands=[Collections.Generic.List[object]]::new();$taskRuns=[Collections.Generic.List[object]]::new();$taskStatus='failed';$taskFailure=$null
function Invoke-WebSdkProcess([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskConsumer
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    # cmd.exe drops inherited variables exceeding its 8191-character command environment limit.
    # Select the fixed tools plus Windows system directories; package/CLI/EM caches remain separate and empty.
    $taskPathSeen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskNativePath=@([Environment]::SystemDirectory,$env:SystemRoot,(Join-Path $env:SystemRoot 'System32/Wbem'),(Split-Path $taskShell -Parent),(Split-Path $taskNode -Parent))
    $taskNativePath+=@((Split-Path $taskDotnet -Parent))
    $taskStart.Environment['PATH']=(@($taskNativePath|Where-Object {$_-and$taskPathSeen.Add($_.TrimEnd('\'))})-join ';')
    if($taskStart.Environment['PATH'].Length-gt6500){throw 'Native tool PATH exceeds safe cmd environment capacity'}
    $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['DOTNET_CLI_HOME']=$taskCli
    $taskStart.Environment['NUGET_HTTP_CACHE_PATH']=Join-Path $taskCli 'HTTP';$taskStart.Environment['NUGET_SCRATCH']=Join-Path $taskCli 'Scratch';$taskStart.Environment['NUGET_PLUGINS_CACHE_PATH']=Join-Path $taskCli 'Plugins'
    $taskStart.Environment['EM_CACHE']=$taskEmCache
    $taskStart.Environment['MSBuildEnableWorkloadResolver']='false';$taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1';$null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskErr.GetAwaiter().GetResult()}finally{$taskProcess.Dispose()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskStdout);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskStderr)
    $taskCommands.Add([ordered]@{name=$Name;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;executable=$Executable;arguments=$Arguments;packages=$taskPackages})
    if($taskExit-ne0){throw ($Name+' failed: '+$taskStdout+$taskStderr)}
    return $taskStdout
}
try{
    foreach($taskRuntime in @('CoreCLR','NativeAOT','Wasm')){
        $taskPackages=Join-Path $taskConsumer ('P/'+$taskRuntime);$taskCli=Join-Path $taskConsumer ('H/'+$taskRuntime)
        $null=New-Item -ItemType Directory -Path $taskPackages,$taskCli
        if(@(Get-ChildItem -LiteralPath $taskPackages -Force).Count-or@(Get-ChildItem -LiteralPath $taskCli -Force).Count){throw 'Cache not empty'}
        $taskGame=Join-Path $taskConsumer ('G/'+$taskRuntime);$taskName='TransparencyGame';$taskProject=Join-Path $taskGame ($taskName+'.csproj');$taskProduct=Join-Path $taskConsumer ('B/'+$taskRuntime)
        $null=Invoke-WebSdkProcess ($taskRuntime+'-generate') $taskShell @('-NoProfile','-File',(Join-Path $taskSdk 'new-game.ps1'),'-Template','browser-surface','-Name',$taskName,'-OutputDirectory',$taskGame,'-Dotnet',$taskDotnet)
        foreach($taskSource in @('SceneDemo.cs','SceneVerification.cs','Desktop.cs','SurfaceRecipe.cs')){ $taskBody=[IO.File]::ReadAllText((Join-Path $taskRoot ('assets/showcase/scene-shadow-follow/'+$taskSource))).Replace('namespace Samples.ShadowFollow;','namespace Generated.'+$taskName+';');[IO.File]::WriteAllText((Join-Path $taskGame $taskSource),$taskBody)}
                        $taskProgram=Join-Path $taskGame 'Program.cs';[IO.File]::WriteAllText($taskProgram,[IO.File]::ReadAllText($taskProgram).Replace('31 host and 25 Light / LOD / surface checks','31 host and 76 bound alpha surface checks'));
        $taskHostPath=Join-Path $taskGame 'HostLab.cs';$taskHostText=[IO.File]::ReadAllText($taskHostPath).Replace('SceneDemo Scene {get;}=new();','SceneDemo Scene {get;}=new(){FollowShadows=true};').Replace('if(mode is <0 or >1)','if(mode is <0 or >2)').Replace('Eye=mode==0?new(6,4,8):new(16,10,24);Yaw=-0.55f;Pitch=-0.30f;', 'Eye=mode==0?new(6,4,8):mode==1?new(16,10,24):new(0,3,-10);Yaw=mode==2?MathF.PI:-0.55f;Pitch=mode==2?-.1f:-.30f;');$taskHostText=[Regex]::Replace($taskHostText,'SceneDemo\s+Scene\s*\{\s*get;\s*\}\s*=\s*new\(\);','SceneDemo Scene { get; } = new(){FollowShadows=true};');if(-not$taskHostText.Contains('FollowShadows=true')){throw 'Live Camera follow opt-in missing'};[IO.File]::WriteAllText($taskHostPath,$taskHostText)
        $taskExport=Join-Path $taskGame 'BrowserExports.cs'
        $taskTextExport=[IO.File]::ReadAllText($taskExport).Replace('    private static BrowserGameHost Require()', '    [UnmanagedCallersOnly(EntryPoint="host_shadow_mode")] public static int ShadowMode(int mode)=>Attempt(()=>{Require();if(mode is <0 or >1)throw new GameException("SHADOW_MODE");client!.Scene.CastShadows=mode!=0;});'+[Environment]::NewLine+'    [UnmanagedCallersOnly(EntryPoint="host_alpha_mode")] public static int AlphaMode(int mode)=>Attempt(()=>{Require();if(mode is <0 or >2)throw new GameException("ALPHA_MODE");client!.Scene.ShowTransparency=mode!=2;client.Scene.ShowAdditive=mode==0;});'+[Environment]::NewLine+'    [UnmanagedCallersOnly(EntryPoint="host_cascade_mode")] public static int CascadeMode(int mode)=>Attempt(()=>{Require();if(mode is <0 or >2)throw new GameException("CASCADE_MODE");client!.Scene.CascadeBoundary=mode;});'+[Environment]::NewLine+'    private static BrowserGameHost Require()')
        [IO.File]::WriteAllText($taskExport,$taskTextExport)
        foreach($taskWebFile in @('main.mjs','index.html','gpu-scene.mjs')){Copy-Item -LiteralPath (Join-Path $taskRoot ('assets/showcase/scene-shadow-follow/'+$taskWebFile)) -Destination (Join-Path $taskGame ('web/'+$taskWebFile)) -Force}
        $taskCoreScene=Join-Path $OutputDirectory 'CoreCLR-verification.json.scene.json'
        if(Test-Path -LiteralPath $taskCoreScene){$null=Invoke-WebSdkProcess ($taskRuntime+'-variants') $taskNode @((Join-Path $taskRoot 'eng/export-shadow-follow-variants.cjs'),$taskCoreScene,(Join-Path $taskGame 'web'))}
        $taskBinding=Get-Content -LiteralPath (Join-Path $taskGame 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
        if($taskBinding.engineRoot-cne''-or$taskBinding.publicProjectReferences.Count-ne0-or$taskBinding.binarySdk.profileId-cne'browser-surface-v1'){throw 'Game source boundary'}
        $taskArgs=@('-NoProfile','-File',(Join-Path $taskSdk 'build-game.ps1'),'-Project',$taskGame,'-Runtime',$taskRuntime,'-OutputDirectory',$taskProduct,'-Dotnet',$taskDotnet,'-BinaryLog',(Join-Path $OutputDirectory ($taskRuntime+'.binlog')))
        if($taskRuntime-ceq'Wasm'){$taskArgs+=@('-EmsdkRoot',$EmsdkRoot)}
        $null=Invoke-WebSdkProcess ($taskRuntime+'-build') $taskShell $taskArgs
        $taskRid=if($taskRuntime-ceq'Wasm'){'browser-wasm'}else{'win-x64'};$taskAot=($taskRuntime-ceq'NativeAOT').ToString().ToLowerInvariant()
        $taskGraph=Invoke-WebSdkProcess ($taskRuntime+'-compile') $taskDotnet @('msbuild',$taskProject,"-p:RuntimeIdentifier=$taskRid","-p:PublishAot=$taskAot",'-getItem:Compile,ProjectReference','-getProperty:RuntimeIdentifier,ILCompilerTargetsPath,OutputType')
        $taskItems=$taskGraph|ConvertFrom-Json
        if($taskItems.Items.Compile.Count-ne9-or$taskItems.Items.ProjectReference.Count-ne0){throw 'Compile boundary'}
        if($taskRuntime-ceq'Wasm'-and($taskItems.Properties.RuntimeIdentifier-cne'browser-wasm'-or$taskItems.Properties.OutputType-cne'Library'-or-not$taskItems.Properties.ILCompilerTargetsPath.StartsWith($taskPackages,[StringComparison]::OrdinalIgnoreCase)-or$taskItems.Properties.ILCompilerTargetsPath-notmatch'\.ilcompiler\.llvm')){throw 'WASM LLVM backend boundary'}
        $taskReferences=Invoke-WebSdkProcess ($taskRuntime+'-references') $taskDotnet @('msbuild',$taskProject,"-p:RuntimeIdentifier=$taskRid","-p:PublishAot=$taskAot",'-target:ResolveReferences','-getItem:ReferencePath')
        $taskRefs=($taskReferences|ConvertFrom-Json).Items.ReferencePath|Where-Object {$_.Identity-match '[\\/]Engine\.[^\\/]+\.dll$'}
        if(@($taskRefs).Count-ne7){throw 'DLL closure'}
        foreach($taskRef in $taskRefs){if(-not$taskRef.Identity.StartsWith($taskSdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Source DLL fallback'}}
        $taskAssets=Get-Content -LiteralPath (Join-Path $taskGame 'obj/project.assets.json') -Raw|ConvertFrom-Json
        $taskFolders=@($taskAssets.packageFolders.PSObject.Properties.Name)
        if($taskFolders.Count-ne1-or[IO.Path]::TrimEndingDirectorySeparator($taskFolders[0])-ine$taskPackages){throw 'Cache fallback'}
        $taskMetadata=@(Get-ChildItem -LiteralPath $taskPackages -Filter '.nupkg.metadata' -File -Recurse)
        if(-not$taskMetadata.Count){throw 'No package proof'}
        foreach($taskMeta in $taskMetadata){$taskPackage=Get-Content -LiteralPath $taskMeta.FullName -Raw|ConvertFrom-Json;if([IO.Path]::TrimEndingDirectorySeparator($taskPackage.source)-ine(Join-Path $taskSdk 'packages')){throw 'External package source'}}
        $taskResult=Join-Path $OutputDirectory ($taskRuntime+'-verification.json')
        if($taskRuntime-ceq'CoreCLR'){$null=Invoke-WebSdkProcess ($taskRuntime+'-run') $taskDotnet @((Join-Path $taskProduct ($taskName+'.dll')),$taskResult)}
        elseif($taskRuntime-ceq'NativeAOT'){$null=Invoke-WebSdkProcess ($taskRuntime+'-run') (Join-Path $taskProduct ($taskName+'.exe')) @($taskResult)}
        else{$null=Invoke-WebSdkProcess ($taskRuntime+'-run') $taskNode @((Join-Path $taskRoot 'eng/verify-shadow-follow-wasm.cjs'),$taskProduct,$taskName,(Join-Path $OutputDirectory 'CoreCLR-verification.json'),(Join-Path $OutputDirectory 'wasm-run'));Copy-Item -LiteralPath (Join-Path $OutputDirectory 'wasm-run/verification.json') -Destination $taskResult;Copy-Item -LiteralPath (Join-Path $OutputDirectory 'wasm-run/scene-verification.json') -Destination ($taskResult+'.scene.json')}
        $taskVerified=Get-Content -LiteralPath $taskResult -Raw|ConvertFrom-Json
        if($taskVerified.status-cne'passed'-or$taskVerified.checks.Count-ne31){throw 'Runtime checks'}
        $taskSceneVerified=Get-Content -LiteralPath ($taskResult+'.scene.json') -Raw|ConvertFrom-Json
        if($taskRuntime-ceq'CoreCLR'){$null=Invoke-WebSdkProcess 'CoreCLR-variants' $taskNode @((Join-Path $taskRoot 'eng/export-shadow-follow-variants.cjs'),($taskResult+'.scene.json'),(Join-Path $taskGame 'web'))}
        if($taskSceneVerified.status-cne'passed'-or$taskSceneVerified.checks.Count-ne76){throw 'Scene checks'}
        $taskRuns.Add([ordered]@{runtime=$taskRuntime;game=$taskGame;product=$taskProduct;cacheStartedEmpty=$true;packageCache=$taskPackages;cliHome=$taskCli;emscriptenCache=$taskEmCache;packageCount=$taskMetadata.Count;compileItems=9;engineProjectReferences=0;engineReferences=@($taskRefs.Identity);checks=31;sceneChecks=76;resultSha256=(Get-FileHash -LiteralPath $taskResult).Hash.ToLowerInvariant()})
    }
    if(@($taskRuns|ForEach-Object{$_.resultSha256}|Select-Object -Unique).Count-ne1){throw 'Runtime result bytes differ'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message;throw}
finally{[ordered]@{status=$taskStatus;failure=$taskFailure;sdk=$taskSdk;consumer=$taskConsumer;sourcesAbsent=$true;commands=$taskCommands.ToArray();runs=$taskRuns.ToArray()}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8}
Write-Output $OutputDirectory
} finally {
    $null=Complete-SdkTempWorkspace -Workspace $taskSdkTemp -EvidenceDirectory $OutputDirectory
}
