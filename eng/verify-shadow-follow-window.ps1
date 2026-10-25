[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'-or(Test-Path -LiteralPath $OutputDirectory)){throw 'Verified consumer and new output required'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskRun=$taskReport.runs|Where-Object runtime -CEQ $taskRuntime;$taskOutput=Join-Path $OutputDirectory $taskRuntime
    $taskExe=if($taskRuntime-ceq'CoreCLR'){Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}else{Join-Path $taskRun.product 'TransparencyGame.exe'}
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskExe);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskStart.Environment['ENGINE_GPU_PROFILE_DIRECTORY']=Join-Path $taskOutput 'gpu'
    if($taskRuntime-ceq'CoreCLR'){$taskStart.ArgumentList.Add((Join-Path $taskRun.product 'TransparencyGame.dll'))}
    foreach($taskArgument in @('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput,'--self-test')){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart)
    try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskErr.GetAwaiter().GetResult()}finally{$taskProcess.Dispose()}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'.stdout.log')),$taskStdout);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($taskRuntime+'.stderr.log')),$taskStderr)
    if($taskCode-ne0){throw ($taskRuntime+' Window failed: '+$taskStdout+$taskStderr)}
    $taskWindow=Get-Content -LiteralPath (Join-Path $taskOutput 'window.json') -Raw|ConvertFrom-Json
    if($taskWindow.status-cne'passed'-or$taskWindow.presents-ne180){throw 'Window verification failed'}
    $taskCascade=Get-Content -LiteralPath (Join-Path $taskOutput 'cascade-gpu.json') -Raw|ConvertFrom-Json;if($taskCascade.status-cne'passed'-or$taskCascade.receiverPixels.glow-le4-or$taskCascade.receiverPixels.red-le4-or$taskCascade.receiverPixels.cyan-le4-or@($taskCascade.cameraMovedMapPixels|Where-Object {$_-le4}).Count-or$taskCascade.cameraMovedMapPixels.Count-ne3-or-not$taskCascade.refitResourcesHeld){throw 'Cascade receiver pixel verification failed'}
    function Hash([string]$Name){(Get-FileHash -LiteralPath (Join-Path $taskOutput $Name)).Hash}
    if((Hash 'near.png')-eq(Hash 'no-additive.png')-or(Hash 'no-additive.png')-eq(Hash 'opaque-only.png')){throw 'Alpha / additive pixel effect absent'}
    if((Hash 'near.png')-ne(Hash 'restored.png')-or(Hash 'near.png')-ne(Hash 'rejected.png')){throw 'Restored/rejected frame pixels changed'}
    if((Hash 'no-shadow.png')-eq(Hash 'shadow-on.png')-or(Hash 'near.png')-ne(Hash 'shadow-on.png')){throw 'Shadow pixel effect/restoration failed'}
    foreach($taskKind in @('directional','point','spot')){if((Hash ('no-'+$taskKind+'.png'))-eq(Hash 'near.png')){throw ('No transparent '+$taskKind+' light pixels')}}
    $taskPlanes=@('near','no-additive','opaque-only','restored','rejected','no-directional','no-point','no-spot','cascade-boundary-a','cascade-boundary-b')|ForEach-Object {Get-Content -LiteralPath (Join-Path $taskOutput ($_+'-planes.json')) -Raw|ConvertFrom-Json}
    if(@($taskPlanes.depthSha256|Select-Object -Unique).Count-ne1-or@($taskPlanes.idSha256|Select-Object -Unique).Count-ne1){throw 'Alpha changed opaque depth / ID'}
    if(@($taskPlanes[0].objectIds|Where-Object {$_-gt4}).Count){throw 'Transparent ObjectId overwrote opaque ID'}
}
[ordered]@{status='passed';runtimes=@('CoreCLR','NativeAOT');presentsEach=180;sceneLightPixels=$true;alphaPixels=$true;additivePixels=$true;opaqueDepthIdsHeld=$true;invalidFramePixelsHeld=$true}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
