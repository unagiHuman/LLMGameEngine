#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Position=0)][ValidateSet('start','update','iterate','status','stop','stats','pause','resume','gui','inspect','prepare-host','stop-prepared-host','offload')][string]$Command,[string]$Project='.',[string]$SessionDirectory,[string]$Capture,[string]$View,[string[]]$Views,[string]$CaptureTicks,[switch]$Watch,[string]$AuthoringDirectory,[string]$Dotnet,[Nullable[long]]$FixedTick,
      [Parameter(Position=1)][string]$Argument,[Parameter(Position=2)][string]$Assignment,[ValidateRange(1,60)][int]$Seconds=5,
      [switch]$ProductPacing,[string]$ProductStatsLog,[ValidateSet('Ppm','Png')][string]$CaptureFormat,[switch]$RebuildScene,[switch]$WaitVerification,[string]$FixedView,
      [string]$SdkRoot,[string]$DevToolsDirectory,[string]$DevTemplateDirectory,
      [ValidateSet('Fifo','Mailbox','Immediate')][string]$PresentMode,
      [ValidateRange(1,300)][int]$PreparedHostLifetime=120,[switch]$Review,[switch]$NoReview,[string]$ReviewReference,
      [switch]$Summary,[switch]$Json,[switch]$NoWait,
      [switch]$Sheet,[ValidateRange(1,16)][int]$SheetColumns,[ValidateRange(64,1920)][int]$SheetTileWidth,[string]$Crop,
      [switch]$BeforeAfter,[string[]]$Pixel,[switch]$Verify,[string]$Part,[string]$Query)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($SdkRoot){$SdkRoot=Resolve-SdkPath $SdkRoot}
