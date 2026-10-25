#Requires -Version 7.0
[CmdletBinding()]param([Parameter(Mandatory)][string]$BaseSdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
$BaseSdkRoot=[IO.Path]::GetFullPath($BaseSdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'New SDK output required'}
$taskBase=Get-Content -LiteralPath (Join-Path $BaseSdkRoot 'binary-sdk.json') -Raw|ConvertFrom-Json
if($taskBase.contract-cne'engine-binary-sdk-v1'){throw 'Binary SDK contract required'}
# This is an author-only preset addition. Preserve accepted engine DLLs and every old payload byte.
# A normal source SDK build remains available via engine.ps1; its compiler/path-specific DLLs differ.
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskHasSources=Test-Path -LiteralPath (Join-Path $BaseSdkRoot 'sources') -PathType Container
if($taskHasSources){Copy-Item -LiteralPath (Join-Path $BaseSdkRoot 'sources') -Destination $OutputDirectory -Recurse}
foreach($taskFile in $taskBase.files){
 $taskFrom=Join-Path $BaseSdkRoot $taskFile.path;$taskTo=[IO.Path]::GetFullPath((Join-Path $OutputDirectory $taskFile.path))
 if(-not$taskTo.StartsWith($OutputDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$taskFile.path.Contains('..')){throw 'Payload path'}
 if((Get-FileHash -LiteralPath $taskFrom).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Base SDK payload changed'}
 $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));[IO.File]::Copy($taskFrom,$taskTo,$false)
}
$taskAdded=[Collections.Generic.List[object]]::new()
function Add-TreePreset([string]$From,[string]$Relative){
 $taskTo=Join-Path $OutputDirectory $Relative;if(Test-Path -LiteralPath $taskTo){throw 'Preset may only add files'}
 $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));[IO.File]::Copy($From,$taskTo,$false)
 $taskAdded.Add([pscustomobject]@{path=$Relative;sha256=(Get-FileHash -LiteralPath $taskTo).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $taskTo).Length})
}
Add-TreePreset (Join-Path $PSScriptRoot 'binary-sdk/new-nature-tree-quality-v3-game.ps1') 'new-nature-tree-quality-v3-game.ps1'
foreach($taskFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs','verify-game.cjs','scene-profile.json','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
 Add-TreePreset (Join-Path $taskRoot ('assets/showcase/nature-tree-quality-v3/'+$taskFile)) ('tools/nature-tree-quality-v3/'+$taskFile)
}
$taskBase.files=@($taskBase.files)+$taskAdded.ToArray()|Sort-Object path -CaseSensitive
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'binary-sdk.json'),($taskBase|ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $OutputDirectory 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $OutputDirectory
if($LASTEXITCODE){throw 'Additive SDK verification failed'}
[ordered]@{status='passed';baseSdk=$BaseSdkRoot;baseManifestSha256=(Get-FileHash (Join-Path $BaseSdkRoot 'binary-sdk.json')).Hash.ToLowerInvariant();retainedPayload=$taskBase.files.Count-$taskAdded.Count;addedPayload=$taskAdded.ToArray();sourceSnapshot=if($taskHasSources){'unchanged accepted engine sources from base SDK; new author C# is tools/nature-tree-quality-v3'}else{'absent in base SDK; new author C# is tools/nature-tree-quality-v3'}}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath ($OutputDirectory+'.provenance.json') -Encoding utf8
Write-Output ('SDK exported with accepted DLLs: '+$OutputDirectory)
