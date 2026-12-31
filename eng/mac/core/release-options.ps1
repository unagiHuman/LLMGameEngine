function Get-ReleaseOptions($Words,$Base) {
    $values = @{Project=$Base;Deliver='';Include=@();Target='macos-arm64'}
    $seen = @{}
    for ($i=1; $i -lt $Words.Count; $i++) {
        $word = $Words[$i]
        if ($word -eq '--source') { $word = '-Source' }
        if ($word -in '-Run','-CheckOnly') { $values[$word.Substring(1)] = $true; continue }
        if ($word -notmatch '^-(Project|Deliver|Include|Source|Target|Device|Team)(?::(.+))?$') {
            $reason = switch -Regex ($word) {
                '^-(Sign|NotaryProfile)' { 'local ad hoc signing only. Developer ID and notarization are unavailable.'; break }
                '^-(OutputDirectory|Runtime|NativeAot)' { 'js-three always builds a checked NativeAOT .app. Use -Deliver for its destination.'; break }
                default { 'use engine release [-Project folder] [-Deliver folder] [-Include src/path] [--source folder-or-zip] [-Target ios-arm64 [-Run] [-Device name] [-Team id] [-CheckOnly]]' }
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
    if ($values.Target -cnotin 'macos-arm64','ios-arm64') { throw "SDK_RELEASE_TARGET: $($values.Target). Use macos-arm64 or ios-arm64." }
    if ($values.Target -cne 'ios-arm64' -and ($values.Run -or $values.CheckOnly -or $values.Device -or $values.Team)) { throw 'SDK_RELEASE_ARGUMENT: -Run, -CheckOnly, -Device and -Team belong to -Target ios-arm64' }
    if ($values.Run -and $values.CheckOnly) { throw 'SDK_RELEASE_ARGUMENT: choose -Run or -CheckOnly' }
    if (!$values.Deliver) { $values.Deliver = if ($values.Target -ceq 'ios-arm64') { 'deliverables/ios-arm64' } else { 'deliverables' } }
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
