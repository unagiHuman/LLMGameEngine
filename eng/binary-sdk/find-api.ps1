#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Type')]
param([Parameter(ParameterSetName='Type')][string]$Type,
    [Parameter(ParameterSetName='Type')][string]$Member,
    [Parameter(Mandatory,ParameterSetName='Category')][string]$Category,
    [Parameter(Mandatory,ParameterSetName='Code')][string]$Code,
    [Parameter(Mandatory,ParameterSetName='ThreeJs')][string]$ThreeJs,
    [switch]$Regex,
    [ValidateRange(1,100)][int]$Limit=4,[ValidateRange(1,500)][int]$MaxMembers=40,[switch]$Json)
$ErrorActionPreference='Stop'
if(-not($Type -or $Member -or $Category -or $Code -or $ThreeJs)){throw 'API_FIND_QUERY: specify -Type, -Member, -Category, -Code or -ThreeJs.'}
# The coast builder lives on WaterFoamAuthoring, not on a WaterCoastAuthoring type.
# Resolve the common conceptual name to real metadata; never invent a type signature.
if(-not $Regex -and $Type -ieq 'WaterCoastAuthoring'){$Type='WaterFoamAuthoring'}
$typePattern=$null;$memberPattern=$null
if($Regex){
    try{
        if($Type){$typePattern=[regex]::new($Type,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
        if($Member){$memberPattern=[regex]::new($Member,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
    }catch{throw 'API_FIND_PATTERN: invalid regex; use a literal query without -Regex.'}
}
$mapPath=Join-Path $PSScriptRoot 'docs/api-search/threejs-map.json'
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
            if($(if($pattern){$pattern.IsMatch($term)}else{$term.IndexOf($query,[StringComparison]::OrdinalIgnoreCase) -ge 0})){
                $matched=$true
                break
            }
        }
        if($matched){
            [pscustomobject]@{row=$row;path=('docs/threejs-map.md#example-'+($i+1))}
        }
    }
}
if($ThreeJs){
    $mapped=@(Find-ThreeJsRows $ThreeJs ([bool]$Regex))
    if(-not $mapped){
        $empty=[ordered]@{code='API_FIND_EMPTY';query=$ThreeJs;matchedTypes=0;suggestions=@();hint='No mapping row matched. Try a shorter Three.js name or search actual SDK types with -Type.'}
        if($Json){$empty | ConvertTo-Json -Depth 4}else{Write-Output ('API_FIND_EMPTY: no match. '+$empty.hint)}
        exit 1
    }
    $result=@(foreach($match in $mapped | Select-Object -First $Limit){
        $row=$match.row
        $paths=@($match.path)
        if($row.examplePath){$paths+=@($row.examplePath)}
        $item=[ordered]@{type=$row.name;category=$row.category;assemblies=@();members=@([ordered]@{kind='mapping';signature=$row.engine;summary=$row.difference});totalMembers=1;truncatedMembers=$false;examples=$paths;diagnostics=@();notes=@($row.difference);engine=$row.engine;difference=$row.difference;examplePath=$match.path;noEquivalent=$row.noEquivalent}
        if($row.plannedGroup){$item['plannedGroup']=$row.plannedGroup}
        $item
    })
    $hint='Use -Limit to show more mapping rows; search the actual engine entry with -Type.'
    if($Json){[ordered]@{matchedTypes=$mapped.Count;shownTypes=$result.Count;truncatedTypes=($mapped.Count -gt $Limit);hint=$hint;types=$result} | ConvertTo-Json -Depth 8;return}
    foreach($item in $result){
        Write-Output ($item.type+' ['+$item.category+']')
        Write-Output ('  Engine: '+$item.engine)
        Write-Output ('  Difference: '+$item.difference)
        if($item.plannedGroup){Write-Output ('  Plan: '+$item.plannedGroup)}
        foreach($path in $item.examples){Write-Output ('  Example: '+$path)}
    }
    if($mapped.Count -gt $Limit){Write-Output ('Rows shown '+$result.Count+'/'+$mapped.Count+'; '+$hint)}
    return
}
$lookupPath=Join-Path $PSScriptRoot 'docs/api-search/lookup.json'
$allTypeNames=$null
if(Test-Path -LiteralPath $lookupPath){
    $lookup=Get-Content -Raw -LiteralPath $lookupPath | ConvertFrom-Json
    if($lookup.schemaVersion -ne 1 -or $lookup.shardCount -ne 256 -or $null -eq $lookup.types -or $null -eq $lookup.guides -or $null -eq $lookup.templatePaths){throw [IO.InvalidDataException]::new('Invalid SDK API search index.')}
    if($Category -eq 'Templates'){if($Json){$lookup.templatePaths | ConvertTo-Json -AsArray}else{$lookup.templatePaths};return}
    $allTypeNames=@($lookup.types | ForEach-Object {$_.type})
    $selectedGuides=@($lookup.guides | Where-Object {$Code -and $Code -cin $_.codes})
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
        foreach($entry in @(Get-Content -Raw -LiteralPath $file | ConvertFrom-Json)){if($names.Contains([string]$entry.type)){$rows.Add($entry)}}
    }
    $index=[pscustomobject]@{entries=$rows.ToArray();guides=$lookup.guides;templatePaths=$lookup.templatePaths}
}else{
    # SDKs predating the split retain the original complete-index path.
    $index=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-index.json') | ConvertFrom-Json
    if($Category -eq 'Templates'){if($Json){$index.templatePaths | ConvertTo-Json -AsArray}else{$index.templatePaths};return}
}
$guides=@($index.guides | Where-Object {$Code -and $Code -cin $_.codes})
$matches=@($index.entries | Where-Object {
    $typeMatches=if($Type){if($typePattern){$typePattern.IsMatch($_.type)}else{$_.type.IndexOf($Type,[StringComparison]::OrdinalIgnoreCase) -ge 0}}
        elseif($Member){$true}elseif($Category){$_.category -ieq $Category}else{$_.type -cin @($guides.types)}
    $memberMatches=if(-not $Member){$true}elseif($memberPattern){$memberPattern.IsMatch($_.signature)}else{$_.signature.IndexOf($Member,[StringComparison]::OrdinalIgnoreCase) -ge 0}
    $typeMatches -and $memberMatches
})
if($Type -and -not $Regex -and @($matches | Where-Object type -IEQ $Type).Count){$matches=@($matches | Where-Object type -IEQ $Type)}
$groups=@($matches | Group-Object type | Sort-Object Name)
if(-not $groups){
    # Rank actual metadata names, never invented aliases or whole-index output.
    function Get-NameDistance([string]$Left,[string]$Right){
        $Left=$Left.ToLowerInvariant();$Right=$Right.ToLowerInvariant()
        if($Left -eq $Right){return 0}
        if($Right.Contains($Left) -or $Left.Contains($Right)){return 1}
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
    $empty=[ordered]@{code='API_FIND_EMPTY';query=$query;matchedTypes=0;suggestions=$suggestions;hint='Use a suggested full name, -Type with -Member, or category: Scene, Camera, Input, UI / Text, Physics, Save / Inspect, Capture / Renderer, Templates.'}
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
    $members=@($group.Group | Select-Object kind,signature,summary -Unique)
    [ordered]@{type=$group.Name;category=$group.Group[0].category;
        assemblies=@($group.Group.assembly | Sort-Object -Unique);
        members=@($members | Select-Object -First $MaxMembers);totalMembers=$members.Count;
        truncatedMembers=($members.Count -gt $MaxMembers);
        examples=@($related.example | Sort-Object -Unique);diagnostics=@($related.codes | Sort-Object -Unique);
        notes=@($related.note | Sort-Object -Unique)}
})
$hint='Narrow -Type to a full name and use -Member; -Limit/-MaxMembers explicitly expand bounded output.'
if($Json){[ordered]@{matchedTypes=$groups.Count;shownTypes=$result.Count;truncatedTypes=($groups.Count -gt $Limit);hint=$hint;types=$result} | ConvertTo-Json -Depth 8;return}
foreach($item in $result){
    Write-Output ($item.type+' ['+$item.category+']')
    foreach($note in $item.notes){Write-Output ('  '+$note)}
    foreach($entry in $item.members){Write-Output ('  '+$entry.signature);if($entry.summary){Write-Output ('    '+$entry.summary)}}
    foreach($example in $item.examples){Write-Output ('  Example: '+$example)}
    if($item.diagnostics.Count){Write-Output ('  Diagnostics: '+($item.diagnostics -join ', '))}
    if($item.truncatedMembers){Write-Output ('  Members shown '+$item.members.Count+'/'+$item.totalMembers+'; '+$hint)}
}
if($groups.Count -gt $Limit){Write-Output ('Types shown '+$result.Count+'/'+$groups.Count+'; '+$hint)}
