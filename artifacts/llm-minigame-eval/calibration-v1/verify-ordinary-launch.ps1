$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CalibrationWindow {
    [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h,uint m,UIntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h,uint m,UIntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,IntPtr p);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a,uint b,bool attach);
}
'@
$all=@()
foreach($id in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')){
    $workspace=Join-Path $root ('artifacts/llm-minigame-workspaces/final-v4/'+$id)
    $public=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
    $state=Get-Content (Join-Path $public.trustedRun 'state.json') -Raw|ConvertFrom-Json
    $result=Get-Content (Join-Path $public.trustedRun 'result.json') -Raw|ConvertFrom-Json
    if($result.status -ne 'passed'){throw 'Complete calibration before ordinary launch.'}
    $product=Join-Path (Split-Path $result.checks.replay.output -Parent) 'game/MiniGame.dll'
    $info=[Diagnostics.ProcessStartInfo]::new($state.dotnet)
    $info.UseShellExecute=$false;$info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
    $info.ArgumentList.Add($product);$info.ArgumentList.Add((Join-Path $state.sdk 'shaders'))
    $process=[Diagnostics.Process]::Start($info)
    try{
        $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        $watch=[Diagnostics.Stopwatch]::StartNew()
        do{
            $process.Refresh();if($process.HasExited){throw 'Ordinary launch exited early.'}
            $handle=$process.MainWindowHandle
            if($handle -eq 0){Start-Sleep -Milliseconds 100}
        }while($handle -eq 0 -and $watch.Elapsed.TotalSeconds -lt 15)
        if($handle -eq 0){throw 'No visible game window.'}
        $own=[CalibrationWindow]::GetCurrentThreadId()
        $other=[CalibrationWindow]::GetWindowThreadProcessId($handle,[IntPtr]::Zero)
        $attached=[CalibrationWindow]::AttachThreadInput($own,$other,$true)
        try{
            $null=[CalibrationWindow]::SetForegroundWindow($handle)
            $null=[CalibrationWindow]::SetFocus($handle)
        }finally{if($attached){$null=[CalibrationWindow]::AttachThreadInput($own,$other,$false)}}
        $keys=switch($id){'m1-collect'{@(0x44)} 'm2-bowling'{@(0x20)} 'm3-platformer'{@(0x57,0x20)} 'm4-wave-defense'{@(0x20)} default{@()}}
        if($id -eq 'm5-bbq'){
            # A visible left steak: projected selection must agree with screen order.
            $point=[IntPtr]((260 -shl 16) -bor 300)
            $null=[CalibrationWindow]::SendMessageW($handle,0x201,[UIntPtr]1,$point)
            $null=[CalibrationWindow]::SendMessageW($handle,0x202,[UIntPtr]0,$point)
            $keys=@(0x20)
        }
        foreach($key in $keys){$null=[CalibrationWindow]::SendMessageW($handle,0x100,[UIntPtr]$key,[IntPtr]::Zero)}
        Start-Sleep -Milliseconds 1600
        foreach($key in $keys){$null=[CalibrationWindow]::SendMessageW($handle,0x101,[UIntPtr]$key,[IntPtr]::Zero)}
        $null=[CalibrationWindow]::PostMessageW($handle,0x10,[UIntPtr]0,[IntPtr]::Zero)
        if(-not $process.WaitForExit(15000)){throw 'Window close timed out.'}
        $text=$stdout.GetAwaiter().GetResult();$errors=$stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $PSScriptRoot ($id+'-ordinary.log')),$text+$errors)
        if($process.ExitCode -ne 0){throw ('Ordinary launch failure: '+$id+' '+$errors)}
        $observed=($text.Trim().Split([char]10)|Select-Object -Last 1)|ConvertFrom-Json
        if($observed.tick -le 0){throw 'Ordinary fixed updates did not advance.'}
        switch($id){
            'm1-collect'{if($observed.collected -lt 1){throw 'Native D input did not collect a coin.'}}
            'm2-bowling'{if($observed.throws -ne 1){throw 'Native Space input did not launch.'}}
            'm3-platformer'{if($observed.positionZ -le 0){throw 'Native W input did not advance.'}}
            'm4-wave-defense'{if($observed.kills -lt 1){throw 'Native held Space did not shoot an enemy.'}}
            'm5-bbq'{if($observed.selected -ne 0){throw 'Clicking left steak did not select left index.'}}
        }
        $all+=@{taskId=$id;exitCode=$process.ExitCode;visibleWindow=$true;nativeInput=$true;state=$observed}
        [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'ordinary-launches.json'),($all|ConvertTo-Json -Depth 10))
        Write-Output ($id+' ordinary native input and close passed')
    }finally{if(-not $process.HasExited){$process.Kill($true);$process.WaitForExit()};$process.Dispose()}
}
