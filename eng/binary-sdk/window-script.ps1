# Shared, bounded Win32 input adapter for run-game -Script. Times are relative to window readiness.
function Read-WindowInputScript([string]$Path) {
    $value=Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if($value.schemaVersion -ne 1 -or @($value.events).Count -gt 512 -or @($value.events).Count -lt 1){throw 'GAME_SCRIPT_SCHEMA: schemaVersion=1 and 1..512 events required.'}
    $previous=-1
    foreach($event in $value.events){
        if($event.atMs -isnot [long] -and $event.atMs -isnot [int] -or $event.atMs -lt 0 -or $event.atMs -lt $previous -or $event.atMs -gt 60000){throw 'GAME_SCRIPT_TIME: sorted integer atMs within 0..60000 required.'}
        $previous=$event.atMs
        if($event.kind -ceq 'key'){
            if($event.key -cnotmatch '^[a-z0-9]$|^(space|enter|escape|left|up|right|down|shift|control|alt|tab)$' -or $event.down -isnot [bool]){throw 'GAME_SCRIPT_KEY: semantic key and Boolean down required.'}
        }elseif($event.kind -cin @('pointerMove','pointerDown','pointerUp')){
            if($event.x -isnot [long] -and $event.x -isnot [int] -or $event.y -isnot [long] -and $event.y -isnot [int] -or $event.x -lt 0 -or $event.x -gt 32767 -or $event.y -lt 0 -or $event.y -gt 32767){throw 'GAME_SCRIPT_POINTER: client pixel integer x/y within 0..32767 required.'}
            if($event.kind -cne 'pointerMove' -and $event.button -cnotin @('left','right','middle')){throw 'GAME_SCRIPT_BUTTON'}
        }else{throw 'GAME_SCRIPT_KIND'}
    }
    return $value
}
function Invoke-WindowInputScript($Process,$InputScript,[string]$Gate) {
    if(-not $IsWindows){throw 'GAME_SCRIPT_WINDOWS_ONLY'}
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class GameScriptNative {
 public delegate bool EnumProc(IntPtr h,IntPtr p);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p,IntPtr l);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a,uint b,bool attach);
 [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h,uint m,UIntPtr w,IntPtr l,uint flags,uint timeout,out UIntPtr result);
 public static IntPtr[] Find(int id) {var found=new List<IntPtr>(); EnumWindows((h,p)=>{GetWindowThreadProcessId(h,out uint pid);if(pid==id && IsWindowVisible(h))found.Add(h);return true;},IntPtr.Zero);return found.ToArray();}
 public static void Focus(IntPtr h) { uint own=GetCurrentThreadId(), other=GetWindowThreadProcessId(h,out _);bool attached=other!=0&&other!=own&&AttachThreadInput(own,other,true);try{SetForegroundWindow(h);SetFocus(h);}finally{if(attached)AttachThreadInput(own,other,false);} }
 public static void Send(IntPtr h,uint m,uint w,int l) {if(SendMessageTimeoutW(h,m,(UIntPtr)w,(IntPtr)l,2,2000,out _)==IntPtr.Zero)throw new InvalidOperationException("GAME_SCRIPT_SEND_TIMEOUT");}
}
'@
    $watch=[Diagnostics.Stopwatch]::StartNew();$handle=0
    while($watch.Elapsed.TotalSeconds -lt 30){
        if($Process.HasExited){throw 'GAME_SCRIPT_EARLY_EXIT: no live window.'}
        $found=@([GameScriptNative]::Find($Process.Id))
        if($found.Count -gt 1){throw 'GAME_SCRIPT_WINDOW_AMBIGUOUS: expected one visible window.'}
        if($found.Count -eq 1 -and (Test-Path -LiteralPath ($Gate+'.ready'))){$handle=$found[0];break}
        Start-Sleep -Milliseconds 20
    }
    if(-not $handle){throw 'GAME_SCRIPT_WINDOW_TIMEOUT: 30 seconds.'}
    [GameScriptNative]::Focus($handle)
    $clock=[Diagnostics.Stopwatch]::StartNew();$events=@();$buttons=0;$held=@{}
    try{
        foreach($event in $InputScript.events){
            while($clock.Elapsed.TotalMilliseconds -lt $event.atMs){if($Process.HasExited){throw 'GAME_SCRIPT_EARLY_EXIT'};Start-Sleep -Milliseconds 5}
            if($event.kind -ceq 'key'){
                $names=@{space=32;enter=13;escape=27;left=37;up=38;right=39;down=40;shift=16;control=17;alt=18;tab=9}
                $key=if($event.key.Length -eq 1){[int][char]$event.key.ToUpperInvariant()}else{$names[$event.key]}
                [GameScriptNative]::Send($handle,$(if($event.down){0x100}else{0x101}),$key,0)
                if($event.down){$held[$key]=$true}else{$held.Remove($key)}
            }else{
                $message=0x200;$bit=0
                if($event.kind -cne 'pointerMove'){
                    $pair=switch($event.button){left{@(0x201,1)}right{@(0x204,2)}middle{@(0x207,16)}}
                    $message=$pair[0];$bit=$pair[1]
                    if($event.kind -ceq 'pointerUp'){$message++;$buttons=$buttons -band (-bnot $bit)}else{$buttons=$buttons -bor $bit}
                }
                [GameScriptNative]::Send($handle,$message,$buttons,(($event.y -shl 16) -bor $event.x))
            }
            $events+=@{requestedAtMs=$event.atMs;sentAtMs=$clock.Elapsed.TotalMilliseconds;atUtc=[DateTimeOffset]::UtcNow.ToString('O');input=$event}
        }
        # Start the host frame bound only after all messages have reached its real event adapter.
        [IO.File]::WriteAllText($Gate,'input complete')
        return @{windowHandle=$handle.ToInt64();windowReadySeconds=$watch.Elapsed.TotalSeconds;events=$events}
    }catch{
        foreach($key in @($held.Keys)){try{[GameScriptNative]::Send($handle,0x101,$key,0)}catch{}}
        throw
    }
}
