#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Verify','Play','Smoke','Boundaries')][string]$Action='Play',
    [string]$OutputDirectory,
    [string]$Dotnet,
    [string]$ShaderDirectory
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
if(-not $IsWindows){throw 'Lantern Trail host currently requires Windows CoreCLR.'}
$taskRoot=Split-Path -Parent $PSScriptRoot
if(-not $Dotnet){$Dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}
if(-not(Test-Path -LiteralPath $Dotnet)){throw 'Run eng/engine.ps1 sdk setup first, or pass -Dotnet with the pinned .NET 10.0.403 host.'}
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/lantern-trail/'+[Guid]::NewGuid().ToString('N'))}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw "OUTPUT_EXISTS: $OutputDirectory"}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
function Invoke-Trail([string]$Name,[string[]]$Arguments){
    & $Dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory ($Name+'.log'))
    if($LASTEXITCODE -ne 0){throw "$Name failed: see $OutputDirectory"}
}
Push-Location -LiteralPath $taskRoot
try{
    $project='src/Samples.LanternTrail.Windows/Samples.LanternTrail.Windows.csproj'
    Invoke-Trail 'restore' @('restore',$project,'-r','win-x64','-p:EnableGameDevelopment=true','--locked-mode')
    $product=Join-Path $OutputDirectory 'product'
    Invoke-Trail 'build' @('build',$project,'--no-restore','-c','Release','-r','win-x64','--self-contained','false','-p:EnableGameDevelopment=true','-o',$product)
    if(-not $ShaderDirectory){
        $shaderOutput=Join-Path $taskRoot ('artifacts/lantern-trail/shaders-'+[Guid]::NewGuid().ToString('N'))
        & (Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1') -OutputDirectory $shaderOutput
        if($LASTEXITCODE -ne 0){throw 'Fixed shader build failed.'}
        $ShaderDirectory=Join-Path $shaderOutput 'a'
    }
    $ShaderDirectory=[IO.Path]::GetFullPath($ShaderDirectory)
    $shaderHashes=Get-ChildItem -LiteralPath $ShaderDirectory -File | Where-Object Name -Match '\.spv(\.reflection\.json)?$' | ForEach-Object {
        [ordered]@{name=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}
    }
    $shaderHashes | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'shaders.json') -Encoding utf8
    $mode=switch($Action){'Verify'{'--verify'}'Smoke'{'--smoke-window'}'Boundaries'{'--verify-boundaries'}'Play'{'--play'}}
    Invoke-Trail 'run' @((Join-Path $product 'Samples.LanternTrail.Windows.dll'),$mode,$taskRoot,$ShaderDirectory,(Join-Path $OutputDirectory 'run'))
    Write-Output $OutputDirectory
}finally{Pop-Location}
