#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory=('artifacts/build-speed/publication-scanner-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/build-product-cache.ps1')
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskChecks=[Collections.Generic.List[object]]::new();$taskStatus='failed';$taskFailure=$null
function Confirm-Publication([string]$Name,[bool]$Passed){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not $Passed){throw ('Publication verification failed: '+$Name)}
}
try{
    $taskTree=Join-Path $taskOutput 'tree'
    $null=New-Item -ItemType Directory -Path (Join-Path $taskTree '日本語/nested') -Force
    foreach($taskName in @('a.txt','A.bin','hidden.txt','日本語/音.txt','日本語/nested/empty.bin')){
        [IO.File]::WriteAllBytes((Join-Path $taskTree $taskName),[Text.Encoding]::UTF8.GetBytes($taskName))
    }
    [IO.File]::WriteAllBytes((Join-Path $taskTree '日本語/nested/empty.bin'),[byte[]]@())
    [IO.File]::SetAttributes((Join-Path $taskTree 'hidden.txt'),[IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System -bor [IO.FileAttributes]::ReadOnly)
    # Independent old scanner: complete file inventory plus Get-FileHash.
    $taskReference=@(Get-ChildItem -LiteralPath $taskTree -File -Recurse -Force | ForEach-Object {
        [pscustomobject]@{name=[IO.Path]::GetRelativePath($taskTree,$_.FullName);bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    $taskActual=@(Get-EngineBuildTree $taskTree)
    $taskParallel=@(Get-EngineBuildTree $taskTree -Parallel)
    Confirm-Publication 'parallel-complete-bytes-match-serial-scanner' (Test-EngineBuildManifest $taskParallel $taskActual)
    Confirm-Publication 'scanner-complete-bytes-match-old-reference' ($taskActual.Count -eq $taskReference.Count -and @($taskActual | Where-Object {
        $taskObserved=$_;$taskExpected=@($taskReference | Where-Object name -CEQ $taskObserved.name)
        $taskExpected.Count -ne 1 -or $taskExpected[0].bytes -ne $taskObserved.bytes -or $taskExpected[0].sha256 -cne $taskObserved.sha256
    }).Count -eq 0)
    $taskNames=[string[]]@($taskActual.name);[Array]::Sort($taskNames,[StringComparer]::Ordinal)
    Confirm-Publication 'ordinal-manifest-order' (($taskActual.name -join "`n") -ceq ($taskNames -join "`n"))
    $taskTop=@(Get-EngineBuildTree ($taskTree+'\') -TopLevelOnly)
    Confirm-Publication 'restore-root-only-with-trailing-separator' ($taskTop.Count -eq 3 -and @($taskTop.name | Where-Object {$_ -match '[\\/]'}).Count -eq 0)
    $taskMutation=Join-Path $taskTree 'a.txt';$taskTime=[IO.File]::GetLastWriteTimeUtc($taskMutation)
    [IO.File]::WriteAllBytes($taskMutation,[Text.Encoding]::UTF8.GetBytes('b.txt'));[IO.File]::SetLastWriteTimeUtc($taskMutation,$taskTime)
    Confirm-Publication 'same-length-same-time-corruption-rejected' (-not(Test-EngineBuildTree $taskTree $taskActual))
    [IO.File]::WriteAllBytes($taskMutation,[Text.Encoding]::UTF8.GetBytes('a.txt'))
    [IO.File]::WriteAllText((Join-Path $taskTree 'extra.txt'),'extra')
    Confirm-Publication 'added-file-rejected' (-not(Test-EngineBuildTree $taskTree $taskActual))
    [IO.File]::Delete((Join-Path $taskTree 'extra.txt'));[IO.File]::Delete($taskMutation)
    Confirm-Publication 'missing-file-rejected' (-not(Test-EngineBuildTree $taskTree $taskActual))
    [IO.File]::WriteAllText($taskMutation,'a.txt')
    $taskReadLock=[IO.File]::Open($taskMutation,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try{
        Confirm-Publication 'inaccessible-file-fails-closed' (-not(Test-EngineBuildTree $taskTree $taskActual))
        $taskParallelRejected=$false;try{$null=Get-EngineBuildTree $taskTree -Parallel}catch{$taskParallelRejected=$true}
        Confirm-Publication 'parallel-inaccessible-file-fails-closed' $taskParallelRejected
    }finally{$taskReadLock.Dispose()}
    foreach($taskFile in Get-ChildItem -LiteralPath $taskTree -File -Recurse -Force){
        $taskUnlocked=[IO.File]::Open($taskFile.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$taskUnlocked.Dispose()
    }
    Confirm-Publication 'parallel-rejection-releases-all-worker-locks' $true
    $taskDigests=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    try{
        $taskKey=Get-EngineBuildFileKey @($taskMutation) 'locked-digest' $taskDigests
        $taskWriteRejected=$false;try{[IO.File]::WriteAllText($taskMutation,'changed')}catch [IO.IOException]{$taskWriteRejected=$true}
        Confirm-Publication 'shared-digest-retains-read-lock' ($taskWriteRejected -and $taskDigests.Count -eq 1 -and (Get-EngineBuildFileKey @($taskMutation) 'locked-digest' $taskDigests) -ceq $taskKey)
    }finally{foreach($taskDigest in $taskDigests.Values){$taskDigest.Stream.Dispose()}}
    [IO.File]::WriteAllText($taskMutation,'changed')
    Confirm-Publication 'fresh-observation-hashes-new-bytes-after-unlock' ((Get-EngineBuildFileKey @($taskMutation) 'locked-digest') -cne $taskKey)
    $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
    $taskGraph=Get-EngineCliInputGraph $taskRoot (Join-Path $taskRoot 'src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj') $taskDotnet
    $taskGraphSource=@($taskGraph.Projects.Files | Where-Object {[IO.Path]::GetExtension($_) -ceq '.cs'})[0]
    $taskUnlocked=[IO.File]::Open($taskGraphSource,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None);$taskUnlocked.Dispose()
    Confirm-Publication 'successful-input-graph-releases-locks' $true
    foreach($taskProjectName in @('First','Second')){
        $null=New-Item -ItemType Directory -Path (Join-Path $taskOutput $taskProjectName)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskProjectName+'/Source.cs')),'public class '+$taskProjectName+' {}')
    }
    $taskFirstProject=Join-Path $taskOutput 'First/First.csproj'
    [IO.File]::WriteAllText($taskFirstProject,'<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Second/Second.csproj" /></ItemGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $taskOutput 'Second/Second.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><Target Name="Unsupported" BeforeTargets="Build" /></Project>')
    $taskGraphRejected=$false;try{$null=Get-EngineCliInputGraph $taskRoot $taskFirstProject $taskDotnet}catch{$taskGraphRejected=$_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED:')}
    $taskUnlocked=[IO.File]::Open((Join-Path $taskOutput 'First/Source.cs'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None);$taskUnlocked.Dispose()
    Confirm-Publication 'rejected-input-graph-releases-prior-project-locks' $taskGraphRejected
    $taskLinkTarget=Join-Path $taskOutput 'link-target';$null=New-Item -ItemType Directory -Path $taskLinkTarget
    [IO.File]::WriteAllText((Join-Path $taskLinkTarget 'outside.txt'),'outside')
    $taskLink=Join-Path $taskTree '日本語/redirected';$null=New-Item -ItemType Junction -Path $taskLink -Target $taskLinkTarget
    foreach($taskTopOnly in @($false,$true)){
        $taskRejected=$false;try{$null=Get-EngineBuildTree $taskTree -TopLevelOnly:$taskTopOnly}catch{$taskRejected=$_.Exception.Message -match 'redirected'}
        Confirm-Publication ('nested-reparse-rejected-top-only-'+$taskTopOnly) $taskRejected
    }
    $taskRejected=$false;try{$null=Get-EngineBuildTree $taskLink}catch{$taskRejected=$_.Exception.Message -match 'redirected'}
    Confirm-Publication 'redirected-root-rejected' $taskRejected
    $taskDescendant=Join-Path $taskLink 'child';$null=New-Item -ItemType Directory -Path $taskDescendant
    $taskRejected=$false;try{$null=Get-EngineBuildTree $taskDescendant}catch{$taskRejected=$_.Exception.Message -match 'redirected'}
    Confirm-Publication 'redirected-ancestor-rejected' $taskRejected
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{[ordered]@{status=$taskStatus;failure=$taskFailure;checks=@($taskChecks.ToArray());helperSha256=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'private/build-product-cache.ps1')).Hash.ToLowerInvariant();scope='Complete old/new scanner inventory and bytes, hidden/system/read-only/non-ASCII/empty files, ordinal order, preserved-time corruption, added/missing/inaccessible file, digest read lock, root/nested/ancestor reparse rejection. No Build or GPU.'} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
