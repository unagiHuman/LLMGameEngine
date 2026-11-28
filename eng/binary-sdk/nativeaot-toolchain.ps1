function Get-NativeAotVswhere {
    $installer = ${env:ProgramFiles(x86)}
    if ($installer) {
        $path = Join-Path $installer 'Microsoft Visual Studio/Installer/vswhere.exe'
        if ([IO.File]::Exists($path)) { return $path }
    }
    throw 'NATIVEAOT_VSWHERE_MISSING: vswhere.exe is missing from %ProgramFiles(x86)%\Microsoft Visual Studio\Installer. Hint: Install or repair Visual Studio Build Tools with Desktop development with C++ using Visual Studio Installer.'
}

function Add-NativeAotInstallerPath([string]$Vswhere, [string]$ChildPath) {
    $installer = [IO.Path]::GetDirectoryName($Vswhere)
    return $installer + [IO.Path]::PathSeparator + $ChildPath
}
