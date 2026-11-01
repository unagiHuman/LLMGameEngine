#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$project=Join-Path $taskRoot 'tests/RunReceiptStub/RunReceiptStub.csproj'
& $dotnet restore $project -r win-x64 -p:PublishAot=true --locked-mode *> (Join-Path $taskOutput 'restore.log')
if($LASTEXITCODE){throw 'Stub restore failed'}
$stub=Join-Path $taskOutput 'stub'
& $dotnet build $project -c Release -r win-x64 -p:PublishAot=true --no-restore -o $stub *> (Join-Path $taskOutput 'build.log')
if($LASTEXITCODE){throw 'Stub Build failed'}
$sdk=Join-Path $taskOutput 'sdk';$game=Join-Path $taskOutput 'game'
[IO.Directory]::CreateDirectory($sdk)|Out-Null;[IO.Directory]::CreateDirectory($game)|Out-Null
Copy-Item (Join-Path $taskRoot 'eng/binary-sdk/run-game.ps1') $sdk
Copy-Item (Join-Path $taskRoot 'eng/binary-sdk/game-product.ps1') $sdk
[IO.File]::WriteAllText((Join-Path $sdk 'build-game.ps1'),'exit 17')
$manifest=[ordered]@{gameName='ReceiptFixture';binarySdk=@{sdkRoot='../sdk';profileId='scene-window-v1';manifestSha256=('0'*64)}}
$manifest|ConvertTo-Json -Depth 4|Set-Content (Join-Path $game 'game-sdk-manifest.json')
. (Join-Path $sdk 'game-product.ps1')
$pwsh=(Get-Command pwsh -CommandType Application).Source
$oldRoot=$env:DOTNET_ROOT;$oldX64=$env:DOTNET_ROOT_X64
try{
    $env:DOTNET_ROOT=Split-Path $dotnet;$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT
    foreach($mode in @('build','stale','empty','physics','incomplete','launch','passed')){
        $run=Join-Path $taskOutput $mode
        $args=@('-NoProfile','-File',(Join-Path $sdk 'run-game.ps1'),'-Project',$game,'-Dotnet',(Join-Path $stub 'RunReceiptStub.exe'),'-OutputDirectory',$run,'-Smoke','-Frames','12')
        if($mode -ne 'build'){
            $product=Join-Path $taskOutput ('product-'+$mode);[IO.Directory]::CreateDirectory($product)|Out-Null
            $runtime=if($mode -eq 'launch'){'NativeAOT'}else{'CoreCLR'}
            $file=Join-Path $product ('ReceiptFixture'+$(if($runtime -eq 'NativeAOT'){'.exe'}else{'.dll'}))
            [IO.File]::WriteAllText($file,$mode)
            if($mode -ne 'stale'){
                [ordered]@{schemaVersion=1;gameName='ReceiptFixture';runtime=$runtime;profile='scene-window-v1';sdkManifestSha256=('0'*64);sourceFingerprint=(Get-GameSourceFingerprint $game);files=(Get-GameProductFiles $product)}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $product 'game-product.json')
            }
            $args+=@('-ProductDirectory',$product,'-Runtime',$runtime)
        }
        & $pwsh @args *> ($run+'.launcher.log')
        $exit=$LASTEXITCODE
        $receipt=Get-Content ($run+'.run.json') -Raw|ConvertFrom-Json
        if($mode -eq 'passed'){
            if($exit -ne 0 -or $receipt.status -cne 'passed' -or $receipt.reachedFrames -ne 12){throw 'completion contract'}
        }else{
            if($exit -eq 0 -or $receipt.status -cne 'failed'){throw ('failure accepted '+$mode)}
            $stage=switch($mode){build{'Build'}stale{'ProductValidation'}launch{'Launch'}default{'Frames'}}
            if($receipt.stage -cne $stage){throw ('wrong stage '+$mode+': '+$receipt.stage)}
        }
        if($mode -eq 'build' -and ($exit -ne 17 -or $receipt.buildExitCode -ne 17)){throw 'Build exit missing'}
        if($mode -eq 'stale' -and (-not $receipt.message.Contains($receipt.rebuildCommand) -or -not $receipt.rebuildCommand.Contains($game))){throw 'exact rebuild command missing'}
        if($mode -eq 'empty' -and ($receipt.childExitCode -ne 4 -or $null -ne $receipt.exceptionCode -or $null -ne $receipt.reachedFrames)){throw 'empty output receipt'}
        if($mode -eq 'physics' -and ($receipt.exceptionCode -cne 'DYNAMICS_BOUNDS' -or $receipt.exceptionTick -ne 5 -or $receipt.reachedFrames -ne 3)){throw 'physics diagnostic missing'}
        if($mode -eq 'incomplete' -and $receipt.diagnosticCode -cne 'GAME_RUN_SMOKE_INCOMPLETE'){throw 'early zero exit accepted'}
        Write-Output ('PASS '+$mode+' stage='+$receipt.stage+' exit='+$exit)
    }
}finally{$env:DOTNET_ROOT=$oldRoot;$env:DOTNET_ROOT_X64=$oldX64}
