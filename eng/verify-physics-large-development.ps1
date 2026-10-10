#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CurrentBuild','Verify','ConsoleSmoke','LabSmoke')][string]$Action='Verify',
    [string]$OutputDirectory='artifacts/physics-large-world/stage7-development',
    [string]$RunName='final',
    [string]$ShaderDirectory,
    [ValidateSet('large1000','large4000')][string]$Profile='large1000',
    [ValidateSet('Samples.PhysicsMutable','Engine.DebugConsole','Engine.Physics.Lab')][string[]]$BuildTargets=@('Samples.PhysicsMutable','Engine.DebugConsole','Engine.Physics.Lab')
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use output inside this checkout'}
$taskWork=Join-Path $taskOutput '.work'
# The extra Sample directories supply the Lab's existing explicit Compile links; they are not built as separate products.
$projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable','Engine.Authoring','Engine.Commands','Engine.Course','Engine.Diagnostics','Engine.DebugConsole','Engine.Physics.Lab','Samples.PhysicsController','Samples.PhysicsMutableController')
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
function Get-LargeDevelopmentHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-LargeDevelopmentRowsHash($Rows){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes((@($Rows|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256})-join "`n")+"`n")))}
Push-Location -LiteralPath $taskRoot
try {
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    $mirror=Join-Path $taskWork 'current-source';$build=Join-Path $taskWork 'current-build'
    $sampleProduct=Join-Path $build 'bin/Samples.PhysicsMutable/release_win-x64'
    $consoleProduct=Join-Path $build 'bin/Engine.DebugConsole/release_win-x64'
    $labProduct=Join-Path $build 'bin/Engine.Physics.Lab/release_win-x64'
    if($Action -eq 'CurrentBuild'){
        [IO.Directory]::CreateDirectory($mirror)|Out-Null
        $currentFiles=@('Directory.Build.props','global.json','NuGet.Config')
        foreach($project in $projects){$currentFiles+=@(& rg --files ('src/'+$project));if($LASTEXITCODE -ne 0){throw 'Source inventory failed'}}
        foreach($relative in $currentFiles){$destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force}
        $source=@($currentFiles|Sort-Object -CaseSensitive|ForEach-Object{$path=Join-Path $mirror $_;[ordered]@{path=$_.Replace('\','/');bytes=(Get-Item -LiteralPath $path).Length;sha256=Get-LargeDevelopmentHash $path}})
        $sourceProjects=@(foreach($project in $projects){$prefix='src/'+$project+'/';$rows=@($source|Where-Object{$_.path.StartsWith($prefix,[StringComparison]::Ordinal)});[ordered]@{project=$project;files=$rows.Count;bytes=($rows|Measure-Object bytes -Sum).Sum;sha256=Get-LargeDevelopmentRowsHash $rows}})
        $buildRows=@()
        foreach($entry in @(@{project='Samples.PhysicsMutable';development='true'},@{project='Engine.DebugConsole';development='false'},@{project='Engine.Physics.Lab';development='false'})){
            if($entry.project -notin $BuildTargets){continue}
            $clock=[Diagnostics.Stopwatch]::StartNew()
            $projectPath=Join-Path $mirror ('src/'+$entry.project+'/'+$entry.project+'.csproj')
            $privateRestore=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+ (Join-Path $build ($entry.project+'-unused-private.lock.json'))))
            & $taskDotnet restore $projectPath -r win-x64 -m:1 -nr:false --artifacts-path $build ('-p:EnableGameDevelopment='+$entry.development) -p:PublishAot=false -p:NuGetAudit=false @privateRestore --source $env:NUGET_PACKAGES -v:minimal
            if($LASTEXITCODE -ne 0){throw ('Large development offline restore failed: '+$entry.project)}
            & $taskDotnet build $projectPath -c Release -r win-x64 -m:1 -nr:false --artifacts-path $build ('-p:EnableGameDevelopment='+$entry.development) -p:PublishAot=false -p:NuGetAudit=false -p:UseSharedCompilation=false @privateRestore --no-restore -v:minimal
            $clock.Stop();if($LASTEXITCODE -ne 0){throw ('Large development build failed: '+$entry.project)}
            $buildRows+=[ordered]@{project=$entry.project;milliseconds=$clock.Elapsed.TotalMilliseconds}
        }
        $products=@(foreach($directory in @($sampleProduct,$consoleProduct,$labProduct)){Get-ChildItem -LiteralPath $directory -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($build,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Get-LargeDevelopmentHash $_.FullName}}})
        $record=[ordered]@{status='passed';checkpoint='46c272a';variant='current';configuration='Release';runtime='CoreCLR';rid='win-x64';sourceFileCount=$source.Count;sourceSha256=Get-LargeDevelopmentRowsHash $source;sourceProjects=$sourceProjects;helperSha256=Get-LargeDevelopmentHash $PSCommandPath;buildTargets=$BuildTargets;builds=$buildRows;products=$products;scope='One task-private mirror of the actual Sample eleven-project closure, DebugConsole CPU/UI dependencies and Lab linked Sample sources. Sequential explicit offline cache-only restore then build for listed targets; targeted repair may reuse unchanged products from this mirror. Task-private unlocked CoreCLR graph; repository Native/Development lock bytes remain untouched. Console excludes unrelated GameDevelopment compile files. No baseline, NativeAOT, SDK or previous suites.'}
        [IO.File]::WriteAllText((Join-Path $taskOutput 'product-current.json'),($record|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
    }else{
        $runOutput=[IO.Path]::GetFullPath((Join-Path $taskOutput $RunName))
        if(!$runOutput.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $runOutput)){throw 'Use a new run inside task output'}
        if($Action -eq 'Verify'){
            $verifyArguments=@((Join-Path $sampleProduct 'Samples.PhysicsMutable.dll'),'--large-presentation-verify','--output',$runOutput)
            if($ShaderDirectory){$verifyArguments+=@('--shaders',[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot))}
            & $taskDotnet @verifyArguments
            if($LASTEXITCODE -ne 0){throw 'Large display CPU diagnostic failed'}
        }else{
            if(!$ShaderDirectory){throw 'Supply an existing verified P6 shader directory; shader compilation is a separate explicit parent step'}
            $shaderPath=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
            if(!(Test-Path -LiteralPath (Join-Path $shaderPath 'forward.vert.spv'))){throw 'Missing P6 shader products'}
            if($Action -eq 'ConsoleSmoke'){
                & $taskDotnet (Join-Path $consoleProduct 'Engine.DebugConsole.dll') --physics-development --root $taskRoot --project (Join-Path $mirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj') --program (Join-Path $sampleProduct 'Samples.PhysicsMutable.dll') --profile $Profile --large-initial-count 4 --large-recipe Burst --workers 4 --runtime CoreCLR --log-level test --large-smoke --shaders $shaderPath --output $runOutput
            }else{
                & $taskDotnet (Join-Path $labProduct 'Engine.Physics.Lab.dll') --large-mutable-gpu-smoke --large-profile $Profile --large-initial-count 4 --large-recipe Burst --workers 4 --shaders $shaderPath --output $runOutput
            }
            if($LASTEXITCODE -ne 0){throw ($Action+' failed')}
        }
    }
}finally{Pop-Location}
