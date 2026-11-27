#Requires -Version 7.0
[CmdletBinding()]
param([string]$SdkRoot = $PSScriptRoot, [switch]$Baseline)

$ErrorActionPreference = 'Stop'
$questions = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/relevance-questions.json') | ConvertFrom-Json
$SdkRoot = (Resolve-Path -LiteralPath $SdkRoot).Path
$find = Join-Path $SdkRoot 'find-api.ps1'

function Read-FindResult([hashtable]$Arguments) {
    $LASTEXITCODE = 0
    $result = (& $find @Arguments -Limit 3 -MaxMembers 8 -Json) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1) { throw "find-api failed: $LASTEXITCODE" }
    $result | ConvertFrom-Json
}

$scores = foreach ($question in $questions.questions) {
    $exitCode = 0
    if ($Baseline) {
        $arguments = @{ $question.baselineMode = $question.baselineTerm }
        $response = Read-FindResult $arguments
        if ($response.code -eq 'API_FIND_EMPTY') { $exitCode = 1 }
        $results = @($response.types | Where-Object { $_ } | ForEach-Object {
            [pscustomobject]@{
                title = $_.type
                evidence = @($_.type) + @($_.members.signature) + @($_.members.summary) + @($_.notes) + @($_.examples)
            }
        })
        if ($results.Count -lt 3) {
            $results += @($response.suggestions | Select-Object -First (3 - $results.Count) | ForEach-Object {
                [pscustomobject]@{ title = $_; evidence = @($_) }
            })
        }
        if ($results.Count -lt 3) {
            # Replay the old SDK with a literal grep fallback, using the first result per file.
            Push-Location -LiteralPath $SdkRoot
            try {
                $lines = @(& rg --no-config --color never --no-heading -i -n -m 1 -F -g '*.md' -- $question.query docs examples)
                if ($LASTEXITCODE -gt 1) { throw "Baseline rg failed: $LASTEXITCODE" }
            } finally { Pop-Location }
            $results += @($lines | Sort-Object -CaseSensitive | Select-Object -First (3 - $results.Count) | ForEach-Object {
                [pscustomobject]@{ title = $_.Replace('\','/'); evidence = @($_.Replace('\','/')) }
            })
        }
    } else {
        $response = Read-FindResult @{ Query = $question.query }
        if ($response.code -eq 'API_FIND_EMPTY') { $exitCode = 1 }
        $results = @($response.results | Where-Object { $_ } | ForEach-Object {
            [pscustomobject]@{
                title = "$($_.title) [$($_.path)]"
                evidence = @($_.title, $_.path, $_.summary) + @($_.related)
            }
        })
    }
    $rank = 0
    $additionalRank = 0
    for ($i = 0; $i -lt $results.Count; $i++) {
        $evidence = $results[$i].evidence -join ' '
        if (!$rank -and @($question.accept | Where-Object { $evidence.Contains($_, [StringComparison]::OrdinalIgnoreCase) }).Count) {
            $rank = $i + 1
        }
        if (!$additionalRank -and $question.additionalAccept -and
            @($question.additionalAccept | Where-Object { $evidence.Contains($_, [StringComparison]::OrdinalIgnoreCase) }).Count) {
            $additionalRank = $i + 1
        }
    }
    $score = [ordered]@{query=$question.query; answer=$question.answer; rank=$rank; exitCode=$exitCode; results=@($results.title)}
    if ($question.additionalAccept) { $score.additionalRank = $additionalRank }
    $score
}
$hits = @($scores | Where-Object rank -GT 0).Count
$additionalTotal = @($questions.questions | Where-Object additionalAccept).Count
$additionalHits = @($scores | Where-Object additionalRank -GT 0).Count
[ordered]@{schemaVersion=1; baseline=[bool]$Baseline; hits=$hits; total=$scores.Count;
    additionalHits=$additionalHits; additionalTotal=$additionalTotal; questions=@($scores)} | ConvertTo-Json -Depth 6
if (-not $Baseline -and $hits -ne $scores.Count) { throw "SDK search relevance: $hits/$($scores.Count) correct answers in the top three." }
if (-not $Baseline -and $additionalHits -ne $additionalTotal) {
    throw "SDK search relevance: $additionalHits/$additionalTotal additional answers in the top three."
}
if (-not $Baseline) {
    foreach ($question in $questions.questions | Where-Object baselineMode -EQ 'Code') {
        $diagnostic = (Read-FindResult @{ Code = $question.query }).diagnostic
        if ($diagnostic.code -cne $question.query -or -not $diagnostic.meaning -or -not $diagnostic.fix -or
            -not $diagnostic.types.Count -or -not $diagnostic.examples.Count) {
            throw "SDK search diagnostic guidance is incomplete for $($question.query)."
        }
        foreach ($path in @($diagnostic.path) + $diagnostic.examples) {
            if (-not (Test-Path -LiteralPath (Join-Path $SdkRoot ($path -split '#', 2)[0]) -PathType Leaf)) {
                throw "SDK search diagnostic file is missing: $path"
            }
        }
    }
    $empty = Read-FindResult @{ Query = '???' }
    if ($empty.code -ne 'API_FIND_EMPTY' -or $empty.hint -notmatch '-ThreeJs' -or $empty.hint -notmatch '-Code') {
        throw 'SDK search empty result is missing search entry points.'
    }
}
