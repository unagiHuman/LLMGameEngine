[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'-or(Test-Path -LiteralPath $OutputDirectory)){throw 'Verified consumer and new output required'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskShell=(Get-Command pwsh).Source;$taskCommands=[Collections.Generic.List[object]]::new()
if((Test-Path (Join-Path $taskReport.sdk 'src'))-or(Test-Path (Join-Path $taskReport.sdk 'sources'))){throw 'Source-free SDK required'}
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskRun=$taskReport.runs|Where-Object runtime -CEQ $taskRuntime
    $taskSource=[IO.File]::ReadAllText((Join-Path $taskRoot 'assets/showcase/scene-transparency/Desktop.cs')).Replace('namespace Samples.BrowserScene;','namespace Generated.TransparencyGame;')
    [IO.File]::WriteAllText((Join-Path $taskRun.game 'Desktop.cs'),$taskSource)
    $taskProduct=Join-Path $taskReport.consumer ('B/'+$taskRuntime+'-gpu')
    $taskPackages=Join-Path $OutputDirectory ('cache/'+$taskRuntime);$taskCli=Join-Path $OutputDirectory ('cli/'+$taskRuntime)
    if((Test-Path $taskPackages)-or(Test-Path $taskCli)){throw 'New empty cache required'}
    $null=New-Item -ItemType Directory -Path $taskPackages,$taskCli
    function Invoke-WindowBuild([string]$Name,[string]$Exe,[string[]]$Arguments){
        $taskStart=[Diagnostics.ProcessStartInfo]::new($Exe);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
        $taskStart.Environment['PATH']=@([Environment]::SystemDirectory,$env:SystemRoot,(Join-Path $env:SystemRoot 'System32/Wbem'),(Split-Path $taskShell -Parent),(Split-Path $taskDotnet -Parent))-join ';'
        $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['DOTNET_CLI_HOME']=$taskCli;$taskStart.Environment['DOTNET_NOLOGO']='1';$taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['NUGET_HTTP_CACHE_PATH']=Join-Path $taskCli 'HTTP';$taskStart.Environment['NUGET_SCRATCH']=Join-Path $taskCli 'Scratch';$taskStart.Environment['NUGET_PLUGINS_CACHE_PATH']=Join-Path $taskCli 'Plugins'
        foreach($taskArg in $Arguments){$taskStart.ArgumentList.Add($taskArg)}
        $taskProcess=[Diagnostics.Process]::Start($taskStart);try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskStdout=$taskOut.GetAwaiter().GetResult();$taskStderr=$taskErr.GetAwaiter().GetResult()}finally{$taskProcess.Dispose()}
        [IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stdout.log')),$taskStdout);[IO.File]::WriteAllText((Join-Path $OutputDirectory ($Name+'.stderr.log')),$taskStderr)
        $taskCommands.Add([ordered]@{name=$Name;exitCode=$taskCode;arguments=$Arguments});if($taskCode-ne0){throw ($Name+': '+$taskStdout+$taskStderr)}
    }
    Invoke-WindowBuild ($taskRuntime+'-build') $taskShell @('-NoProfile','-File',(Join-Path $taskReport.sdk 'build-game.ps1'),'-Project',$taskRun.game,'-Runtime',$taskRuntime,'-OutputDirectory',$taskProduct,'-Dotnet',$taskDotnet,'-BinaryLog',(Join-Path $OutputDirectory ($taskRuntime+'.binlog')))
    $taskResult=Join-Path $OutputDirectory ($taskRuntime+'-verification.json')
    if($taskRuntime-ceq'CoreCLR'){Invoke-WindowBuild ($taskRuntime+'-run') $taskDotnet @((Join-Path $taskProduct 'TransparencyGame.dll'),$taskResult)}else{Invoke-WindowBuild ($taskRuntime+'-run') (Join-Path $taskProduct 'TransparencyGame.exe') @($taskResult)}
    $taskHost=Get-Content $taskResult -Raw|ConvertFrom-Json;$taskScene=Get-Content ($taskResult+'.scene.json') -Raw|ConvertFrom-Json
    if($taskHost.status-cne'passed'-or$taskHost.checks.Count-ne31-or$taskScene.status-cne'passed'-or$taskScene.checks.Count-ne20){throw 'Final Windows CPU checks'}
    if((Get-FileHash $taskResult).Hash-ne(Get-FileHash (Join-Path (Split-Path $ConsumerReport -Parent) ($taskRuntime+'-verification.json'))).Hash){throw 'Portable bytes changed'}
    $taskRun|Add-Member finalWindowsRebuild ([ordered]@{cacheStartedEmpty=$true;packages=$taskPackages;cli=$taskCli;previousProduct=$taskRun.product;cpuChecks=51;desktopSha256=(Get-FileHash (Join-Path $taskRun.game 'Desktop.cs')).Hash.ToLowerInvariant()})
    $taskRun.product=$taskProduct
}
$taskReport|Add-Member windowsRebuildCommands $taskCommands.ToArray()
$taskReport|Add-Member scope 'Same source-free SDK. Windows-only diagnostic fixture rebuilt from two empty caches; shared Scene and real WASM declaration/behavior unchanged.'
$taskReport|ConvertTo-Json -Depth 40|Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
