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
$lines.Add('Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.')
$lines.Add('')
$lines.Add('| Three.js | Engine entry | Difference | Example |')
$lines.Add('| --- | --- | --- | --- |')
$category = ''
for ($i = 0; $i -lt $map.rows.Count; $i++) {
    $row = $map.rows[$i]
    if (-not $row.name -or -not $row.engine -or -not $row.difference -or -not $row.example -or -not $row.refs.Count) { throw "Incomplete mapping row $i" }
    if ($row.category -cne $category) { $category = $row.category; $lines.Add("| **$category** | | | |") }
    $number = $i + 1
    $lines.Add(('| `{0}` | `{1}` | {2} | [C#](#example-{3}) |' -f $row.name, $row.engine, $row.difference, $number))
}
$lines.Add('')
for ($i = 0; $i -lt $map.rows.Count; $i++) {
    $row = $map.rows[$i]
    $lines.Add(('## Example {0}' -f ($i + 1)))
    $lines.Add('')
    $lines.Add(('`{0}`' -f $row.name))
    $lines.Add('')
    $lines.Add('```csharp')
    foreach ($line in ($row.example -split "`n")) { $lines.Add($line.TrimEnd("`r")) }
    $lines.Add('```')
    $lines.Add('')
}
$expected = ($lines -join "`n") + "`n"
$path = Join-Path $docs 'threejs-map.md'
if ($Check) {
    if (-not (Test-Path -LiteralPath $path) -or [IO.File]::ReadAllText($path).Replace("`r`n", "`n") -cne $expected) { throw 'Generated Three.js map differs from JSON.' }
} else {
    [IO.File]::WriteAllText($path, $expected, [Text.UTF8Encoding]::new($false))
}
