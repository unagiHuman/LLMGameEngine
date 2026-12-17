#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Type')]
param([Parameter(ParameterSetName='Type')][string]$Type,
    [Parameter(ParameterSetName='Type')][string]$Member,
    [Parameter(Mandatory,ParameterSetName='Category')][string]$Category,
    [Parameter(Mandatory,ParameterSetName='Code')][string]$Code,
    [Parameter(Mandatory,ParameterSetName='ThreeJs')][string]$ThreeJs,
    [Parameter(Mandatory,ParameterSetName='Query')][ValidateLength(1,200)][string]$Query,
    [switch]$Regex,
    [ValidateRange(1,100)][int]$Limit=4,[ValidateRange(1,500)][int]$MaxMembers=40,[switch]$Json)
$ErrorActionPreference='Stop'
if(-not($Type -or $Member -or $Category -or $Code -or $ThreeJs -or $Query)){throw 'API_FIND_QUERY: specify -Query, -Type, -Member, -Category, -Code or -ThreeJs.'}
. (Join-Path $PSScriptRoot 'find-api-query.ps1')
$searchHelp = "Try -Query 'planar reflection', -ThreeJs Reflector, -Code <diagnostic>, or -Type with -Member."
# The coast builder lives on WaterFoamAuthoring, not on a WaterCoastAuthoring type.
# Resolve the common conceptual name to real metadata; never invent a type signature.
if(-not $Regex -and $Type -ieq 'WaterCoastAuthoring'){$Type='WaterFoamAuthoring'}
if($Type -and -not $Regex){$Type=$Type.Replace('+','.')}
$typePattern=$null;$memberPattern=$null
if($Regex){
    try{
        if($Type){$typePattern=[regex]::new($Type,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
        if($Member){$memberPattern=[regex]::new($Member,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
    }catch{throw 'API_FIND_PATTERN: invalid regex; use a literal query without -Regex.'}
}
$mapPath=Join-Path $PSScriptRoot 'docs/api-search/threejs-map.json'
function Get-ThreeJsKey([string]$text){(($text.ToLowerInvariant()) -replace '[\s._]+',' ').Trim()}
function Find-ThreeJsRows([string]$query,[bool]$useRegex=$false){
    if(-not (Test-Path -LiteralPath $mapPath)){return}
    $map=Get-Content -Raw -LiteralPath $mapPath | ConvertFrom-Json
    if($map.schemaVersion -ne 1 -or -not $map.rows){throw [IO.InvalidDataException]::new('Invalid Three.js mapping index.')}
    $pattern=$null
    if($useRegex){try{$pattern=[regex]::new($query,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}catch{throw 'API_FIND_PATTERN: invalid regex; use a literal query without -Regex.'}}
    for($i=0;$i -lt $map.rows.Count;$i++){
        $row=$map.rows[$i]
        $terms=@($row.name)+@($row.searchTerms | Where-Object { $_ })
        $matched=$false
        foreach($term in $terms){
            # '.', '_' and spaces are equivalent: 'ShaderPass uniforms' finds 'ShaderPass.uniforms'.
            if($(if($pattern){$pattern.IsMatch($term)}else{$term.IndexOf($query,[StringComparison]::OrdinalIgnoreCase) -ge 0 -or (Get-ThreeJsKey $term).Contains((Get-ThreeJsKey $query))})){
                $matched=$true
                break
            }
        }
        if($matched){
            [pscustomobject]@{row=$row;path=('docs/threejs-map.md#example-'+($i+1))}
        }
    }
}
$csharpAliases=@{Void='void';Boolean='bool';Char='char';SByte='sbyte';Byte='byte';Int16='short';UInt16='ushort';
    Int32='int';UInt32='uint';Int64='long';UInt64='ulong';Single='float';Double='double';Decimal='decimal';
    String='string';Object='object';IntPtr='nint';UIntPtr='nuint'}
function Format-ApiSignature($entry,[string]$typeName){
    $signature=[string]$entry.signature
    if($entry.kind -eq 'method'){
        $signature=$signature -creplace '^public System\.Void \.ctor(?=\()',('public '+($typeName -creplace '\x60\d+$'))
    }
    # Quoted default values are already C# literals. Shorten only the type syntax.
    [regex]::Replace($signature, '"(?:\\.|[^"\\])*"|''(?:\\.|[^''\\])*''|[^"'' ]+', {
        param($token)
        $value=$token.Value
        if($value[0] -in '"',"'"){return $value}
        $value=$value -creplace '\bSystem\.(Void|Boolean|Char|SByte|Byte|Int16|UInt16|Int32|UInt32|Int64|UInt64|Single|Double|Decimal|String|Object|IntPtr|UIntPtr)\b', {
            $csharpAliases[$_.Groups[1].Value]
        }
        $value=$value -creplace '\b(?:(?:Engine|System)\.(?:[A-Za-z_]\w*\.)*)',''
        $value=$value -creplace '\{(?=\S)','<' -creplace '(?<=\S)\}(?=[^ ]|$)','>'
        $value=$value -creplace ',(?=[A-Za-z_])',', '
        $value
    })
}
if ($Query) {
    if ($Regex) { throw 'API_FIND_QUERY: -Query uses words and identifiers; use -Type or -Member for regular expressions.' }
    $ranked = @(Find-ApiText $Query.Trim() | Sort-Object -Stable @{Expression='score';Descending=$true}, kind, title, path -Unique)
    if (-not $ranked) {
        $suggestions = @(Find-NearbyApiNames $Query)
        $hint = if ($suggestions) { "Try -Type '$($suggestions[0])'. $searchHelp" } else { $searchHelp }
        $empty = [ordered]@{code='API_FIND_EMPTY';query=$Query;matchedResults=0;suggestions=$suggestions;hint=$hint}
        if ($Json) {
            $empty | ConvertTo-Json -Depth 4
        } else {
            Write-Output "API_FIND_EMPTY: $hint"
            foreach ($suggestion in $suggestions) { Write-Output "  Candidate: $suggestion" }
        }
        exit 1
    }
    $shown = @($ranked | Select-Object -First $Limit)
    if ($Json) {
        [ordered]@{query=$Query;matchedResults=$ranked.Count;shownResults=$shown.Count;results=$shown} | ConvertTo-Json -Depth 6
    } else {
        foreach ($item in $shown) {
            Write-Output "$($item.title) [$($item.kind)]"
            Write-Output "  $($item.summary)"
            Write-Output "  See: $($item.path)"
            foreach ($link in $item.related) { Write-Output "  Related: $link" }
        }
        if ($ranked.Count -gt $Limit) { Write-Output "Results shown $($shown.Count)/$($ranked.Count). Use -Limit to expand." }
    }
    return
}
if($ThreeJs){
    $mapped=@(Find-ThreeJsRows $ThreeJs ([bool]$Regex))
    if(-not $Regex){
        # The differences list and the reference answer a named element with the one matching row, not a whole section.
        $items=@(Find-ThreeJsDocItems $ThreeJs)
        $mapped += @($items | ForEach-Object {
            [pscustomobject]@{path=$_.path;row=@{name=$_.title;category=$_.kind;engine=$_.path;difference=$_.text;examplePath=$_.related;noEquivalent=$false}}
        })
        $guides=@()
        if(!$mapped){$guides=@(Find-ApiGuidance $ThreeJs)}
        if($guides){
            $guideRows=@($guides | Sort-Object @{Expression='score';Descending=$true}, title | ForEach-Object {
                $guide=$_
                [pscustomobject]@{path=$guide.path;row=@{
                    name=$guide.title;category='Guide';engine=$guide.path
                    difference=$guide.summary;examplePath=$guide.related;noEquivalent=$false
                }}
            })
            $mapped += $guideRows
        }
    }
    if(-not $mapped){
        $empty=[ordered]@{code='API_FIND_EMPTY';query=$ThreeJs;matchedTypes=0;suggestions=@();hint="No mapping row matched. $searchHelp"}
        if($Json){$empty | ConvertTo-Json -Depth 4}else{Write-Output ('API_FIND_EMPTY: no match. '+$empty.hint)}
        exit 1
    }
    # Keep the existing flat JSON list and apply the limit only after grouping.
    $key=Get-ThreeJsKey $ThreeJs
    $mapped=@($mapped | Sort-Object -Stable @{
        Expression={ if($_.row.engine -clike 'Engine.Three.*' -or $_.path -match '^docs/threejs-(?:differences|reference)\.md'){0}else{1} }
    }, @{
        Expression={
            if($Regex){return 0}
            # Document rows follow the mapping rows of the same scope.
            if($_.row.category -in 'Differences','Reference'){return 3}
            if((Get-ThreeJsKey $_.row.name) -ceq $key){return 0}
            $names=$_.row.name -split ' / '
            if((Get-ThreeJsKey $names[0]) -ceq $key){return 1}
            foreach($term in @($names)+@($_.row.searchTerms)){
                if((Get-ThreeJsKey $term) -ceq $key){return 2}
            }
            if($_.row.category -in 'Guide','Differences','Reference'){return 3}
            return 4
        }
    })
    $result=@(foreach($match in $mapped | Select-Object -First $Limit){
        $row=$match.row
        $paths=@($match.path)
        if($row.examplePath){$paths+=@($row.examplePath)}
        $item=[ordered]@{type=$row.name;category=$row.category;assemblies=@();members=@([ordered]@{kind='mapping';signature=$row.engine;summary=$row.difference});totalMembers=1;truncatedMembers=$false;examples=$paths;diagnostics=@();notes=@($row.difference);engine=$row.engine;difference=$row.difference;examplePath=$match.path;noEquivalent=$row.noEquivalent}
        if($row.plannedGroup){$item['plannedGroup']=$row.plannedGroup}
        $item['scope']=if($row.engine -clike 'Engine.Three.*' -or $match.path -match '^docs/threejs-(?:differences|reference)\.md'){'game-three'}else{'engine'}
        if($item.scope -eq 'game-three' -and $row.example){$item['example']=$row.example}
        $item
    })
    $hint='Use -Limit to show more mapping rows; search the actual engine entry with -Type.'
    if($Json){[ordered]@{matchedTypes=$mapped.Count;shownTypes=$result.Count;truncatedTypes=($mapped.Count -gt $Limit);hint=$hint;types=$result} | ConvertTo-Json -Depth 8;return}
    $scope=''
    foreach($item in $result){
        if($scope -ne $item.scope){
            $scope=$item.scope
            if($scope -eq 'game-three'){Write-Output '--- game-three (ThreeScene.cs) ---'}
            else{Write-Output '--- Lower-level engine APIs and other templates ---'}
        }
        Write-Output ($item.type+' ['+$item.category+']')
        if($item.category -in 'Differences','Reference'){
            Write-Output ('  '+$item.difference)
            Write-Output ('  See: '+$item.engine)
            foreach($path in @($item.examples | Select-Object -Skip 1)){Write-Output ('  Example: '+$path)}
            continue
        }
        Write-Output ('  Engine: '+$item.engine)
        Write-Output ('  Difference: '+$item.difference)
        if($item.example){Write-Output $item.example}
        if($item.plannedGroup){Write-Output ('  Plan: '+$item.plannedGroup)}
        foreach($path in $item.examples){Write-Output ('  Example: '+$path)}
    }
    if($mapped.Count -gt $Limit){Write-Output ('Rows shown '+$result.Count+'/'+$mapped.Count+'; '+$hint)}
    return
}
. (Join-Path $PSScriptRoot 'read-api-index.ps1')
$lookupPath=Join-Path $PSScriptRoot 'docs/api-search/lookup.json'
$diagnostic = if ($Code) { Get-ApiDiagnostics $Code }
$diagnosticGuide = if ($diagnostic) {
    [pscustomobject]@{types=$diagnostic.types;codes=@($diagnostic.code);example=$diagnostic.examples[0];note=$diagnostic.fix}
}
$allTypeNames=$null
if(Test-Path -LiteralPath $lookupPath){
    $lookup=Get-Content -Raw -LiteralPath $lookupPath | ConvertFrom-Json
    if($lookup.schemaVersion -ne 1 -or $lookup.shardCount -ne 256 -or $null -eq $lookup.types -or $null -eq $lookup.guides -or $null -eq $lookup.templatePaths){throw [IO.InvalidDataException]::new('Invalid SDK API search index.')}
    if($Category -eq 'Templates'){if($Json){$lookup.templatePaths | ConvertTo-Json -AsArray}else{$lookup.templatePaths};return}
    $allTypeNames=@($lookup.types | ForEach-Object {$_.type})
    $selectedGuides=@($lookup.guides | Where-Object {$Code -and $Code -cin $_.codes})
    if ($diagnosticGuide) { $selectedGuides += $diagnosticGuide }
    $memberTypes=$null
    if($Member -and -not $Type){
        $memberTypes=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach($item in @(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-search/members.json') | ConvertFrom-Json)){
            foreach($signature in $item.signatures){if($(if($memberPattern){$memberPattern.IsMatch($signature)}else{$signature.IndexOf($Member,[StringComparison]::OrdinalIgnoreCase) -ge 0})){[void]$memberTypes.Add([string]$item.type);break}}
        }
        # An empty result needs the old complete set of member names for typo suggestions.
        if($memberTypes.Count -eq 0){$memberTypes=$null}
    }
    $selectedTypes=@($lookup.types | Where-Object {
        if($Type){if($typePattern){$typePattern.IsMatch($_.type)}else{$_.type.IndexOf($Type,[StringComparison]::OrdinalIgnoreCase) -ge 0}}
        elseif($Member){$null -eq $memberTypes -or $memberTypes.Contains([string]$_.type)}elseif($Category){$_.category -ieq $Category}else{$_.type -cin @($selectedGuides.types)}
    })
    $names=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);foreach($entry in $selectedTypes){[void]$names.Add([string]$entry.type)}
    $rows=[Collections.Generic.List[object]]::new()
    foreach($shard in @($selectedTypes.shard | Sort-Object -Unique)){
        if($shard -isnot [int] -and $shard -isnot [long] -or $shard -lt 0 -or $shard -ge 256){throw [IO.InvalidDataException]::new('Invalid SDK API search shard.')}
        $file=Join-Path $PSScriptRoot ('docs/api-search/entries-{0:D3}.json' -f [int]$shard)
        foreach($entry in (Read-ApiShard $file)){if($names.Contains([string]$entry.type)){$rows.Add($entry)}}
    }
    $index=[pscustomobject]@{entries=$rows.ToArray();guides=$lookup.guides;templatePaths=$lookup.templatePaths}
}else{
    # SDKs predating the split retain the original complete-index path.
    $index=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-index.json') | ConvertFrom-Json
    if($Category -eq 'Templates'){if($Json){$index.templatePaths | ConvertTo-Json -AsArray}else{$index.templatePaths};return}
}
$guides=@($index.guides | Where-Object {$Code -and $Code -cin $_.codes})
if ($diagnosticGuide) { $guides += $diagnosticGuide }
$matches=@($index.entries | Where-Object {
    $typeMatches=if($Type){if($typePattern){$typePattern.IsMatch($_.type)}else{$_.type.IndexOf($Type,[StringComparison]::OrdinalIgnoreCase) -ge 0}}
        elseif($Member){$true}elseif($Category){$_.category -ieq $Category}else{$_.type -cin @($guides.types)}
    $memberMatches=if(-not $Member){$true}elseif($memberPattern){$memberPattern.IsMatch($_.signature)}else{$_.signature.IndexOf($Member,[StringComparison]::OrdinalIgnoreCase) -ge 0}
    $typeMatches -and $memberMatches
})
if($Type -and -not $Regex -and @($matches | Where-Object type -IEQ $Type).Count){$matches=@($matches | Where-Object type -IEQ $Type)}
$groups=@($matches | Group-Object type | Sort-Object @{
    Expression = {
        if ($Type -and !$Regex -and $_.Name -clike 'Engine.Three.*' -and ($_.Name -split '\.')[-1] -ieq $Type) { 0 }
        else { 1 }
    }
}, Name)
if(-not $groups -and -not $diagnostic){
    # Rank actual metadata names, never invented aliases or whole-index output.
    $query=if($Member){$Member}elseif($Type){$Type}elseif($Code){$Code}else{$Category}
    $query=($query -split '\.')[-1]
    $names=if($Member){
        $index.entries | Where-Object {$_.kind -ne 'type' -and (-not $Type -or $_.type.IndexOf($Type,[StringComparison]::OrdinalIgnoreCase) -ge 0)} | ForEach-Object {$_.docId.Substring(2)} | Sort-Object -Unique
    }elseif($null -ne $allTypeNames){$allTypeNames | Sort-Object -Unique}else{$index.entries.type | Sort-Object -Unique}
    $candidates=@(foreach($name in $names){
        $leaf=(($name -split '\(')[0] -split '\.')[-1]
        $distance=Get-NameDistance $query $leaf
        if($distance -le 3){[pscustomobject]@{fullName=$name;distance=$distance}}
    })
    $suggestions=@($candidates | Sort-Object distance,fullName | Select-Object -First 8 -ExpandProperty fullName)
    $empty=[ordered]@{code='API_FIND_EMPTY';query=$query;matchedTypes=0;suggestions=$suggestions;hint="Use a suggested full name or a category: Scene, Camera, Input, UI / Text, Physics, Save / Inspect, Capture / Renderer, Templates. $searchHelp"}
    $mapQuery=if($Member){$Member}else{$Type}
    if($mapQuery -and -not $Regex -and @(Find-ThreeJsRows $mapQuery).Count){
        $escaped=$mapQuery.Replace("'","''")
        $empty.hint += " Three.js mapping: -ThreeJs '$escaped'."
    }
    if($Json){$empty | ConvertTo-Json -Depth 4;exit 1}
    Write-Output ('API_FIND_EMPTY: no match. '+$empty.hint)
    foreach($name in $suggestions){Write-Output ('  Candidate: '+$name)}
    exit 1
}
$result=@(foreach($group in $groups | Select-Object -First $Limit){
    $related=@($index.guides | Where-Object {$group.Name -cin $_.types})
    if ($diagnosticGuide -and $group.Name -cin $diagnosticGuide.types) { $related += $diagnosticGuide }
    $members=@($group.Group | Select-Object kind,signature,summary -Unique)
    [ordered]@{type=$group.Name;category=$group.Group[0].category;
        assemblies=@($group.Group.assembly | Sort-Object -Unique);
        members=@($members | Select-Object -First $MaxMembers);totalMembers=$members.Count;
        truncatedMembers=($members.Count -gt $MaxMembers);
        examples=@($related.example | Sort-Object -Unique);diagnostics=@($related.codes | Sort-Object -Unique);
        notes=@($related.note | Sort-Object -Unique)}
})
$hint='Narrow -Type to a full name and use -Member; -Limit/-MaxMembers explicitly expand bounded output.'
if($Json){
    $response = [ordered]@{matchedTypes=$groups.Count;shownTypes=$result.Count;truncatedTypes=($groups.Count -gt $Limit);hint=$hint;types=$result}
    if ($diagnostic) { $response['diagnostic'] = $diagnostic }
    $response | ConvertTo-Json -Depth 8
    return
}
if($Type -or $Member){
    foreach($group in $groups | Select-Object -First $Limit){
        Write-Output $group.Name
        $typeEntry=$group.Group | Where-Object kind -EQ 'type' | Select-Object -First 1
        if(!$Member -and $typeEntry.summary){Write-Output ('  '+$typeEntry.summary)}
        $matching=$group.Group
        if($Member -and !$Regex){
            $byName=@($matching | Where-Object {
                $name=(($_.docId -split '\(',2)[0] -split '\.')[-1]
                $name.IndexOf($Member,[StringComparison]::OrdinalIgnoreCase) -ge 0
            })
            if($byName.Count){$matching=$byName}
        }
        $members=@($matching | Where-Object {
            $_.kind -ne 'type' -and
            ($Member -or $_.signature -cnotmatch ' (?:Equals|GetHashCode|ToString|Deconstruct|op_Equality|op_Inequality|<Clone>\$)\(') -and
            ($Member -match '(?:get|set|add|remove)_' -or $_.signature -cnotmatch ' (?:get|set|add|remove)_\w+\(')
        } | Select-Object kind,signature -Unique)
        $typeName=($group.Name -split '\.')[-1]
        foreach($entry in $members | Select-Object -First $MaxMembers){
            Write-Output ('  '+(Format-ApiSignature $entry $typeName))
        }
        if($members.Count -gt $MaxMembers){Write-Output ('  Members shown '+$MaxMembers+'/'+$members.Count+'; '+$hint)}
    }
    if($groups.Count -gt $Limit){Write-Output ('Types shown '+$Limit+'/'+$groups.Count+'; '+$hint)}
    return
}
if ($diagnostic) {
    Write-Output "$($diagnostic.code): $($diagnostic.meaning)"
    if($diagnostic.fix -cne $diagnostic.meaning){Write-Output "  Fix: $($diagnostic.fix)"}
    Write-Output "  See: $($diagnostic.path)"
    foreach ($example in $diagnostic.examples) { Write-Output "  Example: $example" }
}
foreach($item in $result){
    Write-Output ($item.type+' ['+$item.category+']')
    foreach($note in $item.notes){Write-Output ('  '+$note)}
    foreach($entry in $item.members){Write-Output ('  '+$entry.signature);if($entry.summary){Write-Output ('    '+$entry.summary)}}
    foreach($example in $item.examples){Write-Output ('  Example: '+$example)}
    if($item.diagnostics.Count){Write-Output ('  Diagnostics: '+($item.diagnostics -join ', '))}
    if($item.truncatedMembers){Write-Output ('  Members shown '+$item.members.Count+'/'+$item.totalMembers+'; '+$hint)}
}
if($groups.Count -gt $Limit){Write-Output ('Types shown '+$result.Count+'/'+$groups.Count+'; '+$hint)}
