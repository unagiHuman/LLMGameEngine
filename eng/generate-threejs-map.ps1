#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$docs = Join-Path $PSScriptRoot 'binary-sdk/docs'
$map = Get-Content -Raw -LiteralPath (Join-Path $docs 'api-search/threejs-map.json') | ConvertFrom-Json
if ($map.schemaVersion -ne 1 -or -not $map.rows.Count) { throw 'Invalid Three.js mapping source.' }
$lines = [Collections.Generic.List[string]]::new()
$lines.Add('# Three.js concepts and the public engine API')
$lines.Add('')
$lines.Add('If you already use Three.js, start with [Three.js differences](threejs-differences.md), the [reference](threejs-reference.md) and the `game-three` template.')
$lines.Add('')
$lines.Add('Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.')
$lines.Add('')
foreach ($scope in 'game-three','Lower-level engine APIs and other templates') {
    $lines.Add("## $scope")
    $lines.Add('')
    $lines.Add('| Three.js | Engine entry | Difference | Example |')
    $lines.Add('| --- | --- | --- | --- |')
    $category = ''
    for ($i = 0; $i -lt $map.rows.Count; $i++) {
        $row = $map.rows[$i]
        if (($row.engine -clike 'Engine.Three.*') -ne ($scope -eq 'game-three')) { continue }
        if (-not $row.name -or -not $row.engine -or -not $row.difference) { throw "Incomplete mapping row $i" }
        if ($row.engine -ceq '無し') {
            if (-not $row.noEquivalent -or $row.plannedGroup -cnotmatch '^G(?:[1-9]|10)$') { throw "Incomplete unavailable mapping row $i" }
        } elseif (-not $row.example -or -not $row.refs.Count) { throw "Incomplete mapping row $i" }
        if ($row.category -cne $category) { $category = $row.category; $lines.Add("| **$category** | | | |") }
        $number = $i + 1
        $difference = if ($row.plannedGroup) { "$($row.difference) 計画 $($row.plannedGroup)。" } else { $row.difference }
        $label = if ($row.example) { 'C#' } else { '詳細' }
        $lines.Add(('| `{0}` | `{1}` | {2} | [{3}](#example-{4}) |' -f $row.name, $row.engine, $difference, $label, $number))
    }
    $lines.Add('')
}
for ($i = 0; $i -lt $map.rows.Count; $i++) {
    $row = $map.rows[$i]
    $lines.Add(('## Example {0}' -f ($i + 1)))
    $lines.Add('')
    $lines.Add(('`{0}`' -f $row.name))
    $lines.Add('')
    if ($row.engine -ceq '無し') {
        $lines.Add("無し。$($row.difference) 計画 $($row.plannedGroup)。")
        $lines.Add('')
    }
    if ($row.examplePath) {
        $lines.Add("[ゲーム側の作例](../$($row.examplePath))")
        $lines.Add('')
    }
    if ($row.example) {
        $lines.Add('```csharp')
        foreach ($line in ($row.example -split "`n")) { $lines.Add($line.TrimEnd("`r")) }
        $lines.Add('```')
        $lines.Add('')
    }
}
$expected = ($lines -join "`n") + "`n"
$path = Join-Path $docs 'threejs-map.md'
if ($Check) {
    if (-not (Test-Path -LiteralPath $path) -or [IO.File]::ReadAllText($path).Replace("`r`n", "`n") -cne $expected) { throw 'Generated Three.js map differs from JSON.' }
} else {
    [IO.File]::WriteAllText($path, $expected, [Text.UTF8Encoding]::new($false))
}
