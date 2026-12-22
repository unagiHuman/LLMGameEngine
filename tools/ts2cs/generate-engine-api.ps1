#Requires -Version 7.0
# Writes engine-api.json: which Engine.Three parameters and members are int, and the enum type of each THREE constant.
# Run it after the public API of Engine.Three changed: pwsh -NoProfile -File generate-engine-api.ps1 -Rendering <folder with Engine.Rendering.dll>
param([Parameter(Mandatory)][string]$Rendering, [string]$Out = (Join-Path $PSScriptRoot 'engine-api.json'))
$ErrorActionPreference = 'Stop'
foreach ($file in Get-ChildItem -LiteralPath $Rendering -Filter 'Engine.*.dll') { [void][Reflection.Assembly]::LoadFrom($file.FullName) }
$assembly = [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'Engine.Rendering' } | Select-Object -First 1
$three = $assembly.GetType('Engine.Three.THREE', $true)
$types = $assembly.GetExportedTypes() | Where-Object { $_.Namespace -eq 'Engine.Three' -and -not $_.IsEnum }
$enums = [Collections.Generic.SortedDictionary[string, string]]::new([StringComparer]::Ordinal)
foreach ($field in $three.GetFields('Public,Static')) { if ($field.FieldType.IsEnum) { $enums[$field.Name] = $field.FieldType.Name } }
# "Type.method/arity": positions that are int in every overload of that arity, so a double argument needs a cast.
$ints = [Collections.Generic.SortedDictionary[string, int[]]]::new([StringComparer]::Ordinal)
foreach ($type in $types) {
    $byArity = @{}
    foreach ($member in @($type.GetConstructors()) + @($type.GetMethods('Public,Instance,Static,DeclaredOnly'))) {
        if ($member.IsSpecialName -and -not $member.IsConstructor) { continue }
        $parameters = $member.GetParameters()
        $required = @($parameters | Where-Object { -not $_.IsOptional }).Count
        $name = $member.IsConstructor ? 'constructor' : $member.Name
        for ($n = $required; $n -le $parameters.Count; $n++) {
            $key = "$($type.Name).$name/$n"
            if (-not $byArity.ContainsKey($key)) { $byArity[$key] = [Collections.Generic.List[object]]::new() }
            $byArity[$key].Add(@($parameters | Select-Object -First $n | ForEach-Object { $_.ParameterType }))
        }
    }
    foreach ($key in $byArity.Keys) {
        $overloads = $byArity[$key]
        $n = [int]($key -split '/')[1]
        $positions = @(for ($i = 0; $i -lt $n; $i++) {
            $at = @($overloads | ForEach-Object { $_[$i] })
            if ($at -contains [int] -and $at -notcontains [double] -and $at -notcontains [float] -and $at -notcontains [Nullable[double]]) { $i }
        })
        if ($positions.Count) { $ints[$key] = [int[]]$positions }
    }
}
# Names of int properties and int results: "1 / target.width" must divide doubles as in JS.
$intMembers = @($types | ForEach-Object {
    $_.GetProperties('Public,Instance,DeclaredOnly') | Where-Object { $_.PropertyType -eq [int] } | ForEach-Object Name
    $_.GetMethods('Public,Instance,DeclaredOnly') | Where-Object { -not $_.IsSpecialName -and $_.ReturnType -eq [int] } | ForEach-Object Name
} | Where-Object { [char]::IsLower($_[0]) } | Sort-Object -Unique -CaseSensitive)
$lines = [Collections.Generic.List[string]]::new()
$lines.Add('{'); $lines.Add('  "enums": {')
$lines.Add((($enums.GetEnumerator() | ForEach-Object { "    `"$($_.Key)`": `"$($_.Value)`"" }) -join ",`n"))
$lines.Add('  },'); $lines.Add('  "ints": {')
$lines.Add((($ints.GetEnumerator() | ForEach-Object { "    `"$($_.Key)`": [$($_.Value -join ', ')]" }) -join ",`n"))
$lines.Add('  },'); $lines.Add('  "intMembers": [' + (($intMembers | ForEach-Object { "`"$_`"" }) -join ', ') + ']'); $lines.Add('}')
[IO.File]::WriteAllText($Out, ($lines -join "`n") + "`n")
"enums=$($enums.Count) ints=$($ints.Count)"
