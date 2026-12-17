function Get-ApiSearchSections([string]$Path) {
    $text = Get-Content -Raw -LiteralPath $Path
    foreach ($section in [regex]::Matches($text, '(?ms)^## (?<title>[^\r\n]+)\r?\n(?<body>.*?)(?=^## |\z)')) {
        [pscustomobject]@{ title = $section.Groups['title'].Value; body = $section.Groups['body'].Value.Trim() }
    }
}

function Get-ApiSearchLinks([string]$Text) {
    foreach ($link in [regex]::Matches($Text, '\]\(\.\./(?<path>examples/[^)]+)\)')) {
        $link.Groups['path'].Value
    }
}

function Get-ApiDiagnostics([string]$Code, [switch]$IncludeTextGuides) {
    $path = 'docs/render-diagnostics.md'
    foreach ($section in Get-ApiSearchSections (Join-Path $PSScriptRoot $path)) {
        $paragraphs = $section.body -split '(?:\r?\n){2,}'
        $meaning = $paragraphs[0]
        $fix = $paragraphs | Where-Object { $_ -clike 'Fix: *' } | Select-Object -First 1
        $api = ($paragraphs | Where-Object { $_ -clike 'API: *' }) -join ' '
        $example = ($paragraphs | Where-Object { $_ -clike 'Example: *' -or $_ -clike 'Examples: *' }) -join ' '
        $codes = $paragraphs | Where-Object { $_ -clike 'Codes: *' } | Select-Object -First 1
        # Shared repair procedures are matched by exact code even during free-text search.
        $values = if ($codes) { $codes.Substring('Codes: '.Length) -split ', ' } else { $section.title }
        if ($codes -or !$IncludeTextGuides) { $values = $values | Where-Object { $_ -ieq $Code } }
        foreach ($value in $values) {
            [ordered]@{
                code = $value
                meaning = $meaning
                fix = if ($fix) { $fix.Substring('Fix: '.Length) } else { $meaning }
                types = @([regex]::Matches($api, '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value })
                examples = @(Get-ApiSearchLinks $example)
                path = $path + '#' + $section.title.ToLowerInvariant().Replace(' ', '-')
            }
        }
    }
}

function ConvertTo-ApiSearchText([string]$Text) {
    $split = $Text -creplace '([A-Z])([A-Z][a-z])', '$1 $2' -creplace '([a-z0-9])([A-Z])', '$1 $2'
    return [regex]::Replace($split.ToLowerInvariant(), '[^\p{L}\p{Nd}]+', ' ').Trim()
}

function Get-ApiSearchScore([string]$Title, [string]$Body, [string[]]$Tags, [int]$ExactAliasBonus = 48) {
    $titleText = ConvertTo-ApiSearchText $Title
    $bodyText = ConvertTo-ApiSearchText $Body
    $tagText = @($Tags | ForEach-Object { ConvertTo-ApiSearchText $_ })
    $score = 0
    foreach ($term in $terms) {
        $word = ' ' + $term + ' '
        if ((' ' + $titleText + ' ').Contains($word)) { $score += 12 }
        elseif ((' ' + ($tagText -join ' ') + ' ').Contains($word)) { $score += 9 }
        elseif ((' ' + $bodyText + ' ').Contains($word)) { $score += 3 }
        else { return 0 }
    }
    if ($normalized -cin $tagText) { $score += $ExactAliasBonus }
    if ($titleText -ceq $normalized) { $score += 56 }
    elseif ((' ' + $titleText + ' ').Contains(' ' + $normalized + ' ')) { $score += 22 }
    if ($terms.Count -gt 1 -and (' ' + $bodyText + ' ').Contains(' ' + $normalized + ' ')) { $score += 12 }
    return $score
}

function New-ApiSearchResult([string]$Kind, [string]$Title, [string]$Path, [string]$Summary,
    [int]$Score, [string[]]$Related = @()) {
    if ($Score -le 0) { return }
    $Summary = [regex]::Replace($Summary, '\s+', ' ').Trim()
    if ($Summary.Length -gt 420) { $Summary = $Summary.Substring(0, 417) + '...' }
    [pscustomobject]@{kind=$Kind; title=$Title; path=$Path; summary=$Summary; related=$Related; score=$Score}
}

function Find-ApiGuidance([string]$Text, [string]$Path='docs/render-performance.md', [switch]$ExactAlias) {
    $normalized = ConvertTo-ApiSearchText $Text
    if (-not $normalized) { return }
    $terms = @($normalized.Split(' ') | Select-Object -Unique)
    foreach ($section in Get-ApiSearchSections (Join-Path $PSScriptRoot $path)) {
        $aliases = [regex]::Match($section.body, '^<!-- Search terms: ([^\r\n]+) -->')
        if (-not $aliases.Success) { continue }
        $tags = $aliases.Groups[1].Value -split ';\s*'
        if ($ExactAlias -and $normalized -cnotin @($tags | ForEach-Object { ConvertTo-ApiSearchText $_ })) { continue }
        $body = $section.body.Substring($aliases.Length).Trim()
        $anchor = $section.title.ToLowerInvariant().Replace(' ', '-')
        $summary = ($body -split '(?:\r?\n){2,}', 2)[0]
        # An explicit guide alias answers a topic before incidental exact API member matches.
        $score = Get-ApiSearchScore $section.title $summary $tags -ExactAliasBonus 104
        New-ApiSearchResult 'guide' $section.title "$path#$anchor" $summary $score @(Get-ApiSearchLinks $body)
    }
}

# One row, bullet or paragraph of the Three.js differences list or reference that names a Three.js identifier.
# -ThreeJs returns these items instead of whole sections.
function Find-ThreeJsDocItems([string]$Name, [int]$Maximum = 3) {
    $names = @($Name.Trim())
    if ($Name -match '\.') { $names += ($Name -split '\.')[-1] }
    $patterns = @($names | Where-Object { $_ } | ForEach-Object {
        $words = $_ -split '\s+' | Where-Object { $_ }
        , @($words | ForEach-Object { [regex]::new('(?<![\w])' + [regex]::Escape($_) + '(?![\w])', 'IgnoreCase') })
    })
    $found = [Collections.Generic.List[object]]::new()
    $order = 0
    foreach ($doc in @(@{ path = 'docs/threejs-differences.md'; kind = 'Differences' }, @{ path = 'docs/threejs-reference.md'; kind = 'Reference' })) {
        $full = Join-Path $PSScriptRoot $doc.path
        if (-not (Test-Path -LiteralPath $full)) { continue }
        foreach ($section in Get-ApiSearchSections $full) {
            $anchor = $section.title.ToLowerInvariant() -replace '[^\p{L}\p{Nd} -]', '' -replace ' ', '-'
            $items = [Collections.Generic.List[object]]::new()
            $paragraph = [Collections.Generic.List[string]]::new()
            $fence = $false
            foreach ($line in ($section.body -split '\r?\n') + '') {
                if ($line -match '^\s*(```|~~~)') { $fence = -not $fence; continue }
                if ($fence -or $line -match '^<!--') { continue }
                $row = [regex]::Match($line, '^\|\s*(?<title>[^|]+?)\s*\|\s*(?<text>.+?)\s*\|\s*$')
                if ($row.Success -or $line -match '^- ' -or -not $line.Trim()) {
                    if ($paragraph.Count) { $items.Add(@{ title = $section.title; text = ($paragraph -join ' ') }); $paragraph.Clear() }
                    if ($row.Success) {
                        $title = $row.Groups['title'].Value.Trim('`')
                        if ($title -notmatch '^-+$' -and $title -cnotin 'Area', 'Addon', 'Diagnostic', 'JavaScript', 'Option') {
                            $items.Add(@{ title = $title; text = $row.Groups['text'].Value })
                        }
                    } elseif ($line -match '^- ') { $items.Add(@{ title = $section.title; text = $line.Substring(2) }) }
                } else { $paragraph.Add($line.Trim()) }
            }
            foreach ($item in $items) {
                $score = 0
                foreach ($words in $patterns) {
                    $all = "$($item.title) $($item.text)"
                    if (@($words | Where-Object { -not $_.IsMatch($all) }).Count) { continue }
                    $code = (@([regex]::Matches($item.text, '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value }) -join ' ')
                    $candidate = if (@($words | Where-Object { -not $_.IsMatch($item.title) }).Count -eq 0) { 3 }
                        elseif (@($words | Where-Object { -not $_.IsMatch($code) }).Count -eq 0) { 2 } else { 1 }
                    if ($words.Count -eq 1 -and $words[0].ToString() -ne $patterns[0][0].ToString()) { $candidate -= 0.5 }
                    $score = [Math]::Max($score, $candidate)
                }
                if ($score -gt 0) {
                    $found.Add([pscustomobject]@{ score = $score; order = $order++; kind = $doc.kind; title = $item.title
                        text = $item.text; path = "$($doc.path)#$anchor"; related = @(Get-ApiSearchLinks $item.text) })
                }
            }
        }
    }
    $found | Sort-Object -Stable @{ Expression = 'score'; Descending = $true }, order | Select-Object -First $Maximum
}

function Find-ApiText([string]$Text) {
    $normalized = ConvertTo-ApiSearchText $Text
    if (-not $normalized) { return }
    $terms = @($normalized.Split(' ') | Select-Object -Unique)
    Find-ApiGuidance $Text
    Find-ApiGuidance $Text 'docs/fast-edit-and-delivery.md'
    Find-ApiGuidance $Text 'docs/threejs-reference.md'
    Find-ApiGuidance $Text 'docs/window-input.md'
    Find-ApiGuidance $Text 'docs/examples-by-purpose.md'
    $diagnostics = @(Get-ApiDiagnostics $Text -IncludeTextGuides)
    foreach ($diagnostic in $diagnostics) {
        $body = $diagnostic.meaning
        if ($diagnostic.fix -cne $body) { $body += ' Fix: ' + $diagnostic.fix }
        $score = if ($Text -ieq $diagnostic.code) { 200 } else {
            Get-ApiSearchScore $diagnostic.code ($body + ' ' + ($diagnostic.types -join ' ')) @()
        }
        New-ApiSearchResult 'diagnostic' $diagnostic.code $diagnostic.path $body $score ($diagnostic.types + $diagnostic.examples)
    }

    $map = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/threejs-map.json') | ConvertFrom-Json
    for ($i = 0; $i -lt $map.rows.Count; $i++) {
        $row = $map.rows[$i]
        $score = Get-ApiSearchScore $row.name ($row.engine + ' ' + $row.difference) $row.searchTerms
        $preferred = $row.engine -clike 'Engine.Three.*' -and (ConvertTo-ApiSearchText $row.name) -ceq $normalized
        $title = if ($preferred) { $row.engine } else { $row.name }
        if ($preferred) { $score += 300 }
        New-ApiSearchResult 'threejs' $title ('docs/threejs-map.md#example-' + ($i + 1)) ($row.engine + ' · ' + $row.difference) $score @($row.examplePath | Where-Object { $_ })
    }

    $purposePath = 'docs/examples-by-purpose.md'
    foreach ($section in Get-ApiSearchSections (Join-Path $PSScriptRoot $purposePath)) {
        $tagLine = [regex]::Match($section.body, '(?m)^Search terms: (.+)\r?$')
        $tags = if ($tagLine.Success) { $tagLine.Groups[1].Value -split ';\s*' } else { @() }
        $body = if ($tagLine.Success) { $section.body.Replace($tagLine.Value, '').Trim() } else { $section.body }
        $score = Get-ApiSearchScore $section.title $body $tags
        $anchor = (ConvertTo-ApiSearchText $section.title).Replace(' ', '-')
        New-ApiSearchResult 'purpose' $section.title ($purposePath + '#' + $anchor) $body $score @(Get-ApiSearchLinks $body)
    }
    # The purpose table also contains entries without standalone sections.
    $purpose = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot $purposePath)
    foreach ($row in [regex]::Matches($purpose, '(?m)^\| (?<title>[^|\r\n]+) \| (?<body>[^\r\n]+)')) {
        $title = $row.Groups['title'].Value
        $body = $row.Groups['body'].Value
        if ($body -match '^---|^Example and principal types|^Available support and limits|\]\(#') { continue }
        $score = Get-ApiSearchScore $title $body @()
        New-ApiSearchResult 'purpose' $title $purposePath $body $score @(Get-ApiSearchLinks $body)
    }

    $examples = Join-Path $PSScriptRoot 'examples'
    foreach ($file in Get-ChildItem -LiteralPath $examples -Filter 'README.md' -Recurse -File) {
        $content = Get-Content -Raw -LiteralPath $file.FullName
        $path = [IO.Path]::GetRelativePath($PSScriptRoot, $file.FullName).Replace('\','/')
        $title = [regex]::Match($content, '(?m)^# ([^\r\n]+)').Groups[1].Value
        $score = Get-ApiSearchScore ($title + ' ' + $file.Directory.Name) $content @()
        if ($score) {
            $paragraph = @($content -split '(?:\r?\n){2,}' | Where-Object { $_ -notmatch '^[#`~|]' } | Select-Object -First 1)
            New-ApiSearchResult 'example' $title $path ($paragraph -join ' ') $score
        }
    }

    $lookup = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/lookup.json') | ConvertFrom-Json
    foreach ($guide in $lookup.guides) {
        foreach ($code in $guide.codes -cmatch '^[A-Z]+(?:_[A-Z0-9]+)+$') {
            if ($code -cin $diagnostics.code) { continue }
            $score = Get-ApiSearchScore $code $guide.note @()
            New-ApiSearchResult 'diagnostic' $code $guide.example $guide.note $score $guide.types
        }
    }

    $identifier = $null
    if ($Text -match '^[a-zA-Z_][a-zA-Z0-9_.]{3,79}$') { $identifier = ($Text -split '\.')[-1] }
    $members = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/members.json') | ConvertFrom-Json
    $memberName = [regex]::new('(?m)^public (?!type )[^\r\n(]*? (?<name>[A-Za-z_][A-Za-z0-9_]*)(?:<[^()\r\n]*>)?(?=\(| \{|$)')
    $apiCandidates = foreach ($group in $members) {
        $leaf = ($group.type -split '\.')[-1]
        $typeScore = Get-ApiSearchScore $leaf '' @()
        if ($identifier -and $leaf -ieq $identifier) { $typeScore += 70 }
        $bestName = $null
        $bestNameScore = 0
        $signatures = $group.signatures -join "`n"
        if ($identifier) {
            $typeScore = [Math]::Max($typeScore, (Get-ApiIdentifierScore $identifier $leaf))
            foreach ($name in $memberName.Matches($signatures).Groups | Where-Object Name -EQ 'name' | Select-Object -ExpandProperty Value -Unique) {
                if ($name -cmatch '^(?:get|set|add|remove)_') { continue }
                $nameScore = Get-ApiIdentifierScore $identifier $name
                if ($nameScore -gt $bestNameScore) { $bestNameScore = $nameScore; $bestName = $name }
            }
        } else {
            $signatureText = ' ' + (ConvertTo-ApiSearchText $signatures) + ' '
            if ($signatureText.Contains(' ' + $normalized + ' ')) { $typeScore = [Math]::Max($typeScore, 14) }
        }
        if ($bestNameScore -gt $typeScore) {
            $qualified = $group.type + '.' + $bestName
            $signature = @($group.signatures | Where-Object { $_ -cmatch (' ' + [regex]::Escape($bestName) + '(?:[<( ]|$)') } | Select-Object -First 1) -join ''
            if ($group.type -clike 'Engine.Three.*' -and $bestName -ieq $identifier) { $bestNameScore += 100 }
            New-ApiSearchResult 'api' $qualified 'docs/api-index.md' $signature $bestNameScore @("find-api.ps1 -Type $($group.type) -Member $bestName")
        } elseif ($typeScore) {
            if ($group.type -clike 'Engine.Three.*' -and $leaf -ieq $identifier) { $typeScore += 100 }
            New-ApiSearchResult 'api' $group.type 'docs/api-index.md' $group.signatures[0] $typeScore @("find-api.ps1 -Type $($group.type)")
        }
    }
    $apiCandidates
}

function Get-ApiIdentifierScore([string]$Requested, [string]$Name) {
    if ($Requested -ieq $Name) { return 105 }
    $left = $Requested.ToLowerInvariant()
    $right = $Name.ToLowerInvariant()
    if ($right.Contains($left)) { return 45 }
    if ($left.Length -lt 6 -or $right.Length -lt 6 -or $right.Length -gt 80) { return 0 }
    $limit = if ($left.Length -ge 11) { 3 } else { 2 }
    $lengthGap = [Math]::Abs($left.Length - $right.Length)
    if ($lengthGap -gt $limit) { return 0 }
    # A shared trigram keeps distance calculations local to plausible identifiers.
    $shared = $false
    for ($i = 0; $i -le $left.Length - 3; $i++) {
        if ($right.Contains($left.Substring($i, 3))) { $shared = $true; break }
    }
    if (-not $shared) { return 0 }
    $distance = Get-NameDistance $left $right -LiteralDistance
    if ($distance -le $limit) {
        $requestedWords = (ConvertTo-ApiSearchText $Requested).Split(' ')
        $nameWords = (ConvertTo-ApiSearchText $Name).Split(' ')
        $suffixBonus = if ($requestedWords.Count -gt 1 -and $nameWords.Count -gt 1 -and $requestedWords[-1] -ceq $nameWords[-1]) { 6 } else { 0 }
        return 34 - 4 * $distance - 2 * $lengthGap + $suffixBonus
    }
    return 0
}

function Find-NearbyApiNames([string]$Text) {
    $leaf = ($Text.Trim() -split '\.')[-1].ToLowerInvariant()
    if ($leaf -notmatch '^[a-z][a-z0-9_]{4,79}$') { return }
    $grams = @(for ($i = 0; $i -le $leaf.Length - 3; $i++) { $leaf.Substring($i, 3) })
    $lookup = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/lookup.json') | ConvertFrom-Json
    $nearby = foreach ($entry in $lookup.types) {
        $name = ($entry.type -split '\.')[-1].ToLowerInvariant()
        $shared = @($grams | Where-Object { $name.Contains($_) }).Count
        $similarity = 2 * $shared / ($grams.Count + [Math]::Max(1, $name.Length - 2))
        if ($shared -ge 2 -and $similarity -ge .45) {
            [pscustomobject]@{type=$entry.type; similarity=$similarity}
        }
    }
    $nearby | Sort-Object @{Expression='similarity';Descending=$true}, type | Select-Object -First 3 -ExpandProperty type
}

function Get-NameDistance([string]$Left,[string]$Right,[switch]$LiteralDistance){
    $Left=$Left.ToLowerInvariant();$Right=$Right.ToLowerInvariant()
    if($Left -eq $Right){return 0}
    if(-not $LiteralDistance -and ($Right.Contains($Left) -or $Left.Contains($Right))){return 1}
    if([Math]::Abs($Left.Length-$Right.Length) -gt 3 -or $Left.Length -gt 80 -or $Right.Length -gt 80){return 999}
    $previous=0..$Right.Length
    for($i=1;$i -le $Left.Length;$i++){
        $current=[int[]]::new($Right.Length+1);$current[0]=$i
        for($j=1;$j -le $Right.Length;$j++){
            $cost=if($Left[$i-1] -eq $Right[$j-1]){0}else{1}
            $current[$j]=[Math]::Min([Math]::Min($current[$j-1]+1,$previous[$j]+1),$previous[$j-1]+$cost)
        }
        $previous=$current
    }
    return $previous[$Right.Length]
}
