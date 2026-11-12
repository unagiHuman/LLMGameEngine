#Requires -Version 7.0
# Failure-only hints are derived from the delivered API index, never generated guesses.
function Get-SdkMemberDistance([string]$Left,[string]$Right) {
    if($Left.Length -gt 80 -or $Right.Length -gt 80){return 999}
    $left=$Left.ToLowerInvariant();$right=$Right.ToLowerInvariant()
    if($left.Contains($right) -or $right.Contains($left)){return 1}
    if([Math]::Abs($left.Length-$right.Length) -gt 2){return 999}
    $previous=0..$right.Length
    for($i=1;$i -le $left.Length;$i++){
        $current=[int[]]::new($right.Length+1);$current[0]=$i
        for($j=1;$j -le $right.Length;$j++){$cost=if($left[$i-1] -eq $right[$j-1]){0}else{1};$current[$j]=[Math]::Min([Math]::Min($current[$j-1]+1,$previous[$j]+1),$previous[$j-1]+$cost)}
        $previous=$current
    }
    return $previous[$right.Length]
}
function Write-SdkCompilerHints([string]$SdkRoot,[string]$CompilerLog,[string[]]$CompilerMessages) {
    if ($PSBoundParameters.ContainsKey('CompilerMessages')) { $messages=$CompilerMessages -join "`n" }
    elseif ($CompilerLog -and [IO.File]::Exists($CompilerLog)) { $messages=[IO.File]::ReadAllText($CompilerLog) }
    else { return }
    $pattern="(?im)error\s+CS(?:1061|0117):\s*['‘](?<type>[^'’\r\n]+)['’][^\r\n]*?['‘](?<member>[^'’\r\n]+)['’]"
    $errors=@([regex]::Matches($messages,$pattern) | Select-Object -First 8)
    if (-not $errors.Count) { return }
    $index=Get-Content -LiteralPath (Join-Path $SdkRoot 'docs/api-index.json') -Raw | ConvertFrom-Json
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($errorMatch in $errors) {
        $receiver=$errorMatch.Groups['type'].Value;$missing=$errorMatch.Groups['member'].Value
        if($receiver -cnotmatch '\A[A-Za-z_][A-Za-z0-9_.]*\z' -or $missing -cnotmatch '\A[A-Za-z_][A-Za-z0-9_]*\z'){continue}
        if(-not $seen.Add($receiver+'.'+$missing)){continue}
        $types=@($index.entries | Where-Object { $_.kind -ceq 'type' -and ($_.type -ceq $receiver -or ($_.type -split '\.')[-1] -ceq $receiver) } | Select-Object -ExpandProperty type -Unique)
        if($types.Count -ne 1){continue}
        $type=$types[0];$prefix='[PMF]:'+([regex]::Escape($type))+'\.(?<name>[A-Za-z_][A-Za-z0-9_]*)'
        $names=@($index.entries | Where-Object { $_.type -ceq $type -and $_.docId -cmatch $prefix } | ForEach-Object {
            $match=[regex]::Match($_.docId,$prefix);if($match.Success){$match.Groups['name'].Value}
        } | Where-Object { $_ -notmatch '^(get_|set_|add_|remove_)' -and $_ -ine $missing } | Sort-Object -Unique)
        $ranked=@(foreach($name in $names){$distance=Get-SdkMemberDistance $missing $name;if($distance -le 2){[pscustomobject]@{name=$name;distance=$distance}}})
        $members=@($ranked | Sort-Object distance,name | Select-Object -First 4 -ExpandProperty name)
        Write-Host "GAME_BUILD_API_HINT: '$receiver.$missing' was not found. Candidate SDK type: $type; confirm the receiver and required semantics."
        if($members.Count){Write-Host ('  Existing SDK member candidates: '+(($members | ForEach-Object { $type+'.'+$_ }) -join ', ')+'.')}
        Write-Host ("  Inspect: pwsh -NoProfile -File `"$SdkRoot/find-api.ps1`" -Type $type -Limit 100 -MaxMembers 500")
        $examples=@($index.guides | Where-Object { $type -cin @($_.types) } | ForEach-Object { $_.example } | Sort-Object -Unique | Where-Object { $_ -and [IO.File]::Exists((Join-Path $SdkRoot (($_ -split '#')[0]))) } | Select-Object -First 3)
        foreach($example in $examples){Write-Host ('  Example: '+$example)}
    }
}
