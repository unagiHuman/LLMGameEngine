param(
    [switch]$BuildOnly,
    [switch]$Checks,
    [switch]$Benchmark,
    [switch]$Record,
    [switch]$Progressive,
    [switch]$StrokeEnd,
    [switch]$Paced,
    [switch]$Slice,
    [ValidateRange(10,20)][double]$ThicknessMm=15,
    [ValidateRange(1,60)][int]$CaptureEvery=4,
    [ValidateSet(1,2,4)][int]$Workers=2,
    [int]$Frames=1800,
    [int]$Warmup=180,
    [string]$OutputDirectory,
    [string]$ShadersDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskToolsRoot=$taskRoot
while(-not (Test-Path -LiteralPath (Join-Path $taskToolsRoot '.tools/dotnet/dotnet.exe'))){
    $taskToolsRoot=[IO.Path]::GetDirectoryName($taskToolsRoot)
    if(-not $taskToolsRoot){throw 'Pinned .NET 10.0.403 was not found.'}
}
$taskDotnet=Join-Path $taskToolsRoot '.tools/dotnet/dotnet.exe'
$taskBuild=Join-Path $taskRoot 'artifacts/soft-meat/build'
$taskProject=Join-Path $taskRoot 'src/Samples.SoftMeat/Samples.SoftMeat.csproj'
$taskOldPackages=$env:NUGET_PACKAGES
$taskOldProfile=$env:ENGINE_GPU_PROFILE_DIRECTORY
$taskOldDotnetHome=$env:DOTNET_CLI_HOME
$taskOldReuse=$env:MSBUILDDISABLENODEREUSE
try{
    $null=New-Item -ItemType Directory -Path $taskBuild -Force
    $env:NUGET_PACKAGES=Join-Path $taskToolsRoot '.cache/nuget/packages'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot 'artifacts/soft-meat/dotnet-home'
    $env:MSBUILDDISABLENODEREUSE='1'
    & $taskDotnet build $taskProject -c Release -r win-x64 --artifacts-path $taskBuild --disable-build-servers -m:1 -p:EnableGameDevelopment=true -p:NuGetAudit=false -p:RestoreLockedMode=true --verbosity minimal
    if($LASTEXITCODE-ne0){throw 'Soft meat build failed.'}
    $taskProduct=Join-Path $taskBuild 'bin/Samples.SoftMeat/release_win-x64/Samples.SoftMeat.dll'
    if(-not (Test-Path -LiteralPath $taskProduct)){throw ('Missing product: '+$taskProduct)}
    if($BuildOnly){Write-Output $taskProduct;return}
    if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/soft-meat/run-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
    $OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
    if($Checks){
        & $taskDotnet $taskProduct --checks --output $OutputDirectory --workers "$Workers"
    }else{
        $taskShaderCandidates=@(
            (Join-Path $taskToolsRoot '.cache/shaders'),
            (Join-Path $taskToolsRoot 'artifacts/shaders'),
            (Join-Path $taskToolsRoot 'artifacts/worktrees/build-speed/artifacts/integration-20261010/render/shaders')
        )
        if($ShadersDirectory){$taskShaderCandidates=@([IO.Path]::GetFullPath($ShadersDirectory))+$taskShaderCandidates}
        $taskCached=Join-Path $taskToolsRoot '.cache/render-cli'
        if(Test-Path -LiteralPath $taskCached){
            $taskShaderCandidates+=@(Get-ChildItem -LiteralPath $taskCached -Directory -Filter 'shaders-*' |
                Sort-Object LastWriteTime -Descending | ForEach-Object {Join-Path $_.FullName 'b'})
        }
        $taskRequiredShaders=@('forward.vert.spv','forward.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json')
        $taskShaders=$taskShaderCandidates|Where-Object {
            $taskCandidate=$_
            @($taskRequiredShaders|Where-Object {-not(Test-Path -LiteralPath (Join-Path $taskCandidate $_))}).Count -eq 0
        }|Select-Object -First 1
        if(-not $taskShaders){throw 'Set shader location in eng/soft-meat.ps1 after locating accepted fixed shaders.'}
        # Internal profiling and screenshots alter frame costs; the primary benchmark disables them.
        $env:ENGINE_GPU_PROFILE_DIRECTORY=''
        $taskArguments=@($taskProduct,'--output',$OutputDirectory,'--shaders',$taskShaders,'--warmup',"$Warmup",'--workers',"$Workers")
        if($Benchmark){$taskArguments+=@('--bench')}
        if($Progressive){$taskArguments+=@('--progressive')}
        if($StrokeEnd){$taskArguments+=@('--stroke-end')}
        if($Paced){$taskArguments+=@('--pace60')}
        if($Record){$taskArguments+=@('--record')}
        if($Slice){$taskArguments+=@('--slice','--thickness-mm',"$ThicknessMm")}
        if($Record){$taskArguments+=@('--capture-every',"$CaptureEvery")}
        if($Benchmark -or $Record){$taskArguments+=@('--frames',"$Frames")}
        & $taskDotnet @taskArguments
    }
    if($LASTEXITCODE-ne0){throw ('Soft meat execution failed: '+$OutputDirectory)}
    Write-Output $OutputDirectory
}finally{
    $env:NUGET_PACKAGES=$taskOldPackages
    $env:ENGINE_GPU_PROFILE_DIRECTORY=$taskOldProfile
    $env:DOTNET_CLI_HOME=$taskOldDotnetHome
    $env:MSBUILDDISABLENODEREUSE=$taskOldReuse
}
