#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CurrentBuild','ConsoleBuild','GenerateBuild','RouteVerify')][string]$Action='CurrentBuild',
    [string]$OutputDirectory='artifacts/physics-large-world/stage7-sdk',
    [string]$RunName='final',
    [string]$SnapshotFile
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use output inside this checkout'}
$taskWork=Join-Path $taskOutput '.work';$taskMirror=Join-Path $taskWork 'current-source'
$taskCliBuild=Join-Path $taskWork 'cli-build';$taskSdkBuild=Join-Path $taskWork 'sdk-build'
$taskStandalone=Join-Path $taskWork 'standalone';$taskSdk=Join-Path $taskStandalone 'LargeSdk'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet;$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
function Hash-LargeSdk([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Json-LargeSdk([string]$Path,$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 18)+"`n",$taskUtf8)}
function Rows-LargeSdk($Rows){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes((@($Rows|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256})-join "`n")+"`n")))}
function Build-LargeSdk([string]$Project,[string]$Build,[bool]$Development){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $privateRestore=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+ (Join-Path $Build 'unused-private.lock.json')))
    $developmentValue=$Development.ToString().ToLowerInvariant()
    & $taskDotnet restore $Project -r win-x64 -m:1 -nr:false --artifacts-path $Build ('-p:EnableGameDevelopment='+$developmentValue) -p:PublishAot=false -p:NuGetAudit=false @privateRestore --source $env:NUGET_PACKAGES -v:minimal | Out-Host
    if($LASTEXITCODE -ne 0){throw 'Large SDK private offline restore failed'}
    & $taskDotnet build $Project -c Release -r win-x64 -m:1 -nr:false --artifacts-path $Build ('-p:EnableGameDevelopment='+$developmentValue) -p:PublishAot=false -p:NuGetAudit=false -p:UseSharedCompilation=false @privateRestore --no-restore -v:minimal | Out-Host
    if($LASTEXITCODE -ne 0){throw 'Large SDK build failed'}
    $watch.Stop();return $watch.Elapsed.TotalMilliseconds
}
$taskCli=Join-Path $taskCliBuild 'bin/Engine.Cli/release_win-x64/Engine.Cli.dll'
Push-Location -LiteralPath $taskRoot
try{
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    if($Action -eq 'CurrentBuild'){
        [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
        $projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Authoring','Engine.Commands','Engine.Course','Engine.Repository','Engine.Gameplay','Engine.Gameplay.SdkGenerator','Engine.Cli','Engine.Diagnostics','Engine.DebugConsole')
        $files=@('Directory.Build.props','global.json','NuGet.Config','eng/open-development.ps1','eng/launch-physics-console.ps1','eng/physics-console.ps1','assets/templates/gravity-gate-development/sdk-template.json')
        foreach($project in $projects){$files+=@(& rg --files ('src/'+$project));if($LASTEXITCODE -ne 0){throw 'Source inventory failed'}}
        foreach($directory in @('assets/templates/physics-large-mutable-development','assets/templates/physics-mutable-development')){$files+=@(& rg --files $directory);if($LASTEXITCODE -ne 0){throw 'Template inventory failed'}}
        foreach($relative in $files){$destination=Join-Path $taskMirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force}
        $rows=@($files|Sort-Object -Unique -CaseSensitive|ForEach-Object{$path=Join-Path $taskMirror $_;[ordered]@{path=$_.Replace('\','/');bytes=(Get-Item -LiteralPath $path).Length;sha256=Hash-LargeSdk $path}})
        $milliseconds=Build-LargeSdk (Join-Path $taskMirror 'src/Engine.Cli/Engine.Cli.csproj') $taskCliBuild $false
        $products=@(Get-ChildItem -LiteralPath (Split-Path -Parent $taskCli) -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskCliBuild,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Hash-LargeSdk $_.FullName}})
        Json-LargeSdk (Join-Path $taskOutput 'product-cli.json') ([ordered]@{status='passed';checkpoint='421df54';configuration='Release';runtime='CoreCLR';rid='win-x64';buildMilliseconds=$milliseconds;source=$rows;sourceFileCount=$rows.Count;sourceSha256=Rows-LargeSdk $rows;products=$products;helperSha256=Hash-LargeSdk $PSCommandPath;scope='Actual Engine.Cli ten-project compile closure plus frozen SDK10 public engine dependencies and templates. Task-private offline restore and unlocked build; no repository lock writes, GPU, NativeAOT or previous suites.'})
    }elseif($Action -eq 'ConsoleBuild'){
        $milliseconds=Build-LargeSdk (Join-Path $taskMirror 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') $taskCliBuild $false
        $products=@(Get-ChildItem -LiteralPath (Join-Path $taskCliBuild 'bin/Engine.DebugConsole/release_win-x64') -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskCliBuild,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Hash-LargeSdk $_.FullName}})
        Json-LargeSdk (Join-Path $taskOutput 'product-console.json') ([ordered]@{status='passed';buildMilliseconds=$milliseconds;products=$products;sourceReceipt='product-cli.json';scope='Compile only the modified Console SDK10 manifest inference branch in the same frozen private source. No former GPU/UI suite repeated.'})
    }elseif($Action -eq 'GenerateBuild'){
        if(Test-Path -LiteralPath $taskSdk){throw 'Use a new generated SDK directory'}
        [IO.Directory]::CreateDirectory($taskStandalone)|Out-Null
        # Stop discovery of repository Directory.Build.props: the generated project
        # must declare its own framework, language and development settings.
        [IO.File]::WriteAllText((Join-Path $taskStandalone 'Directory.Build.props'),'<Project />'+"`n",$taskUtf8)
        & $taskDotnet $taskCli project create --name LargeSdk --path $taskSdk --template PhysicsLargeMutableDevelopment --engine-root $taskMirror --runtime CoreCLR
        if($LASTEXITCODE -ne 0){throw 'Actual CLI SDK10 generation failed'}
        $descriptor=Get-Content -LiteralPath (Join-Path $taskMirror 'assets/templates/physics-large-mutable-development/sdk-template.json') -Raw|ConvertFrom-Json
        $manifest=Get-Content -LiteralPath (Join-Path $taskSdk 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
        if($manifest.schemaVersion -ne 10 -or $manifest.templateId -cne 'physics-large-mutable-development-v1' -or $manifest.factory -cne 'Generated.LargeSdk.PhysicsLargeMutableGame' -or $manifest.serializer -cne 'DEVHOST1/LMUTGM01/RIGSES37' -or $manifest.saveMigration -cne 'current-only-version1-strict-no-profile-or-layout-migration'){throw 'SDK10 tuple mismatch'}
        $checks=[Collections.Generic.List[object]]::new()
        foreach($source in $descriptor.sourceFiles){
            $expected=[IO.File]::ReadAllText((Join-Path $taskMirror ('assets/templates/physics-large-mutable-development/'+$source))).Replace('namespace Samples.PhysicsMutable;','namespace Generated.LargeSdk;')
            $generated=Join-Path $taskSdk $source.Replace('.template','')
            if($expected -cne [IO.File]::ReadAllText($generated)){throw ('Generated source mismatch: '+$source)}
            $checks.Add([ordered]@{check='namespace-only-generated-source';path=$source;sha256=Hash-LargeSdk $generated})
        }
        foreach($source in @('PhysicsLargeMutableGame.cs','LargeMutableScene.cs','LargeMutableGameSnapshot.cs','LargeMutableDisplay.cs','PhysicsLargeMutablePresentation.cs','PhysicsLargeMutableCapture.cs','PhysicsMutableLogic.cs','DevelopmentCode.cs')){
            if((Hash-LargeSdk (Join-Path $taskRoot ('src/Samples.PhysicsMutable/'+$source))) -cne (Hash-LargeSdk (Join-Path $taskMirror ('assets/templates/physics-large-mutable-development/'+$source+'.template')))){throw ('Stale SDK production template: '+$source)}
            $checks.Add([ordered]@{check='exact-current-production-template';path=$source;sha256=Hash-LargeSdk (Join-Path $taskRoot ('src/Samples.PhysicsMutable/'+$source))})
        }
        foreach($entry in $manifest.files){$path=Join-Path $taskSdk $entry.path;if((Get-Item -LiteralPath $path).Length -ne $entry.bytes -or (Hash-LargeSdk $path) -cne $entry.sha256){throw 'SDK manifest file receipt mismatch'}}
        $milliseconds=Build-LargeSdk (Join-Path $taskSdk 'LargeSdk.csproj') $taskSdkBuild $true
        $products=@(Get-ChildItem -LiteralPath (Join-Path $taskSdkBuild 'bin/LargeSdk/release_win-x64') -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskSdkBuild,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Hash-LargeSdk $_.FullName}})
        Json-LargeSdk (Join-Path $taskOutput 'product-sdk.json') ([ordered]@{status='passed';schemaVersion=10;checks=$checks.Count;results=$checks.ToArray();buildMilliseconds=$milliseconds;manifest=$manifest;descriptor=$descriptor;products=$products;directoryBuildProps='Empty private parent prevents inheritance from engine checkout';scope='Actual CLI-generated standalone SDK10 CoreCLR project, namespace-only copy and manifest receipts. Full own framework/language/development properties; eleven-project closure. No Sample assembly dependency, NativeAOT or GPU.'})
    }else{
        $runOutput=Join-Path $taskOutput $RunName;if(Test-Path -LiteralPath $runOutput){throw 'Use a new routing report directory'};[IO.Directory]::CreateDirectory($runOutput)|Out-Null
        $manifestPath=Join-Path $taskSdk 'game-sdk-manifest.json';$manifestBytes=[IO.File]::ReadAllBytes($manifestPath)
        $launcher=Join-Path $taskMirror 'eng/launch-physics-console.ps1';$launcherBytes=[IO.File]::ReadAllBytes($launcher)
        $checks=[Collections.Generic.List[object]]::new()
        function Reject-LargeSdk([string]$Name,[string[]]$Arguments,[string]$Diagnostic){
            $raw=@(& $taskDotnet $taskCli @Arguments 2>&1);$exit=$LASTEXITCODE;$text=($raw|ForEach-Object{[string]$_})-join "`n"
            if($exit -ne 1 -or $text -notmatch [regex]::Escape($Diagnostic)){throw ('Unexpected routing result '+$Name+': '+$text)}
            $checks.Add([ordered]@{check=$Name;exitCode=$exit;expectedDiagnostic=$Diagnostic})
        }
        $base=@('project','open','--path',$taskSdk,'--engine-root',$taskMirror)
        foreach($tuple in @(@('--workers','0'),@('--large-recipe','sleep'),@('--large-initial-count','4001'),@('--controller-profile','dynamic16'))){Reject-LargeSdk ('invalid-'+$tuple[0]) ($base+$tuple) 'SDK10'}
        $saved=if($SnapshotFile){[IO.Path]::GetFullPath($SnapshotFile,$taskRoot)}else{$null}
        if($saved){Reject-LargeSdk 'saved-startup-initial-count-rejected' ($base+@('--save',$saved,'--large-initial-count','3')) 'SDK10 --large-initial-count applies only to fresh scenes'}
        try{
            foreach($field in @('factory','serializer','saveMigration')){
                $bad=$taskUtf8.GetString($manifestBytes)|ConvertFrom-Json;$bad.$field='invalid';Json-LargeSdk $manifestPath $bad
                Reject-LargeSdk ('strict-'+$field) $base 'SDK10'
                if($field -ceq 'factory'){
                    $console=Join-Path $taskCliBuild 'bin/Engine.DebugConsole/release_win-x64/Engine.DebugConsole.dll'
                    $raw=@(& $taskDotnet $console --physics-development --root $taskMirror --project (Join-Path $taskSdk 'LargeSdk.csproj') --output (Join-Path $runOutput 'never-created-console') 2>&1)
                    if($LASTEXITCODE -ne 1 -or ($raw -join "`n") -notmatch 'Invalid SDK10 large Game factory contract' -or (Test-Path -LiteralPath (Join-Path $runOutput 'never-created-console'))){throw 'Console SDK10 guard did not reject before owner allocation'}
                    $checks.Add([ordered]@{check='actual-console-invalid-sdk10-before-owner';exitCode=1;expectedDiagnostic='Invalid SDK10 large Game factory contract'})
                }
                [IO.File]::WriteAllBytes($manifestPath,$manifestBytes)
            }
            $old=Join-Path $taskStandalone 'OldMutableSdk'
            & $taskDotnet $taskCli project create --name OldMutableSdk --path $old --template PhysicsMutableDevelopment --engine-root $taskMirror --runtime CoreCLR
            if($LASTEXITCODE -ne 0){throw 'Old SDK7 generation failed'}
            Reject-LargeSdk 'sdk7-large-options-held' @('project','open','--path',$old,'--engine-root',$taskMirror,'--game-profile','large1000') 'Large'
            # This deliberate failure is a launch-boundary probe, never a claim
            # of visible Console success. It records real CLI-resolved arguments.
            $stub=@'
param($Runtime,$Profile,$ProjectPath,$OutputDirectory,$LaunchReceipt,$SavePath,$LargeInitialCount,$LargeRecipe,$Workers,$LogLevel)
$ErrorActionPreference='Stop'
[IO.File]::WriteAllText($LaunchReceipt+'.args.json',([ordered]@{runtime=$Runtime;profile=$Profile;project=$ProjectPath;output=$OutputDirectory;save=$SavePath;initialCount=$LargeInitialCount;recipe=$LargeRecipe;workers=$Workers;logLevel=$LogLevel}|ConvertTo-Json))
[IO.File]::WriteAllText($LaunchReceipt,([ordered]@{status='failed';message='SDK10_LAUNCH_ARGS_CAPTURED'}|ConvertTo-Json))
exit 1
'@
            [IO.File]::WriteAllText($launcher,$stub,$taskUtf8)
            Reject-LargeSdk 'sdk10-real-cli-launch-boundary' ($base+@('--game-profile','large4000','--large-initial-count','1','--large-recipe','NaturalSleep','--workers','2','--log-level','play')) 'SDK10_LAUNCH_ARGS_CAPTURED'
            $argsFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskMirror 'artifacts') -Recurse -File -Filter '*.args.json')
            if($argsFiles.Count -ne 1){throw 'Expected one launch boundary record'}
            $received=Get-Content -LiteralPath $argsFiles[0].FullName -Raw|ConvertFrom-Json
            if($received.profile -cne 'large4000' -or $received.project -cne (Join-Path $taskSdk 'LargeSdk.csproj') -or $received.initialCount -cne '1' -or $received.recipe -cne 'NaturalSleep' -or $received.workers -cne '2' -or $received.logLevel -cne 'play'){throw 'SDK10 CLI resolved arguments mismatch'}
            $savedReceived=$null
            if($saved){
                Reject-LargeSdk 'sdk10-real-cli-saved-launch-boundary' ($base+@('--save',$saved,'--workers','2','--log-level','play')) 'SDK10_LAUNCH_ARGS_CAPTURED'
                $savedFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskMirror 'artifacts') -Recurse -File -Filter '*.args.json'|Where-Object{$_.FullName -cne $argsFiles[0].FullName})
                if($savedFiles.Count -ne 1){throw 'Expected one saved launch record'}
                $savedReceived=Get-Content -LiteralPath $savedFiles[0].FullName -Raw|ConvertFrom-Json
                if($savedReceived.save -cne $saved -or $savedReceived.profile -or $savedReceived.recipe -or $savedReceived.initialCount -or $savedReceived.workers -cne '2' -or $savedReceived.logLevel -cne 'play'){throw 'Saved launch must defer authenticated profile and recipe to runner'}
            }
            Json-LargeSdk (Join-Path $runOutput 'report.json') ([ordered]@{status='passed';checks=$checks.Count;results=$checks.ToArray();launchArguments=$received;savedLaunchArguments=$savedReceived;scope='Actual CLI SDK10 strict tuple/option, actual Console rejection before owner allocation and old SDK7 rejection guards. Positive resolution stops at a private deliberate-failure launch stub; not visible Console certification. Actual game-process startup is checked separately.'})
        }finally{[IO.File]::WriteAllBytes($manifestPath,$manifestBytes);[IO.File]::WriteAllBytes($launcher,$launcherBytes)}
    }
}finally{Pop-Location}
