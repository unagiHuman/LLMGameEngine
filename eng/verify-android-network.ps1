#Requires -Version 7.5
# Windows, after eng/modules/prepare-android.ps1. Compile small manifests with
# the same tools as the APK builder. No GPU, signing, installation or network.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$RuntimeDir,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/binary-sdk/android/pack.ps1"
. "$PSScriptRoot/binary-sdk/android/tools.ps1"
$tools=Get-AndroidTools
$runtime=(Resolve-Path -LiteralPath $RuntimeDir).Path
$work=[IO.Path]::GetFullPath($OutputDirectory)
$null=New-Item -ItemType Directory -Path $work
$game="$work/game"
function Read-Dumps([string]$Label,[string]$Linked) {
    $tree=Invoke-AndroidPackTool $tools.aapt2 @('dump','xmltree',$Linked,'--file','AndroidManifest.xml')
    $badging=Invoke-AndroidPackTool $tools.aapt2 @('dump','badging',$Linked)
    $tree|Set-Content "$work/$Label.xmltree" -NoNewline
    $badging|Set-Content "$work/$Label.badging" -NoNewline
    return @{tree=$tree;badging=$badging}
}
function Test-PermissionCase([string]$Label,$Dump,[hashtable]$Config,[bool]$Expected) {
    $reason=$null
    try{$result=@(Read-AndroidApkPermissions $Config $Dump.tree $Dump.badging)}
    catch{
        $reason=$_.Exception.Message
        if ($reason -notmatch '^Expected (exactly android.permission.INTERNET|no permissions)'){throw}
    }
    if ($Expected) {
        if ($reason -or $result.Count -ne [int][bool]$Config.internet -or ($Config.internet -and $result[0] -cne 'android.permission.INTERNET')) {
            throw "Incorrect result $Label $reason $result"
        }
        "PASS accept $Label -> $(ConvertTo-Json -Compress -InputObject $result)"
    }else{
        if (!$reason){throw "Unexpected acceptance $Label"}
        "PASS reject $Label"
    }
}

$null=New-Item -Type Directory -Path "$game/src","$game/js/engine" -Force
foreach($file in 'import.cjs','src/index.html','js/engine/game.js','js/engine/scripts.js','package.json','shaders.pkg') {
    Set-Content -LiteralPath "$game/$file" -Value 'fixture'
}
$config=@{applicationId='dev.llmgame.net';label='Net';versionCode=1;versionName='1.0'}
$inputXml=@{};$outputs=@{}
foreach ($mode in 'legacy','off','on') {
    $tmp="$work/$mode"
    $null=New-Item -Type Directory -Path $tmp
    if ($mode -ne 'legacy') {$config.internet=$mode -eq 'on'}
    $null=Get-AndroidPackInputs $runtime $game $tmp $config $tools
    $inputXml[$mode]=[IO.File]::ReadAllText("$tmp/AndroidManifest.xml")
    $inputXml[$mode]|Set-Content "$work/$mode.xml" -NoNewline
    $outputs[$mode]=Read-Dumps $mode "$tmp/base.apk"
    Test-PermissionCase $mode $outputs[$mode] $config $true
    if ($mode -ne 'legacy') {
        Test-PermissionCase "$mode reversed" $outputs[$mode] @{internet=!$config.internet} $false
    }
}
$grant='<uses-permission android:name="android.permission.INTERNET"/>'
if ($inputXml.legacy -cne $inputXml.off -or $inputXml.on.Replace($grant,'') -cne $inputXml.off) {throw 'Unrelated manifest difference'}
if ($outputs.legacy.tree -cne $outputs.off.tree -or ($outputs.on.tree -creplace '(?m)^ *E: uses-permission [^\r\n]*\r?\n *A: [^\r\n]*\r?\n','') -cne $outputs.off.tree) {throw 'Unrelated compiled manifest difference'}
'PASS legacy == off, on differs only by INTERNET (including compiled line numbers)'
$config.internet='false'
try{$null=Get-AndroidPackInputs $runtime $game "$work/off" $config $tools;throw 'accepted string'}
catch{if($_.Exception.Message -notmatch 'Expected internet to be true or false'){throw}}
'PASS reject string false'
$cases=[ordered]@{
    extra=$grant+$grant.Replace('INTERNET','ACCESS_NETWORK_STATE')
    different=$grant.Replace('INTERNET','CAMERA')
    duplicate=$grant+$grant
    sdk23=$grant.Replace('uses-permission','uses-permission-sdk-23')
    maxSdk=$grant.Replace('/>',' android:maxSdkVersion="32"/>')
    flags=$grant.Replace('/>',' android:usesPermissionFlags="neverForLocation"/>')
    required=$grant.Replace('/>',' android:requiredFeature="example.feature"/>')
    excluded=$grant.Replace('/>',' android:requiredNotFeature="example.feature"/>')
    malformed='<uses-permission/>'
    unnamedExtra=$grant+'<uses-permission/>'
    custom=$grant+'<permission android:name="dev.llmgame.net.EDIT"/>'
    customOnly='<permission android:name="dev.llmgame.net.EDIT"/>'
    lower=$grant.Replace('INTERNET','internet')
}
foreach($case in $cases.Keys){
    [IO.File]::WriteAllText("$work/AndroidManifest.xml",$inputXml.on.Replace($grant,$cases[$case]))
    $null=Invoke-AndroidPackTool $tools.aapt2 @('link','-I',$tools.jar,'--manifest',"$work/AndroidManifest.xml",'-o',"$work/$case.apk")
    $dump=Read-Dumps $case "$work/$case.apk"
    Test-PermissionCase "$case enabled" $dump @{internet=$true} $false
    Test-PermissionCase "$case disabled" $dump @{internet=$false} $false
}
