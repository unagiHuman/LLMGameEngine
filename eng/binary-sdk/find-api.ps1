#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Type')]
param([Parameter(ParameterSetName='Type')][string]$Type,
    [Parameter(ParameterSetName='Type')][string]$Member,
    [Parameter(Mandatory,ParameterSetName='Category')][string]$Category,
    [Parameter(Mandatory,ParameterSetName='Code')][string]$Code,
    [switch]$Regex,
    [ValidateRange(1,100)][int]$Limit=4,[ValidateRange(1,500)][int]$MaxMembers=40,[switch]$Json)
$ErrorActionPreference='Stop'
$index=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-index.json') | ConvertFrom-Json
if(-not($Type -or $Member -or $Category -or $Code)){throw 'API_FIND_QUERY: specify -Type, -Member, -Category or -Code.'}
if($Category -eq 'Templates'){
    if($Json){$index.templatePaths | ConvertTo-Json -AsArray}else{$index.templatePaths};return
}
$typePattern=$null;$memberPattern=$null
if($Regex){
    try{
        if($Type){$typePattern=[regex]::new($Type,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
        if($Member){$memberPattern=[regex]::new($Member,'IgnoreCase',[TimeSpan]::FromMilliseconds(100))}
    }catch{throw 'API_FIND_PATTERN: invalid regex; use a literal query without -Regex.'}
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
    }else{$index.entries.type | Sort-Object -Unique}
    $candidates=@(foreach($name in $names){
        $leaf=(($name -split '\(')[0] -split '\.')[-1]
        $distance=Get-NameDistance $query $leaf
        if($distance -le 3){[pscustomobject]@{fullName=$name;distance=$distance}}
    })
    $suggestions=@($candidates | Sort-Object distance,fullName | Select-Object -First 8 -ExpandProperty fullName)
    $empty=[ordered]@{code='API_FIND_EMPTY';query=$query;matchedTypes=0;suggestions=$suggestions;hint='Use a suggested full name, -Type with -Member, or category: Scene, Camera, Input, UI / Text, Physics, Save / Inspect, Capture / Renderer, Templates.'}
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
    foreach($member in $item.members){Write-Output ('  '+$member.signature);if($member.summary){Write-Output ('    '+$member.summary)}}
    foreach($example in $item.examples){Write-Output ('  Example: '+$example)}
    if($item.diagnostics.Count){Write-Output ('  Diagnostics: '+($item.diagnostics -join ', '))}
    if($item.truncatedMembers){Write-Output ('  Members shown '+$item.members.Count+'/'+$item.totalMembers+'; '+$hint)}
}
if($groups.Count -gt $Limit){Write-Output ('Types shown '+$result.Count+'/'+$groups.Count+'; '+$hint)}
