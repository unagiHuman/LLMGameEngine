[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory,[switch]$ValidateOnly)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'){throw 'Verified consumer required'}
if(-not$ValidateOnly){if(Test-Path -LiteralPath $OutputDirectory){throw 'New output required'};$null=New-Item -ItemType Directory -Path $OutputDirectory}
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskRun=$taskReport.runs|Where-Object runtime -CEQ $taskRuntime;$taskOutput=Join-Path $OutputDirectory $taskRuntime
    if(-not$ValidateOnly){
    $taskExe=if($taskRuntime-ceq'CoreCLR'){Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}else{Join-Path $taskRun.product 'SurfaceGame.exe'}
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskExe);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['ENGINE_GPU_PROFILE_DIRECTORY']=Join-Path $taskOutput 'gpu'
    if($taskRuntime-ceq'CoreCLR'){$taskStart.ArgumentList.Add((Join-Path $taskRun.product 'SurfaceGame.dll'))}
    foreach($taskArgument in @('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput,'--self-test')){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart);try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskErr.GetAwaiter().GetResult()}finally{$taskProcess.Dispose()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'.stdout.log')),$taskStdout);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'.stderr.log')),$taskStderr)
    if($taskCode-ne0){throw ($taskRuntime+' Window failed: '+$taskStdout+$taskStderr)}
    }
    $taskWindow=Get-Content -LiteralPath (Join-Path $taskOutput 'window.json') -Raw|ConvertFrom-Json
    if($taskWindow.status-cne'passed'-or$taskWindow.presents-ne180){throw 'Window check failed'}
    function Hash([string]$Name){(Get-FileHash -LiteralPath (Join-Path $taskOutput $Name)).Hash}
    if((Hash 'near.png')-eq(Hash 'lights-off.png')){throw 'Local light did not change GPU pixels'}
    if((Hash 'near.png')-ne(Hash 'lights-on.png')-or(Hash 'lights-on.png')-ne(Hash 'lights-rejected.png')){throw 'Light restoration/rejection did not preserve GPU pixels'}
    if((Hash 'far.png')-eq(Hash 'far-detail.png')){throw 'LOD topology did not change GPU pixels'}
    if((Hash 'cf-high.png')-ne(Hash 'cf-0.png')-or(Hash 'cf-high.png')-ne(Hash 'cf-return.png')){throw 'Crossfade endpoints changed pixels'}
    if((Hash 'cf-50.png')-ne(Hash 'cf-restored.png')-or(Hash 'cf-50.png')-ne(Hash 'cf-rejected.png')-or(Hash 'cf-50.png')-ne(Hash 'cf-reversed.png')){throw 'Crossfade restore / rejection / reversal changed accepted pixels'}
    $taskStages=@('cf-0.png','cf-25.png','cf-50.png','cf-75.png','cf-100.png')|ForEach-Object {Hash $_}
    if(@($taskStages|Select-Object -Unique).Count-ne5){throw 'Five transition stages must differ'}
    $taskQuality=Get-Content -LiteralPath (Join-Path $taskOutput 'crossfade-quality.json') -Raw|ConvertFrom-Json
    if($taskQuality.status-cne'passed'-or$taskQuality.commonPixels-lt100-or$taskQuality.depthMaskMismatches-ne0-or$taskQuality.identityHoles-ne0){throw 'Crossfade Depth / ID proof failed'}
    $taskGi=Get-Content -LiteralPath (Join-Path $taskOutput 'ssgi-quality.json') -Raw|ConvertFrom-Json
    if($taskGi.status-cne'passed'-or$taskGi.checks.Count-ne10-or$taskGi.hitPixels-le0-or$taskGi.constantHdrMaximumError-ge0.00001-or$taskGi.darkerChannels-ne0){throw 'SSGI quality failed'}
    $taskLod=Get-Content -LiteralPath (Join-Path $taskOutput 'lod.json') -Raw|ConvertFrom-Json
    if($taskLod.status-cne'passed'-or$taskLod.jitterFrames-ne40-or$taskLod.topologyChanges-ne0){throw 'Boundary jitter check failed'}
    foreach($taskShot in @('near','middle','far','far-detail','mouse-move')){
        $taskFrame=Get-Content -LiteralPath (Join-Path $taskOutput ($taskShot+'.json')) -Raw|ConvertFrom-Json
        $taskSphere=$taskFrame.instances|Where-Object objectId -EQ 2
        $taskExpected=if($taskShot-ceq'far'){'sphere-low'}elseif($taskShot-ceq'middle'){'sphere-medium'}else{'sphere'}
        if($taskSphere.meshId-cne$taskExpected){throw ('Unexpected GPU-bound LOD: '+$taskShot)}
    }
    $taskLights=Get-Content -LiteralPath (Join-Path $taskOutput 'near-lights.json') -Raw|ConvertFrom-Json
    if($taskLights.lights.Count-ne3-or@($taskLights.lights.type|Select-Object -Unique).Count-ne3){throw 'Three light types required'}
}
$taskCompared=@(Get-ChildItem -LiteralPath (Join-Path $OutputDirectory 'CoreCLR') -File | Where-Object Extension -In @('.png','.json','.f32') | Where-Object Name -NE 'window.json' | ForEach-Object {
    $taskOther=Join-Path $OutputDirectory ('NativeAOT/'+$_.Name);$taskHash=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()
    [ordered]@{name=$_.Name;sha256=$taskHash;identical=($taskHash-ceq(Get-FileHash -LiteralPath $taskOther).Hash.ToLowerInvariant())}
})
[ordered]@{status='passed';comparisons=$taskCompared;scope='Two source-free runtime products; deterministic InputActionMap mouse/key samples; explicit diagnostic PNG/shadow reads; normal image transfer zero.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
