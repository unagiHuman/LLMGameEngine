param(
    [string]$Destination = '',
    [switch]$AllowUnpushed,
    [switch]$KeepStaging,
    [string]$VerifiedCandidate = '',
    # Include browser parts (web, browser-wasm, browser-* templates); default leaves them out.
    [switch]$Browser
)
# engineブランチ、またはorigin/engineと一致するdetached HEADからSDKを公開する。
# 各ゲームは共通storeのcurrent.jsonを参照する。spec/engine-sdk-publication-v1.mdを参照。
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
function Invoke-Git { $o = & git -c "safe.directory=*" -C $taskRoot @args; if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed." }; $o }

$branch = Invoke-Git rev-parse --abbrev-ref HEAD
$detached = $branch -eq 'HEAD'
if ($branch -ne 'engine' -and -not $detached) { throw "Publish only from branch engine or detached HEAD matching origin/engine (current: $branch)." }
if ($detached -and $AllowUnpushed) { throw 'Detached publication does not allow -AllowUnpushed.' }
if (Invoke-Git status --porcelain --untracked-files=no) { throw 'Tracked changes exist. Commit or discard them before publishing.' }
$commit = Invoke-Git rev-parse HEAD
if (-not $AllowUnpushed) {
    Invoke-Git fetch origin engine | Out-Null
    if ((Invoke-Git rev-parse origin/engine) -ne $commit) { throw 'HEAD differs from origin/engine. Push (or pull) first so the published SDK matches a shared commit.' }
}
if (-not $Destination) {
    $common = [IO.Path]::GetFullPath((Invoke-Git rev-parse --git-common-dir), $taskRoot)
    $Destination = Join-Path (Split-Path $common) 'artifacts\engine-sdk'
}
$Destination = [IO.Path]::GetFullPath($Destination)
$id = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + $commit.Substring(0, 7)
$staging = Join-Path $taskRoot "artifacts\engine-sdk-staging\$id"
$build = Join-Path $Destination "builds\$id"
if (Test-Path -LiteralPath $build) { throw "Destination already exists: $build" }
$locksBefore = Invoke-Git ls-files -s -- '*packages*.lock.json'

$builtIn = $taskRoot
if ($VerifiedCandidate) {
    if ($AllowUnpushed) { throw 'Candidate reuse requires a pushed integration.' }
    $candidate = Get-Content -LiteralPath $VerifiedCandidate -Raw | ConvertFrom-Json
    $currentTree = Invoke-Git rev-parse 'HEAD^{tree}'
    $topic = Invoke-Git rev-parse 'HEAD^2'
    if ($candidate.commit -cne $topic -or $candidate.tree -cne $currentTree -or
        (Invoke-Git rev-parse 'HEAD^2^{tree}') -cne $currentTree) {
        throw 'The verified candidate is not the identical tree of the integrated topic. Nothing was published.'
    }
    $builtIn = (Resolve-Path -LiteralPath $candidate.builtIn).Path
    $staging = (Resolve-Path -LiteralPath $candidate.sdk).Path
    $manifestPath = Join-Path $staging 'binary-sdk.json'
    if ((Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json).sourceRevision -cne $topic) {
        throw 'Candidate SDK source revision differs from the integrated topic. Nothing was published.'
    }
    $candidateManifest = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($candidateManifest -cne $candidate.binarySdkJsonSha256) { throw 'Candidate manifest changed. Nothing was published.' }
    Write-Output "Reusing verified SDK for $topic with integrated tree $currentTree"
} else {
    Write-Output "Building SDK for engine $commit$(if ($Browser) { ' (with browser parts)' })"
    $buildArgs = @('sdk', 'build', '--output', $staging)
    if ($Browser) { $buildArgs += '--browser' }
    & pwsh -NoProfile -File (Join-Path $taskRoot 'eng/engine.ps1') @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "SDK build failed (exit $LASTEXITCODE). Nothing was published." }
}
if (-not (Test-Path -LiteralPath (Join-Path $staging 'binary-sdk.json'))) { throw 'SDK build produced no binary-sdk.json. Nothing was published.' }
if (Invoke-Git status --porcelain --untracked-files=no) { throw 'The SDK build changed tracked files (for example lock files). Nothing was published.' }
if ((Invoke-Git ls-files -s -- '*packages*.lock.json' | Out-String) -ne ($locksBefore | Out-String)) { throw 'Lock files changed during the build. Nothing was published.' }

