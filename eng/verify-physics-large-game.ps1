#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CurrentBuild','Verify')][string]$Action='Verify',
    [string]$OutputDirectory='artifacts/physics-large-world/stage7-large-game',
    [string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(!$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use task output inside this checkout'}
$taskWork=Join-Path $taskOutput '.work'
$projects=@('Engine.Contracts','Engine.Core','Engine.Physics','Engine.Simulation','Engine.Physics.Session','Engine.Development','Engine.Reload','Engine.Reload.CoreClr','Engine.Rendering','Engine.Rendering.Vulkan','Samples.PhysicsMutable')
$env:DOTNET_ROOT=Join-Path $taskRoot '.tools/dotnet';$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_TieredCompilation='0';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
function Get-LargeGameHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-LargeGameRowsHash($Rows){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes((@($Rows|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256})-join "`n")+"`n")))}
Push-Location -LiteralPath $taskRoot
try {
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    $mirror=Join-Path $taskWork 'current-source';$build=Join-Path $taskWork 'current-build'
    $product=Join-Path $build 'bin/Samples.PhysicsMutable/release_win-x64'
    if($Action -eq 'CurrentBuild'){
        [IO.Directory]::CreateDirectory($mirror)|Out-Null
        $currentFiles=@('Directory.Build.props','global.json','NuGet.Config')
        foreach($project in $projects){$currentFiles+=@(& rg --files ('src/'+$project));if($LASTEXITCODE -ne 0){throw 'Source inventory failed'}}
        foreach($relative in $currentFiles){$destination=Join-Path $mirror $relative;[IO.Directory]::CreateDirectory((Split-Path -Parent $destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $taskRoot $relative) -Destination $destination -Force}
        $source=@($currentFiles|Sort-Object -CaseSensitive|ForEach-Object{$path=Join-Path $mirror $_;[ordered]@{path=$_.Replace('\','/');bytes=(Get-Item -LiteralPath $path).Length;sha256=Get-LargeGameHash $path}})
        $sourceProjects=@(foreach($project in $projects){$prefix='src/'+$project+'/';$rows=@($source|Where-Object{$_.path.StartsWith($prefix,[StringComparison]::Ordinal)});[ordered]@{project=$project;files=$rows.Count;bytes=($rows|Measure-Object bytes -Sum).Sum;sha256=Get-LargeGameRowsHash $rows}})
        $diagnosticFiles=@($source|Where-Object{$_.path -in @('Directory.Build.props','global.json','NuGet.Config','src/Samples.PhysicsMutable/Program.cs','src/Samples.PhysicsMutable/LargeMutableGameChecks.cs')})
        $diagnosticFiles+=[ordered]@{path='eng/verify-physics-large-game.ps1';bytes=(Get-Item -LiteralPath $PSCommandPath).Length;sha256=Get-LargeGameHash $PSCommandPath}
        & $taskDotnet build (Join-Path $mirror 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj') -c Release -r win-x64 -m:1 -nr:false --artifacts-path $build -p:EnableGameDevelopment=true -p:PublishAot=false -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -v:minimal
        if($LASTEXITCODE -ne 0){throw 'Large mutable Game minimal build failed'}
        $products=@(Get-ChildItem -LiteralPath $product -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($product,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=Get-LargeGameHash $_.FullName}})
        $record=[ordered]@{status='passed';checkpoint='3bb100d';variant='current';configuration='Release';runtime='CoreCLR';rid='win-x64';sourceFileCount=$source.Count;sourceSha256=Get-LargeGameRowsHash $source;sourceProjects=$sourceProjects;diagnosticFiles=$diagnosticFiles;products=$products;scope='Actual Samples.PhysicsMutable eleven-project closure; one private current source mirror/build. Rendering dependencies compile but verification creates no GPU/renderer. No baseline, SDK, NativeAOT or previous full suite.'}
        [IO.File]::WriteAllText((Join-Path $taskOutput 'product-current.json'),($record|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
    }else{
        $runOutput=[IO.Path]::GetFullPath((Join-Path $taskOutput $RunName))
        if(!$runOutput.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $runOutput)){throw 'Use new run inside task output'}
        & $taskDotnet (Join-Path $product 'Samples.PhysicsMutable.dll') --large-mutable-verify --output $runOutput
        if($LASTEXITCODE -ne 0){throw 'Large mutable Game CPU diagnostic failed'}
    }
}finally{Pop-Location}
