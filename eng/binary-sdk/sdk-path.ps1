# Resolve at the script boundary, before changing location or starting a child.
# The output may not exist yet. PowerShell and the process can have different CWDs.
function Resolve-SdkPath([string]$Path) {
    if([string]::IsNullOrWhiteSpace($Path)){throw 'SDK_PATH_EMPTY'}
    $provider=$drive=$null
    $full=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path,[ref]$provider,[ref]$drive)
    if($provider.Name -ne 'FileSystem'){throw "SDK_PATH_FILESYSTEM: $Path"}
    return $full
}
