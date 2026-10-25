#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Type')]
param([Parameter(Mandatory,ParameterSetName='Type')][string]$Type,
    [Parameter(Mandatory,ParameterSetName='Category')][string]$Category,
    [Parameter(Mandatory,ParameterSetName='Code')][string]$Code,
    [ValidateRange(1,100)][int]$Limit=4,[ValidateRange(1,500)][int]$MaxMembers=40,[switch]$Json)
$ErrorActionPreference='Stop'
$index=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'docs/api-index.json') | ConvertFrom-Json
if($Category -eq 'Templates'){
    if($Json){$index.templatePaths | ConvertTo-Json -AsArray}else{$index.templatePaths};return
}
$guides=@($index.guides | Where-Object {$Code -and $Code -cin $_.codes})
$matches=@($index.entries | Where-Object {
    if($Type){$_.type.IndexOf($Type,[StringComparison]::OrdinalIgnoreCase) -ge 0}
    elseif($Category){$_.category -ieq $Category}
    else{$_.type -cin @($guides.types)}
})
if($Type -and @($matches | Where-Object type -IEQ $Type).Count){$matches=@($matches | Where-Object type -IEQ $Type)}
$groups=@($matches | Group-Object type | Sort-Object Name)
if(-not $groups){throw 'API_FIND_EMPTY: no match. Categories: Scene, Camera, Input, UI / Text, Physics, Save / Inspect, Capture / Renderer, Templates. Use a full or partial type name, or a listed exact diagnostic code.'}
$result=@(foreach($group in $groups | Select-Object -First $Limit){
    $related=@($index.guides | Where-Object {$group.Name -cin $_.types})
    $members=@($group.Group | Select-Object kind,signature,summary -Unique)
    [ordered]@{type=$group.Name;category=$group.Group[0].category;
        assemblies=@($group.Group.assembly | Sort-Object -Unique);
        members=@($members | Select-Object -First $MaxMembers);totalMembers=$members.Count;
        examples=@($related.example | Sort-Object -Unique);diagnostics=@($related.codes | Sort-Object -Unique);
        notes=@($related.note | Sort-Object -Unique)}
})
if($Json){[ordered]@{matchedTypes=$groups.Count;shownTypes=$result.Count;types=$result} | ConvertTo-Json -Depth 8;return}
foreach($item in $result){
    Write-Output ($item.type+' ['+$item.category+']')
    foreach($note in $item.notes){Write-Output ('  '+$note)}
    foreach($member in $item.members){Write-Output ('  '+$member.signature);if($member.summary){Write-Output ('    '+$member.summary)}}
    foreach($example in $item.examples){Write-Output ('  Example: '+$example)}
    if($item.diagnostics.Count){Write-Output ('  Diagnostics: '+($item.diagnostics -join ', '))}
    if($item.totalMembers -gt $item.members.Count){Write-Output ('  Members shown '+$item.members.Count+'/'+$item.totalMembers+'; use -MaxMembers or a more specific type.')}
}
if($groups.Count -gt $Limit){Write-Output ('Types shown '+$result.Count+'/'+$groups.Count+': '+(($groups | Select-Object -Skip $Limit -ExpandProperty Name) -join ', ')+'. Narrow -Type or increase -Limit.')}
