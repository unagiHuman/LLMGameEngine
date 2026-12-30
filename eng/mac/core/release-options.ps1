function Get-ReleaseOptions($Words,$Base) {
    $values = @{Project=$Base;Deliver='deliverables';Include=@()}
    $seen = @{}
    for ($i=1; $i -lt $Words.Count; $i++) {
        $word = $Words[$i]
        if ($word -eq '--source') { $word = '-Source' }
        if ($word -notmatch '^-(Project|Deliver|Include|Source)(?::(.+))?$') {
            $reason = switch -Regex ($word) {
                '^-(Sign|NotaryProfile)' { 'local ad hoc signing only. Developer ID and notarization are unavailable.'; break }
                '^-(OutputDirectory|Runtime|NativeAot)' { 'js-three always builds a checked NativeAOT .app. Use -Deliver for its destination.'; break }
                default { 'use engine release [-Project folder] [-Deliver folder] [-Include src/path] [--source folder-or-zip]' }
            }
            throw "SDK_RELEASE_ARGUMENT: $word. $reason"
        }
        $key = $Matches[1]
        $v = $Matches[2]
        if (!$v) { $i++; $v = $Words[$i] }
        if (!$v -or $v.StartsWith('-') -or ($seen[$key] -and $key -ne 'Include')) { throw "SDK_RELEASE_ARGUMENT: $word" }
        $seen[$key] = $true
        if ($key -eq 'Include') {
            if ($v -cnotmatch '^src/[^\\:]+$' -or $v.Contains('..')) { throw "SDK_RELEASE_INCLUDE: $v" }
            $values.Include += $v
        } else { $values[$key] = $v }
    }
    $values.Project = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($values.Project,$Base))
    $values.Deliver = [IO.Path]::GetFullPath($values.Deliver,$values.Project)
    if ($values.Source) { $values.Source = [IO.Path]::GetFullPath($values.Source,$Base) }
    return $values
}
function Assert-AppleTools {
    $message = 'SDK_PRODUCT_TOOLS: install Xcode Command Line Tools (xcode-select --install) or select Xcode with a macOS SDK.'
    & /usr/bin/xcode-select -p *> $null
    if ($LASTEXITCODE) { throw $message }
    & /usr/bin/xcrun --find clang *> $null
    if ($LASTEXITCODE) { throw $message }
    & /usr/bin/xcrun --sdk macosx --show-sdk-path *> $null
    if ($LASTEXITCODE) { throw $message }
}
