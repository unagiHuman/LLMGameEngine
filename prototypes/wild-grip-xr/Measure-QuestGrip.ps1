#Requires -Version 7.5
# A connected, running WildGripXR only. Never installs, starts or modifies a game.
[CmdletBinding(DefaultParameterSetName='Device')]
param(
    [Parameter(ParameterSetName='Device')][string]$Serial,
    [Parameter(ParameterSetName='Device')][string]$Adb="$HOME/AppData/Local/Android/Sdk/platform-tools/adb.exe",
    [Parameter(ParameterSetName='Log', Mandatory)][string]$LogFile
)
$ErrorActionPreference='Stop'
if ($PSCmdlet.ParameterSetName -eq 'Log') {
    $lines=Get-Content -LiteralPath $LogFile
} else {
    $device=if($Serial){@('-s',$Serial)}else{@()}
    $gameProcess=(& $Adb @device shell pidof -s org.llmgameengine.wildgripxr | Out-String).Trim()
    if ($LASTEXITCODE -or $gameProcess -notmatch '^[0-9]+$') {throw 'Connect one Quest and run WildGripXR first, or specify -Serial.'}
    $lines=& $Adb @device logcat -d -v epoch "--pid=$gameProcess" -s EngineGame EngineQuest
    if ($LASTEXITCODE) {throw 'Unable to read app log.'}
}
$prior=$null
$fmt=[Globalization.CultureInfo]::InvariantCulture
$rows=foreach ($line in $lines) {
    if ($line -notmatch '^\s*(\d+\.\d+)\s+.*?XR timing frame=(\d+) scale=(\d+) gpu=([\d.]+) work=([\d.]+) period=(\d+)') {continue}
    $t=[double]::Parse($Matches[1],$fmt)
    $n=[long]$Matches[2]
    $period=[long]$Matches[6]
    if ($prior -and $n-$prior.frame -eq 360 -and $t -gt $prior.time -and $period -gt 0) {
        [pscustomobject]@{
            FromFrame=$prior.frame; ToFrame=$n
            ElapsedSec=[math]::Round($t-$prior.time,3)
            SubmissionsPerSec=[math]::Round(360/($t-$prior.time),2)
            SampleHz=[math]::Round(1e9/$period,2)
            SampleScalePercent=[int]$Matches[3]
            SampleWorkMs=[double]::Parse($Matches[5],$fmt)
            SampleGpuMs=[double]::Parse($Matches[4],$fmt)
        }
    }
    $prior=@{frame=$n;time=$t}
}
if (!$rows) {throw 'Need at least two successive Android XR timing messages, 360 frames apart.'}
$rows