. (Join-Path $PSScriptRoot 'private/binary-sdk-layout.ps1')
$layout = Get-Content -LiteralPath (Join-Path $staging 'binary-sdk.json') -Raw | ConvertFrom-Json
$expectedComponents = if ($layout.browser -eq $false) { 'windows-native' } else { 'web,browser-wasm,windows-native' }
if (($layout.components.name -join ',') -cne $expectedComponents) { throw 'SDK_COMPONENT_PIN: rebuild the candidate with the current exporter.' }
foreach ($pin in $layout.components) {
    $source = Confirm-SdkComponent (Get-SdkComponentStore $staging) $pin
    Install-SdkComponent $source (Join-Path $Destination 'components') $pin
}
$null = New-Item -ItemType Directory -Force (Join-Path $Destination 'builds')
$target = Join-Path $build 'EngineSdk'
$null = New-Item -ItemType Directory -Force $build
Copy-Item -LiteralPath $staging -Destination $target -Recurse -Force
$payload = Get-SdkComponentFiles $target | Where-Object path -CNE 'binary-sdk.json'
$bytes = Join-SdkPayloadFiles $target $payload
Assert-SdkSize $target $bytes $layout.components
$dotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
& $dotnet (Join-Path $target 'tools\generator\Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $target
if ($LASTEXITCODE -ne 0) { throw "Published copy failed --verify-binary-sdk (exit $LASTEXITCODE). current.json was not changed." }

$manifestSha = (Get-FileHash -LiteralPath (Join-Path $target 'binary-sdk.json') -Algorithm SHA256).Hash.ToLowerInvariant()
if ($VerifiedCandidate -and $manifestSha -cne $candidateManifest) { throw 'The copied SDK manifest differs from the verified candidate. current.json was not changed.' }
$record = [ordered]@{
    schemaVersion = 1
    id = $id
    branch = 'engine'
    commit = $commit
    sdk = $target
    binarySdkJsonSha256 = $manifestSha
    publishedAtUtc = [DateTime]::UtcNow.ToString('o')
    builtIn = $builtIn
}
if ($VerifiedCandidate) { $record['candidateCommit'] = $topic; $record['sourceTree'] = $currentTree }
$json = $record | ConvertTo-Json
Set-Content -LiteralPath (Join-Path $build 'publish.json') -Value $json -Encoding utf8
$tmp = Join-Path $Destination ('current.json.' + [Guid]::NewGuid().ToString('N'))
Set-Content -LiteralPath $tmp -Value $json -Encoding utf8
Move-Item -LiteralPath $tmp -Destination (Join-Path $Destination 'current.json') -Force
Add-Content -LiteralPath (Join-Path $Destination 'history.jsonl') -Value ($record | ConvertTo-Json -Compress) -Encoding utf8
if (-not $KeepStaging -and -not $VerifiedCandidate) {
    $resolvedStaging = (Resolve-Path -LiteralPath $staging).Path
    $allowedStaging = [IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/engine-sdk-staging')) + [IO.Path]::DirectorySeparatorChar
    if (-not $resolvedStaging.StartsWith($allowedStaging, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected SDK staging path; no directory was removed.' }
    Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
}
else { Write-Output "Staging retained: $staging" }
Write-Output "Published $id -> $target"
Write-Output "current.json updated: $(Join-Path $Destination 'current.json')"
