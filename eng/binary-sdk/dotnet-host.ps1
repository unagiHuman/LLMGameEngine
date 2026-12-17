#Requires -Version 7.0
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
function Resolve-BinarySdkDotnet {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$SdkRoot,[string]$ExplicitPath)
    $sdk=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $SdkRoot))
    $candidates=[Collections.Generic.List[string]]::new()
    if($PSBoundParameters.ContainsKey('ExplicitPath')){
        if(-not [string]::IsNullOrWhiteSpace($ExplicitPath)){$candidates.Add($ExplicitPath)}
    }else{
        for($ancestor=$sdk;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){
            $candidates.Add((Join-Path $ancestor '.tools/dotnet/dotnet.exe'))
        }
        if($env:DOTNET_ROOT){$candidates.Add((Join-Path $env:DOTNET_ROOT 'dotnet.exe'))}
        $installed=Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue|Select-Object -First 1
        if($installed){$candidates.Add($installed.Source)}
    }
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    foreach($candidate in $candidates){
        try{$hostPath=Resolve-SdkPath $candidate}catch{continue}
        if(-not $seen.Add($hostPath) -or -not [IO.File]::Exists($hostPath)){continue}
        $remaining=[int][Math]::Max(0,30000-$clock.ElapsedMilliseconds)
        if($remaining -eq 0){break}
        $process=[Diagnostics.Process]::new()
        try{
            $process.StartInfo.FileName=$hostPath
            $process.StartInfo.WorkingDirectory=$sdk
            $process.StartInfo.UseShellExecute=$false
            $process.StartInfo.CreateNoWindow=$true
            $process.StartInfo.RedirectStandardOutput=$true
            $process.StartInfo.RedirectStandardError=$true
            $process.StartInfo.ArgumentList.Add('--version')
            if(-not $process.Start()){continue}
            $stdout=$process.StandardOutput.ReadToEndAsync()
            $stderr=$process.StandardError.ReadToEndAsync()
            if(-not $process.WaitForExit($remaining)){
                try{$process.Kill($true)}catch{}
                continue
            }
            $remaining=[int][Math]::Max(0,30000-$clock.ElapsedMilliseconds)
            if($process.ExitCode -eq 0 -and $stdout.Wait($remaining) -and $stdout.Result.Trim() -ceq '10.0.403'){return $hostPath}
        }catch{
            # A missing, incompatible or unavailable host does not prevent trying the next candidate.
        }finally{$process.Dispose()}
    }
    if($PSBoundParameters.ContainsKey('ExplicitPath')){throw 'DISTRIBUTION_DOTNET_INVALID: -Dotnet must identify a working .NET SDK 10.0.403 host.'}
    throw 'No .NET SDK 10.0.403 host found. Install .NET SDK 10.0.403 or pass -Dotnet <dotnet.exe>.'
}