if($DevToolsDirectory){$DevToolsDirectory=Resolve-SdkPath $DevToolsDirectory}
if($DevTemplateDirectory){$DevTemplateDirectory=Resolve-SdkPath $DevTemplateDirectory}
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
# JS games (js-three, js-ecs, js-ecs-fast) have their own development session: dev-js.ps1.
$jsGame=Resolve-SdkPath $Project; if(-not [IO.Directory]::Exists($jsGame)){$jsGame=Split-Path $jsGame}
$jsManifestPath=Join-Path $jsGame 'game-sdk-manifest.json'
if((Test-Path -LiteralPath $jsManifestPath) -and ((Get-Content -LiteralPath $jsManifestPath -Raw | ConvertFrom-Json).templateId -like 'js-*')){
    if($Command -ceq 'offload'){
        # J18: offload scan | add <file.ts>:<Class>.<method> | remove <spec> | check [-Verify] (dev-offload.ps1)
        if(-not $Argument){throw 'JS_OFFLOAD_COMMAND: offload scan | add <file.ts>:<Class>.<method> | remove <spec> | check [-Verify]'}
        $offArgs=@{Command=$Argument;Game=$jsGame}; if($Assignment){$offArgs.Spec=$Assignment}; if($Dotnet){$offArgs.Dotnet=$Dotnet}; if($Verify){$offArgs.Verify=$true}
        & (Join-Path $PSScriptRoot 'dev-offload.ps1') @offArgs
        exit $LASTEXITCODE
    }
    if($Command -cnotin 'start','iterate','status','update','stop'){throw "JS_DEV_COMMAND: JS games support start, iterate [-Capture file.png], status, update, stop and offload (got $Command)."}
    $jsArgs=@{Command=$Command;Game=$jsGame}; if($Capture){$jsArgs.Capture=$Capture}; if($Dotnet){$jsArgs.Dotnet=$Dotnet}; if($Part){$jsArgs.Part=$Part}; if($Query){$jsArgs.Query=$Query}
    & (Join-Path $PSScriptRoot 'dev-js.ps1') @jsArgs
    exit $(if($?){0}else{1})
}
if($Part -or $Query){throw 'JS_DEV_QUERY: -Part and -Query are for JS games (js-three, js-three-parts).'}
if($Command -eq 'inspect'){
    if($Capture -or ($Pixel -join ',') -cnotmatch '\A[0-9]{1,6},[0-9]{1,6}(;[0-9]{1,6},[0-9]{1,6}){0,7}\z'){
        throw "THREE_INSPECT_PIXEL: inspect -Pixel 'x,y[;x,y...]' [-View name] (1–8 points)."
    }
}elseif($PSBoundParameters.ContainsKey('Pixel')){throw 'THREE_INSPECT_PIXEL: -Pixel requires inspect.'}
if($Command -eq 'gui'){
    if($Argument -cnotin 'list','set','export' -or $PSBoundParameters.ContainsKey('Seconds') -or $View -or
       ($Argument -ceq 'set' -and (!$Assignment -or $Assignment.IndexOf('=') -lt 1)) -or
       ($Argument -cne 'set' -and ($Capture -or $PSBoundParameters.ContainsKey('Assignment')))){
        throw 'THREE_GUI_COMMAND: use gui list, gui export or gui set name=value [-Capture file.ppm].'
    }
}elseif($PSBoundParameters.ContainsKey('Assignment')){throw 'GAME_DEV_UNEXPECTED_ARGUMENT'}
elseif($PSBoundParameters.ContainsKey('Argument')){
    if($Command -ne 'stats' -or $PSBoundParameters.ContainsKey('Seconds')){throw 'GAME_DEV_STATS_SECONDS'}
    $Seconds=[int]$Argument
}
$env:ENGINE_DEV_CLIENT_ENTRY_UTC_TICKS=[DateTime]::UtcNow.Ticks.ToString()
if($env:ENGINE_BUILD_TIMING -eq '1' -and (!$Command -or $Command -ceq 'start')){
    $entry=if($Command){'cli'}else{'wrapper'}
    Write-Host ('GAME_DEV_STARTUP_ENTRY {0} timestamp={1} frequency={2}' -f
        $entry,[Diagnostics.Stopwatch]::GetTimestamp(),[Diagnostics.Stopwatch]::Frequency)
}
$iterate=$Command -eq 'iterate'
if($BeforeAfter -and !$iterate){throw 'GAME_DEV_BEFORE_AFTER: pass -BeforeAfter to iterate.'}
if($iterate){
    if($View -and $Views){throw 'GAME_DEV_ITERATE_VIEWS: pass either -View or -Views.'}
    if(!$Views){$Views=if($View){@($View)}else{@('1..9')};$View=$null;$null=$PSBoundParameters.Remove('View')}
}
$update=$Command -in @('update','iterate')
$statsViews=$Command -ceq 'stats' -and $ProductPacing -and $Views -and -not $View -and -not $CaptureTicks
if(($Views -or $CaptureTicks) -and -not $statsViews -and (!$update -or -not $Views -or $View)){
    throw 'GAME_DEV_CAPTURE_BATCH: use update -Capture <new-directory> -Views <list> [-CaptureTicks <list>].'
}
if($ProductStatsLog -and $Command -cne 'stats'){throw 'GAME_DEV_PRODUCT_STATS_LOG: pass -ProductStatsLog to stats.'}
if($ProductPacing -and $Command -and $Command -cnotin @('start','iterate','stats')){throw 'GAME_DEV_PRODUCT_PACING: use stats, iterate or start -ProductPacing.'}
if($PresentMode -and $Command -and $Command -cnotin @('start','iterate')){throw 'GAME_DEV_PRESENT_MODE: pass -PresentMode to start or iterate.'}
if($CaptureFormat -and !$update){throw 'GAME_DEV_CAPTURE_FORMAT: pass -CaptureFormat to update or iterate.'}
if($NoWait -and $Command -cne 'start'){throw 'GAME_DEV_NO_WAIT: pass -NoWait to start.'}
if((($Review -or $NoReview -or $ReviewReference) -and !$update) -or ($NoReview -and ($Review -or $ReviewReference))){
    throw 'GAME_DEV_CAPTURE_REVIEW: use update -Capture <new-path> with optional -NoReview or -Review [-ReviewReference <folder>].'
}
if($RebuildScene -and !$update){throw 'GAME_DEV_SCENE_REBUILD_COMMAND: pass -RebuildScene to update or iterate.'}
if($WaitVerification -and !$update){throw 'GAME_DEV_VERIFY_COMMAND: pass -WaitVerification to update or iterate.'}
if(($Sheet -or $SheetColumns -or $SheetTileWidth) -and (!$update -or -not $Views -or -not $Sheet)){
    throw 'GAME_DEV_SHEET: use update -Capture <new-directory> -Views <list, e.g. 1..9> -Sheet [-SheetColumns 3] [-SheetTileWidth 480].'
}
if($Crop -and (!$update -or $Crop -cnotmatch $(if($Views){'\A[A-Za-z0-9_-]{1,64}:[0-9]+,[0-9]+,[0-9]+,[0-9]+\z'}else{'\A[0-9]+,[0-9]+,[0-9]+,[0-9]+\z'}))){
    throw 'GAME_DEV_CROP: use update -Capture <path> -Crop <x>,<y>,<width>,<height>, or with -Views, -Crop <view>:<x>,<y>,<width>,<height> (native pixels).'
}
if($FixedView -and (($Command -and $Command -cnotin @('start','iterate')) -or $null -eq $FixedTick -or $FixedView -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z')){throw 'GAME_DEV_FIXED_VIEW: use start or iterate -FixedTick <tick> -FixedView <name>.'}
$preparedAction=$Command -cin 'prepare-host','stop-prepared-host'
if($PSBoundParameters.ContainsKey('PreparedHostLifetime') -and $Command -cne 'prepare-host'){throw 'GAME_DEV_PREPARED_HOST_LIFETIME'}
if(!$preparedAction -and !$SessionDirectory){throw 'GAME_DEV_SESSION_DIRECTORY_REQUIRED'}
if($preparedAction -and ($SessionDirectory -or $SdkRoot -or $DevToolsDirectory -or $DevTemplateDirectory -or
    $AuthoringDirectory -or $Capture -or $ProductPacing -or $Watch -or $FixedView -or $null -ne $FixedTick)){
    throw 'GAME_DEV_PREPARED_HOST_OPTIONS: supply Project, Dotnet and, for prepare-host, PreparedHostLifetime.'
}
if($Command -and !$preparedAction){
    $forward=@{Action=$Command.ToLowerInvariant();SessionDirectory=$SessionDirectory}
    if($PSBoundParameters.ContainsKey('Project')){$forward.Project=$Project}
    if($Command -ceq 'stats'){$forward.Seconds=$Seconds}
    if($Command -eq 'inspect'){$forward.Pixel=$Pixel -join ','}
    if($Command -eq 'gui'){$forward.GuiOperation=$Argument;$forward.GuiAssignment=$Assignment}
    foreach($name in @('Capture','View','CaptureTicks','Watch','AuthoringDirectory','Dotnet','FixedTick','FixedView','SdkRoot','DevToolsDirectory','DevTemplateDirectory','ProductPacing','ProductStatsLog','CaptureFormat','RebuildScene','PresentMode')){if($PSBoundParameters.ContainsKey($name)){$forward[$name]=Get-Variable -Name $name -ValueOnly}}
    if($Views){$forward.Views=$Views -join ','}
    if($PSBoundParameters.ContainsKey('Review')){$forward.Review=$Review}
    if($NoReview){$forward.NoReview=$true}
    if($WaitVerification){$forward.WaitVerification=$true}
    if($ReviewReference){$forward.ReviewReference=$ReviewReference}
    if($Summary){$forward.Summary=$true}
    if($Json){$forward.Json=$true}
    if($NoWait){$forward.NoWait=$true}
    foreach($name in @('SheetColumns','SheetTileWidth','Crop')){if($PSBoundParameters.ContainsKey($name)){$forward[$name]=Get-Variable -Name $name -ValueOnly}}
    if($Sheet){$forward.Sheet=$true}
    if($BeforeAfter){$forward.BeforeAfter=$true}
    & (Join-Path $PSScriptRoot 'dev-session.ps1') @forward
    exit $LASTEXITCODE
}
if([Console]::IsOutputRedirected){[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)}
$sdk=if($SdkRoot){$SdkRoot}else{$PSScriptRoot};$game=Resolve-SdkPath $Project;$session=if($SessionDirectory){(Resolve-SdkPath $SessionDirectory)}
$policyPath=Join-Path $sdk 'dev-session-policy.json';$coldRestart=[IO.File]::Exists($policyPath)
if($coldRestart){$policy=Get-Content -LiteralPath $policyPath -Raw|ConvertFrom-Json -AsHashtable;if($policy.Count -ne 1 -or -not $policy.ContainsKey('inPlaceSwap') -or $policy.inPlaceSwap -isnot [bool] -or $policy.inPlaceSwap){throw 'SDK_DEV_POLICY_INVALID'}}
if($SdkRoot -or $DevToolsDirectory -or $DevTemplateDirectory){
    # Checkout-only trial: the shipped SDK always uses its own verified payload.
    $checkout=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    if(-not (Test-Path -LiteralPath (Join-Path $checkout '.git'))){throw 'GAME_DEV_OVERRIDE_CHECKOUT_REQUIRED'}
    $expectedTemplate=[IO.Path]::GetFullPath((Join-Path $checkout 'assets/templates/game-skeleton'))
    if($DevTemplateDirectory -and $DevTemplateDirectory -ine $expectedTemplate){throw 'GAME_DEV_OVERRIDE_TEMPLATE'}
    if($DevToolsDirectory){
        foreach($name in @('dev-skeleton-host.cs','dev-skeleton-rules.cs','dev-skeleton-shaders.cs')){
            if((Get-FileHash -LiteralPath (Join-Path $DevToolsDirectory $name) -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name) -Algorithm SHA256).Hash){throw "GAME_DEV_OVERRIDE_TOOLS: $name"}
        }
    }
}
if($session -and (Test-Path -LiteralPath $session)){throw 'GAME_DEV_SESSION_EXISTS: choose a new session directory.'}
if($session){foreach($boundary in @($sdk,$game)){if($session -ieq $boundary -or $session.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($session+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_SESSION_OVERLAP'}}}
if($AuthoringDirectory){$AuthoringDirectory=Resolve-SdkPath $AuthoringDirectory}
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
. (Join-Path $sdk 'game-product.ps1')
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
# dotnet picks its SDK from the global.json above the working directory, and that SDK sets the
# implicit ILLink package version in the lock. Run restore/build from the game root, as build-game does.
Set-Location -LiteralPath $game;[Environment]::CurrentDirectory=$game
$plainLock=Join-Path $game 'packages.binary-coreclr.lock.json'
if(-not $preparedAction -and [IO.File]::Exists($plainLock) -and -not (Get-Content -LiteralPath $plainLock -Raw|ConvertFrom-Json -AsHashtable).dependencies.ContainsKey('net10.0/win-x64')){
    throw 'GAME_DEV_LOCK_RUNTIME: packages.binary-coreclr.lock.json has no win-x64 section, so a plain "dotnet build" wrote it. Delete that file and obj/, then start again. To check compilation, use check-game.ps1 or build-game.ps1 instead of dotnet build.'
}
if($manifest.templateId -ceq 'game-skeleton-v1'){
    if($AuthoringDirectory){throw 'GAME_DEV_RENDER_PLAN_FORMAT: skeleton author modules belong in AuthorShaders; an external render plan requires another host.'}
    $verifiedSdkScript=Join-Path $sdk 'invoke-verified-sdk.ps1'
    $hostScript=Join-Path $PSScriptRoot 'dev-skeleton.ps1'
    if($SdkRoot -or $DevToolsDirectory -or $DevTemplateDirectory){
        # Checkout integration can use a pinned SDK with an older verification wrapper.
        $devArgs=@('-Project',$game,'-SessionDirectory',$session,'-Dotnet',$Dotnet)
        if($null -ne $FixedTick){$devArgs+=@('-FixedTick',$FixedTick.ToString())}
        if($FixedView){$devArgs+=@('-FixedView',$FixedView)}
        if($ProductPacing){$devArgs+='-ProductPacing'}
        if($PresentMode){$devArgs+=@('-PresentMode',$PresentMode)}
        if($SdkRoot){$devArgs+=@('-SdkRoot',$sdk)}
        if($DevToolsDirectory){$devArgs+=@('-DevToolsDirectory',$DevToolsDirectory)}
        if($DevTemplateDirectory){$devArgs+=@('-DevTemplateDirectory',$DevTemplateDirectory)}
        $scriptArgumentsJson=ConvertTo-Json -InputObject $devArgs -Compress
        & $verifiedSdkScript -Project $game -Script $hostScript -ScriptArgumentsJson $scriptArgumentsJson -Dotnet $Dotnet
    }else{
        $development=@{Project=$game;Dotnet=$Dotnet}
        if($preparedAction){$development.PreparedHostAction=$Command;$development.PreparedHostLifetime=$PreparedHostLifetime}
        else{$development.SessionDirectory=$session}
        if($null -ne $FixedTick){$development.FixedTick=$FixedTick}
        if($FixedView){$development.FixedView=$FixedView}
        if($ProductPacing){$development.ProductPacing=$true}
        if($PresentMode){$development.PresentMode=$PresentMode}
        & $verifiedSdkScript -Project $game -Script $hostScript -Dotnet $Dotnet -DevelopmentVerificationCache -DevelopmentArguments $development
    }
    exit $LASTEXITCODE
}
if($preparedAction){throw 'GAME_DEV_PREPARED_HOST_PROFILE: requires a Windows game-skeleton development host.'}
if($ProductPacing){throw 'GAME_DEV_PRODUCT_PACING: use a Windows game-skeleton session.'}
if($PresentMode){throw 'GAME_DEV_PRESENT_MODE: use a Windows game-skeleton session.'}
if($FixedView){throw 'GAME_DEV_FIXED_VIEW: use a Windows game-skeleton session.'}
if($manifest.binarySdk.profileId -cne 'browser-surface-v1'){throw 'GAME_DEV_PROFILE: browser-surface-v1 required.'}
$desktop=Join-Path $game 'Desktop.cs'
if(-not [IO.File]::Exists($desktop) -or -not [IO.File]::ReadAllText($desktop).Contains('"--dev-control"')){throw 'GAME_DEV_HOST_UNSUPPORTED: this game needs a game-owned explicit Reload and restart adapter.'}
if($null -ne $FixedTick -and $FixedTick -lt 0){throw 'GAME_DEV_FIXED_TICK'}
$null=New-Item -ItemType Directory -Path $session
$control=Join-Path $session 'control';$null=New-Item -ItemType Directory -Path $control
$script:sequence=0;$script:hostProcess=$null;$script:hostOutput=$null;$script:generation=$null
function New-Path([string]$prefix){$script:sequence++;Join-Path $session ('{0}-{1:D5}' -f $prefix,$script:sequence)}
function Get-AuthoringHash {
    if(-not $AuthoringDirectory){return 'game-owned'}
    $lines=foreach($name in @('plan.json','scene.json')){$p=Join-Path $AuthoringDirectory $name;if(-not [IO.File]::Exists($p)){throw "GAME_DEV_AUTHORING_MISSING: $p"};$name+':'+(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash}
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))))
}
function Get-LiveOwnedScene {
    if(-not $AuthoringDirectory){return ''}
    $scene=Get-Content -LiteralPath (Join-Path $AuthoringDirectory 'scene.json') -Raw|ConvertFrom-Json
    $sphere=@($scene.instances|Where-Object sourceEntityId -CEQ 'sphere'|ForEach-Object {[ordered]@{meshId=$_.meshId;lodCrossfade=$_.lodCrossfade}})
    return ([ordered]@{camera=$scene.camera;sphereLod=$sphere}|ConvertTo-Json -Depth 30 -Compress)
}
function Get-DevFingerprints([string]$IgnoreRelativePath='') {
    # A deliberately narrow safe case: only the emission literal in the exact SDK
    # template's Fragment method is author-only. Any other C# edit is a rebuild.
    $surface=Join-Path $game 'SurfaceRecipe.cs';$special=$null
    $standard=$true
    $templates=Get-ChildItem -LiteralPath (Join-Path $sdk 'templates/browser-surface') -Filter '*.cs.template' -File
    $sourceFiles=@(Get-ChildItem -LiteralPath $game -Filter '*.cs' -File -Recurse -Force | Where-Object {[IO.Path]::GetRelativePath($game,$_.FullName) -notmatch '(^|[\\/])(bin|obj|\.cache|\.build|\.runs)([\\/]|$)'})
    if($sourceFiles.Count -ne $templates.Count){$standard=$false}
    foreach($templateFile in $templates){
        $name=$templateFile.Name.Substring(0,$templateFile.Name.Length-9);$path=Join-Path $game $name
        if($name -ceq 'SurfaceRecipe.cs'){continue}
        if(-not [IO.File]::Exists($path)){$standard=$false;continue}
        $expected=[IO.File]::ReadAllText($templateFile.FullName).Replace('namespace Samples.BrowserSurface;',('namespace Generated.'+$manifest.gameName+';')).Replace("`r`n","`n")
        if([IO.File]::ReadAllText($path).Replace("`r`n","`n") -cne $expected){$standard=$false}
    }
    foreach($path in @(Get-ChildItem -LiteralPath $game -File -Force | Where-Object {$_.Extension -in @('.csproj','.props','.targets')})){
        $original=@($manifest.files|Where-Object path -CEQ $path.Name)
        if($original.Count -ne 1 -or (Get-FileHash -LiteralPath $path.FullName -Algorithm SHA256).Hash -ine $original[0].sha256){$standard=$false}
    }
    if($standard -and -not $AuthoringDirectory -and [IO.File]::Exists($surface)){
        $template=[IO.File]::ReadAllText((Join-Path $sdk 'templates/browser-surface/SurfaceRecipe.cs.template')).Replace('namespace Samples.BrowserSurface;',('namespace Generated.'+$manifest.gameName+';')).Replace("`r`n","`n")
        $actual=[IO.File]::ReadAllText($surface).Replace("`r`n","`n")
        $pattern='(?<=g\.Scale\(g\.Rgb\(color\),g\.Constant\()(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)[fF](?=\)\))'
        if([regex]::Matches($template,$pattern).Count -eq 1 -and [regex]::Matches($actual,$pattern).Count -eq 1){
            $expected=[regex]::Replace($template,$pattern,'AUTHORING_LITERAL');$normal=[regex]::Replace($actual,$pattern,'AUTHORING_LITERAL')
            if($normal -ceq $expected){$special=$normal}
        }
    }
    $sources=@{}
    $lines=foreach($file in Get-ChildItem -LiteralPath $game -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($game,$file.FullName).Replace('\','/')
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($IgnoreRelativePath -and $relative -ceq $IgnoreRelativePath){continue}
        if($relative -ceq 'SurfaceRecipe.cs' -and $null -ne $special){$digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($special)))}else{$digest=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}
        $sources[$relative]=$digest;$relative+':'+$digest
    }
    $logic=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes((($lines|Sort-Object -CaseSensitive) -join "`n"))))
    $author=Get-AuthoringHash
    if($null -ne $special){$author+=':'+(Get-FileHash -LiteralPath $surface -Algorithm SHA256).Hash}
    return @{logic=$logic;author=$author;files=$sources}
}
function Invoke-Child([string[]]$childArgs){& pwsh -NoProfile -File @childArgs | Out-Host;if($LASTEXITCODE -ne 0){throw "GAME_DEV_CHILD_FAILED: exit $LASTEXITCODE"}}
function Cook-Generation {
    $candidate=New-Path 'generation';$args=@((Join-Path $sdk 'cook-game.ps1'),'-Project',$game,'-OutputDirectory',$candidate,'-Dotnet',$Dotnet,'-ShaderIteration')
    if($AuthoringDirectory){$args+=@('-AuthoringDirectory',$AuthoringDirectory)}
    if($script:generation){$args+=@('-PreviousCookedDirectory',$script:generation)}
    Invoke-Child $args;return $candidate
}
function Build-Game {
    $product=New-Path 'product';$args=@((Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$Dotnet,'-ShaderIteration','-Development')
    if($AuthoringDirectory){$args+=@('-AuthoringDirectory',$AuthoringDirectory)}
    if($script:generation){$args+=@('-PreviousCookedDirectory',$script:generation)}
    Invoke-Child $args;return @{product=$product;generation=($product+'.render')}
}
function Start-Host([string]$product,[string]$candidate,[string]$resume){
    $script:hostOutput=New-Path 'run';$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$Dotnet;$start.UseShellExecute=$false
    foreach($a in @((Join-Path $product ($manifest.gameName+'.dll')),'--window',(Join-Path $sdk 'shaders'),$script:hostOutput,'--dev-control',$control,'--dev-generation',$candidate)){$null=$start.ArgumentList.Add($a)}
    if($null -ne $FixedTick){$null=$start.ArgumentList.Add('--dev-fixed-tick');$null=$start.ArgumentList.Add($FixedTick.ToString())}
    if($resume){$null=$start.ArgumentList.Add('--resume');$null=$start.ArgumentList.Add($resume)}
    $script:hostProcess=[Diagnostics.Process]::Start($start)
}
function Send-Host([string]$kind,[string]$candidate,[string]$capture){
    if(-not $script:hostProcess -or $script:hostProcess.HasExited){throw 'GAME_DEV_HOST_EXITED'}
    $id=[guid]::NewGuid().ToString('N');$request=@{id=$id;kind=$kind;generation=$candidate;capture=$capture}|ConvertTo-Json -Compress
    $tmp=Join-Path $control 'request.tmp';$path=Join-Path $control 'request.json';$response=Join-Path $control 'response.json'
    if(Test-Path -LiteralPath $path){throw 'GAME_DEV_COMMAND_PENDING'}
    if(Test-Path -LiteralPath $response){Remove-Item -LiteralPath $response}
    [IO.File]::WriteAllText($tmp,$request);[IO.File]::Move($tmp,$path)
    if($kind -ceq 'stop'){if(-not $script:hostProcess.WaitForExit(30000)){throw 'GAME_DEV_STOP_TIMEOUT'};if($script:hostProcess.ExitCode -ne 0){throw 'GAME_DEV_STOP_FAILED'};return}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while(-not (Test-Path -LiteralPath $response)){if($script:hostProcess.HasExited){throw 'GAME_DEV_HOST_EXITED'};if($watch.Elapsed.TotalSeconds -gt 180){throw 'GAME_DEV_COMMAND_TIMEOUT'};Start-Sleep -Milliseconds 50}
    $result=Get-Content -LiteralPath $response -Raw|ConvertFrom-Json
    if($result.id -cne $id){throw 'GAME_DEV_RESPONSE_ID'}
    return $result
}
try{
    # Only a lock absent at session start may be created by the first restore.
    # All other inputs remain protected across the initial build.
    $initialLock='packages.binary-coreclr.lock.json'
    $newLockAllowed=-not (Test-Path -LiteralPath (Join-Path $game $initialLock))
    $source=Get-GameSourceFingerprint $game;$fingerprints=Get-DevFingerprints;$liveOwned=Get-LiveOwnedScene
    if($AuthoringDirectory){Write-Host 'GAME_DEV_LIVE_OWNED_SCENE: camera and sphere LOD are controlled by the running host; changing them in the authoring document requires a game-code rebuild.'}
    $built=Build-Game;$candidate=$built.generation;$product=$built.product
    $acceptedSource=Get-GameSourceFingerprint $game;$acceptedFingerprints=Get-DevFingerprints
    $ignored=if($newLockAllowed){$initialLock}else{''}
    $checked=Get-DevFingerprints $ignored
    if($source -cne (Get-GameSourceFingerprint $game $ignored) -or $fingerprints.logic -cne $checked.logic -or $fingerprints.author -cne $checked.author){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    $stable=Get-DevFingerprints
    if($acceptedSource -cne (Get-GameSourceFingerprint $game) -or $acceptedFingerprints.logic -cne $stable.logic -or $acceptedFingerprints.author -cne $stable.author){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    $source=$acceptedSource;$fingerprints=$acceptedFingerprints
    $script:generation=$candidate;Start-Host $product $candidate $null
    Write-Host 'GAME_DEV_READY: send JSON lines {"command":"update","capture":"absolute.png"} or {"command":"stop"}.'
    while($null -ne ($line=[Console]::ReadLine())){
        try{
            $command=$line|ConvertFrom-Json
            if($command.command -ceq 'stop'){break}
            if($command.command -cne 'update' -or -not $command.capture){throw 'GAME_DEV_COMMAND: expected update with capture or stop.'}
            if($command.view){throw 'GAME_DEV_VIEW_UNSUPPORTED: this host has no capture-view hook.'}
            $capture=[IO.Path]::GetFullPath([string]$command.capture);if(Test-Path -LiteralPath $capture){throw 'GAME_DEV_CAPTURE_EXISTS'}
            $nextSource=Get-GameSourceFingerprint $game;$next=Get-DevFingerprints
            $nextLiveOwned=Get-LiveOwnedScene
            if($nextLiveOwned -cne $liveOwned){throw 'GAME_DEV_REBUILD_REQUIRED: camera or sphere LOD is live-owned; change the game code and restart instead of editing the authoring document.'}
            if($coldRestart -and ($next.logic -cne $fingerprints.logic -or $next.author -cne $fingerprints.author)){
                $buildClock=[Diagnostics.Stopwatch]::StartNew();$built=Build-Game;$buildClock.Stop();$candidate=$built.generation;$product=$built.product
                $checked=Get-DevFingerprints;if($nextSource -cne (Get-GameSourceFingerprint $game) -or $next.logic -cne $checked.logic -or $next.author -cne $checked.author){throw 'GAME_DEV_INPUT_CHANGED'}
                $retired=$script:hostProcess.Id;Send-Host 'stop' '' ''
                $startClock=[Diagnostics.Stopwatch]::StartNew();Start-Host $product $candidate $null;$startClock.Stop()
                $captureClock=[Diagnostics.Stopwatch]::StartNew();$result=Send-Host 'capture' $candidate $capture;$captureClock.Stop()
                $script:generation=$candidate;$source=$nextSource;$fingerprints=$checked;$liveOwned=$nextLiveOwned
                Write-Host ('GAME_DEV_RESULT '+(@{mode='restart';result=$result;reloadPolicy='cold-restart';retiredPid=$retired;pid=$script:hostProcess.Id;buildMs=$buildClock.Elapsed.TotalMilliseconds;startMs=$startClock.Elapsed.TotalMilliseconds;captureCommandMs=$captureClock.Elapsed.TotalMilliseconds}|ConvertTo-Json -Depth 12 -Compress));continue
            }elseif($next.logic -cne $fingerprints.logic){
                $changed=@((@($next.files.Keys)+@($fingerprints.files.Keys))|Select-Object -Unique|Where-Object {$next.files[$_] -cne $fingerprints.files[$_]})
                Write-Host ('GAME_DEV_REBUILD_REQUIRED: changed inputs '+(($changed|Select-Object -First 8) -join ', ')+'; rebuilding and restarting, preserving camera and tick.')
                $built=Build-Game;$candidate=$built.generation;$product=$built.product
                $checked=Get-DevFingerprints;if($nextSource -cne (Get-GameSourceFingerprint $game) -or $next.author -cne $checked.author){throw 'GAME_DEV_INPUT_CHANGED'}
                $nextManifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
                if($nextManifest.binarySdk.profileId -cne 'browser-surface-v1' -or -not [IO.File]::ReadAllText($desktop).Contains('"--dev-control"')){throw 'GAME_DEV_HOST_UNSUPPORTED: changed game needs a compatible explicit Reload and restart adapter.'}
                $manifest=$nextManifest;$nextFingerprints=Get-DevFingerprints;if($nextSource -cne (Get-GameSourceFingerprint $game)){throw 'GAME_DEV_INPUT_CHANGED'}
                Send-Host 'stop' '' '';$resume=Join-Path $script:hostOutput 'restart.json';Start-Host $product $candidate $resume
                $script:generation=$candidate;$source=$nextSource;$fingerprints=$nextFingerprints;$liveOwned=$nextLiveOwned
                $result=Send-Host 'capture' $candidate $capture;$mode='restart'
            }elseif($next.author -cne $fingerprints.author){
                $candidate=Cook-Generation
                $checked=Get-DevFingerprints;if($nextSource -cne (Get-GameSourceFingerprint $game) -or $next.author -cne $checked.author){throw 'GAME_DEV_INPUT_CHANGED'}
                $result=Send-Host 'reload' $candidate $capture;$mode='reload'
                if($result.applied){$script:generation=$candidate;$source=$nextSource;$fingerprints=$next;$liveOwned=$nextLiveOwned}
            }else{$result=Send-Host 'capture' $script:generation $capture;$mode='unchanged'}
            Write-Host ('GAME_DEV_RESULT '+(@{mode=$mode;result=$result}|ConvertTo-Json -Depth 12 -Compress))
        }catch{Write-Host ('GAME_DEV_REJECTED: '+$_.Exception.Message)}
    }
}finally{if($script:hostProcess -and -not $script:hostProcess.HasExited){try{Send-Host 'stop' '' ''}catch{Write-Warning 'GAME_DEV_FORCED_STOP: graceful stop failed';$script:hostProcess.Kill();$script:hostProcess.WaitForExit()}}}
