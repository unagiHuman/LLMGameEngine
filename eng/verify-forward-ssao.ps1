#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = [IO.Path]::GetFullPath($OutputDirectory, $root)
$shaders = [IO.Path]::GetFullPath($ShaderDirectory, $root)
if (-not $output.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $output)) { throw 'Choose a new SSAO verification directory in the worktree.' }
[void][IO.Directory]::CreateDirectory($output)

$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_CLI_HOME = Join-Path $root '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root '.cache/nuget/packages'
$env:NuGetAudit = 'false'
$dotnet = Join-Path $root '.tools/dotnet/dotnet.exe'
$project = Join-Path $root 'tests/ToneMapping/ToneMapping.csproj'
$build = Join-Path $output 'build'
$product = Join-Path $build 'ToneMapping.dll'
$images = Join-Path $output 'images'

function Invoke-Check([string]$Name, [string[]]$Arguments, [int]$ExpectedExit = 0) {
    $log = Join-Path $output "$Name.log"
    & $dotnet @Arguments *> $log
    if ($LASTEXITCODE -ne $ExpectedExit) {
        Get-Content -LiteralPath $log -Tail 12
        throw "$Name exited $LASTEXITCODE. See $log"
    }
}

$runtime = @('-r','win-x64','-p:PublishAot=false')
Invoke-Check 'restore' (@('restore',$project,'--locked-mode') + $runtime)
Invoke-Check 'build' (@('build',$project,'-c','Release','--no-restore','-o',$build) + $runtime)
Invoke-Check 'capture' @($product,'postfx',$root,$shaders,$images,'ssao-check')
Invoke-Check 'visibility' @($product,'ssao-assert',$images)
Invoke-Check 'small-radius' @($product,'ssao-assert',$images,'ssao-tiny') 1
if (-not (Select-String -LiteralPath (Join-Path $output 'small-radius.log') -SimpleMatch 'VERIFY_forward-ssao-visibility')) {
    throw 'The small-radius fixture failed for a reason other than missing contact contrast.'
}
Write-Output "Forward SSAO verification passed: $output"
