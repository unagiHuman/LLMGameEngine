#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
# 公開制御をローカルの隔離Git repositoryで確認する。本番current.jsonは変更しない。
# fixtureのBuild入口は既存SDKをコピーし、コピー後の検証には実generatorを使う。
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
$taskSdk = [IO.Path]::GetFullPath($SdkDirectory)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'workspace内の新しい確認先を指定してください。' }
if (-not (Test-Path -LiteralPath (Join-Path $taskSdk 'binary-sdk.json'))) { throw '検証済みSDKを指定してください。' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskRepo = Join-Path $taskOutput 'source'
$taskRemote = Join-Path $taskOutput 'origin.git'
$taskStore = Join-Path $taskOutput 'store'
$taskChecks = [Collections.Generic.List[object]]::new()
function Invoke-FixtureGit {
    $taskResult = & git -c 'safe.directory=*' -C $taskRepo @args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "確認用Git失敗: $taskResult" }
    $taskResult | Out-String
}
function Invoke-PublicationCase([string]$Name, [string]$Rejection = '', [string[]]$Options = @()) {
    $taskCurrent = Join-Path $taskStore 'current.json'
    $taskBefore = if (Test-Path -LiteralPath $taskCurrent) { (Get-FileHash -LiteralPath $taskCurrent).Hash } else { '' }
    & pwsh -NoProfile -File (Join-Path $taskRepo 'eng/publish-engine-sdk.ps1') -Destination $taskStore @Options *> (Join-Path $taskOutput ($Name + '.log'))
    $taskCode = $LASTEXITCODE
    if ($Rejection) {
        $taskLog = Get-Content -LiteralPath (Join-Path $taskOutput ($Name + '.log')) -Raw
        if ($taskCode -eq 0 -or -not $taskLog.Contains($Rejection)) { throw "想定した拒否ではありません: $Name" }
        $taskAfter = if (Test-Path -LiteralPath $taskCurrent) { (Get-FileHash -LiteralPath $taskCurrent).Hash } else { '' }
        if ($taskAfter -cne $taskBefore) { throw "拒否後にcurrent.jsonが変化: $Name" }
    } else {
        if ($taskCode -ne 0) { throw "公開確認失敗: $Name" }
        $taskRecord = Get-Content -LiteralPath $taskCurrent -Raw | ConvertFrom-Json
        $taskHead = (Invoke-FixtureGit rev-parse HEAD).Trim()
        if ($taskRecord.branch -cne 'engine' -or $taskRecord.commit -cne $taskHead -or $taskRecord.builtIn -cne $taskRepo) { throw "公開記録が不正: $Name" }
        if ((Get-FileHash -LiteralPath (Join-Path $taskRecord.sdk 'binary-sdk.json')).Hash.ToLowerInvariant() -cne $taskRecord.binarySdkJsonSha256) { throw 'manifest hash不一致。' }
    }
    $taskChecks.Add([ordered]@{name=$Name;passed=$true;exitCode=$taskCode})
}
$taskPreviousSdk = $env:ENGINE_PUBLICATION_TEST_SDK
$taskPreviousStore = $env:ENGINE_PUBLICATION_TEST_STORE
try {
    $null = New-Item -ItemType Directory -Path (Join-Path $taskRepo 'eng') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $taskRepo '.tools')
    $null = New-Item -ItemType Junction -Path (Join-Path $taskRepo '.tools/dotnet') -Target (Join-Path $taskRoot '.tools/dotnet')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'publish-engine-sdk.ps1') -Destination (Join-Path $taskRepo 'eng/publish-engine-sdk.ps1')
    # The publisher now verifies and installs a sibling content-addressed component store.
    foreach ($file in 'private/binary-sdk-layout.ps1','binary-sdk/sdk-components.ps1') {
        $target = Join-Path $taskRepo "eng/$file"
        $null = New-Item -ItemType Directory -Path (Split-Path $target) -Force
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $target
    }
    . (Join-Path $PSScriptRoot 'private/binary-sdk-layout.ps1')
    $env:ENGINE_PUBLICATION_TEST_STORE = Get-SdkComponentStore $taskSdk
    @'
$ErrorActionPreference = 'Stop'
if (($args -join '|') -notlike 'sdk|build|--output|*') { throw '確認用Build引数が不正。' }
Copy-Item -LiteralPath $env:ENGINE_PUBLICATION_TEST_SDK -Destination $args[3] -Recurse
. (Join-Path $PSScriptRoot 'private/binary-sdk-layout.ps1')
foreach ($pin in (Get-Content -LiteralPath (Join-Path $args[3] 'binary-sdk.json') -Raw | ConvertFrom-Json).components) {
    $source = Confirm-SdkComponent $env:ENGINE_PUBLICATION_TEST_STORE $pin
    Install-SdkComponent $source (Get-SdkComponentStore $args[3]) $pin
}
'@ | Set-Content -LiteralPath (Join-Path $taskRepo 'eng/engine.ps1') -Encoding utf8
    '.tools/' | Set-Content -LiteralPath (Join-Path $taskRepo '.gitignore')
    'artifacts/' | Add-Content -LiteralPath (Join-Path $taskRepo '.gitignore')
    '{}' | Set-Content -LiteralPath (Join-Path $taskRepo 'packages.test.lock.json')
    $env:ENGINE_PUBLICATION_TEST_SDK = $taskSdk
    Invoke-FixtureGit init -b engine | Out-Null
    Invoke-FixtureGit config user.name '公開制御テスト' | Out-Null
    Invoke-FixtureGit config user.email 'publication-test@example.invalid' | Out-Null
    Invoke-FixtureGit init --bare $taskRemote | Out-Null
    Invoke-FixtureGit add . | Out-Null
    Invoke-FixtureGit commit -m '公開制御の確認用保存点' | Out-Null
    Invoke-FixtureGit remote add origin $taskRemote | Out-Null
    Invoke-FixtureGit push origin engine | Out-Null
    Invoke-FixtureGit checkout --detach HEAD | Out-Null
    Invoke-PublicationCase 'detached一致'
    Invoke-PublicationCase 'detached未push許可拒否' 'Detached publication does not allow -AllowUnpushed.' @('-AllowUnpushed')
    Add-Content -LiteralPath (Join-Path $taskRepo 'packages.test.lock.json') -Value ' '
    Invoke-PublicationCase '追跡変更拒否' 'Tracked changes exist.'
    Invoke-FixtureGit restore packages.test.lock.json | Out-Null
    Invoke-FixtureGit commit --allow-empty -m 'originと異なる確認用保存点' | Out-Null
    Invoke-PublicationCase 'detached不一致拒否' 'HEAD differs from origin/engine.'
    Invoke-FixtureGit checkout -b other | Out-Null
    Invoke-PublicationCase '他ブランチ拒否' 'Publish only from branch engine or detached HEAD'
    Invoke-FixtureGit checkout engine | Out-Null
    Invoke-PublicationCase 'engine互換'
    Invoke-FixtureGit commit --allow-empty -m 'engineの未push互換確認' | Out-Null
    Invoke-PublicationCase 'engine未push許可互換' '' @('-AllowUnpushed')
} finally {
    $env:ENGINE_PUBLICATION_TEST_SDK = $taskPreviousSdk
    $env:ENGINE_PUBLICATION_TEST_STORE = $taskPreviousStore
    [ordered]@{checks=$taskChecks.ToArray();scope='ローカルGit・既存SDKコピーfixtureによる公開制御。実SDKのSource Buildと本番公開は別途実行。'} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
Write-Output ("公開制御の確認成功: $($taskChecks.Count)条件")
