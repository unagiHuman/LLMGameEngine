#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$OutputDirectory,[string]$ComparisonSdk)
$ErrorActionPreference='Stop'
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$Game=[IO.Path]::GetFullPath($Game)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory))|Out-Null
$locator=Get-Item -LiteralPath (Join-Path $Game 'sdk-path.txt')
$resolved=[IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(),$locator.DirectoryName)
if($resolved -ine $SdkRoot){throw 'SDK locator does not resolve to pinned SDK'}
$manifest=Get-Content (Join-Path $Game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
$entry=@($manifest.files | Where-Object path -CEQ 'sdk-path.txt')
if($entry.Count -ne 1 -or $entry[0].sha256 -cne (Get-FileHash $locator.FullName -Algorithm SHA256).Hash.ToLowerInvariant()){throw 'Locator generation receipt mismatch'}
$pwsh=(Get-Command pwsh -CommandType Application).Source
$cases=@(
    @{name='type-typo';arguments=@('-Type','UiDocumnt','-Json');exit=1},
    @{name='member-typo';arguments=@('-Type','UiDocument','-Member','AddImge','-Json');exit=1},
    @{name='bounded';arguments=@('-Type','.*','-Regex','-Limit','2','-MaxMembers','3','-Json');exit=0})
foreach($case in $cases){
    $arguments=$case.arguments
    $raw=(& $pwsh -NoProfile -File (Join-Path $SdkRoot 'find-api.ps1') @arguments) -join [Environment]::NewLine
    if($LASTEXITCODE -ne $case.exit){throw ('Search exit: '+$case.name)}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($case.name+'.json')),$raw)
    $value=$raw|ConvertFrom-Json
    if($case.exit){
        if($value.code -cne 'API_FIND_EMPTY' -or -not $value.suggestions.Count -or $value.suggestions.Count -gt 8){throw ('Search suggestions: '+$case.name)}
    }elseif($value.shownTypes -ne 2 -or -not $value.truncatedTypes -or @($value.types | Where-Object {$_.members.Count -gt 3}).Count){throw 'Unbounded regex result'}
}
. (Join-Path $PSScriptRoot 'binary-sdk/read-api-index.ps1')
$index=Read-ApiIndex $SdkRoot
$api=Join-Path $SdkRoot 'find-api.ps1'
$plain=(& $pwsh -NoProfile -File $api -Type Engine.Rendering.UiCanvas) -join "`n"
$json=(& $pwsh -NoProfile -File $api -Type Engine.Rendering.UiCanvas -Json) -join "`n" | ConvertFrom-Json
$indexed=@($index.entries | Where-Object type -CEQ $json.types[0].type | Select-Object -ExpandProperty signature)
foreach($entry in $json.types[0].members){
    if(-not $entry.signature -or $entry.signature -cnotin $indexed){throw 'Missing indexed JSON signature'}
}
$member=(& $pwsh -NoProfile -File $api -Type Engine.Rendering.UiCanvas -Member AddPanel) -join "`n"
if(-not $plain.Contains('AddPanel(') -or -not $member.Contains('AddPanel(') -or $member.Length -ge $plain.Length -or
    $member -match '(?m)^\s+(Example|Diagnostics):'){throw 'UiCanvas short signature regression'}
$typo=Get-Content (Join-Path $OutputDirectory 'type-typo.json') -Raw | ConvertFrom-Json
foreach($name in $typo.suggestions){if($name -cnotin $index.entries.type){throw 'Invented API candidate'}}
$retry=(& $pwsh -NoProfile -File $api -Type $typo.suggestions[0] -Json) -join [Environment]::NewLine | ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $retry.matchedTypes -ne 1){throw 'Type candidate did not converge'}
$memberTypo=Get-Content (Join-Path $OutputDirectory 'member-typo.json') -Raw|ConvertFrom-Json
foreach($name in $memberTypo.suggestions){if(('M:'+$name) -cnotin $index.entries.docId){throw 'Invented member candidate'}}
$memberName=($memberTypo.suggestions[0] -split '\(')[0]
$split=$memberName.LastIndexOf('.')
$retry=(& $pwsh -NoProfile -File $api -Type $memberName.Substring(0,$split) -Member $memberName.Substring($split+1) -Json) -join [Environment]::NewLine | ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $retry.matchedTypes -ne 1 -or -not $retry.types[0].members.Count){throw 'Member candidate did not converge'}
if($ComparisonSdk){
    $oldApi=Join-Path $ComparisonSdk 'find-api.ps1'
    $oldPlain=(& $pwsh -NoProfile -File $oldApi -Type Engine.Rendering.UiCanvas) -join [Environment]::NewLine
    $oldJson=(& $pwsh -NoProfile -File $oldApi -Type Engine.Rendering.UiCanvas -Json) -join [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'comparison-plain.txt'),$oldPlain)
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'comparison.json'),$oldJson)
    $expected=$oldJson|ConvertFrom-Json
    if(($expected.types[0].members.signature -join '|') -cne ($json.types[0].members.signature -join '|')){
        throw 'Third-round JSON signature comparison mismatch'
    }
}
'PASS: locator/manifest from unrelated working directory, actual typo candidates and bounded regex.' | Set-Content (Join-Path $OutputDirectory 'checks.log')
Get-Content (Join-Path $OutputDirectory 'checks.log')
