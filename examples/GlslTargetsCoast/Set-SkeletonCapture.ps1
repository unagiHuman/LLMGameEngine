#Requires -Version 7.0
param([Parameter(Mandatory)][string]$Game)
$ErrorActionPreference='Stop'
$game=(Resolve-Path -LiteralPath $Game).Path
if (!(Test-Path -LiteralPath "$game/GameRules.cs") -or
    [IO.File]::ReadAllText("$game/GameRules.cs") -notmatch 'internal static class CoastScene') {
    throw 'Copy the coast example into a new game-skeleton project first.'
}
$path="$game/Program.cs"
$program=[IO.File]::ReadAllText($path).Replace("`r`n","`n")
function Replace-Once([string]$text,[string]$before,[string]$after){
    if ($text.IndexOf($before,[StringComparison]::Ordinal) -lt 0 -or
        $text.IndexOf($before,[StringComparison]::Ordinal) -ne $text.LastIndexOf($before,[StringComparison]::Ordinal)) {
        throw "Capture hook changed: $before"
    }
    return $text.Replace($before,$after)
}
$program=Replace-Once $program 'long devFixedTick = -1;' "long previousSkyExecutions = 0;`nlong devFixedTick = -1;"
$program=Replace-Once $program '        frame = game.ApplyAuthorFrame(renderer, frame);' @'
    bool coastCapture = releaseCaptureView is not null &&
        game.Tick is CoastScene.FirstImage or CoastScene.SecondImage or CoastScene.LastImage;
    frame = game.ApplyAuthorFrame(renderer, frame);
'@
$program=Replace-Once $program '        else synchronous!.Present(frame, captureDiagnostic: releaseCaptureView is not null);' '        else synchronous!.Present(frame, captureDiagnostic: coastCapture);'
$program=Replace-Once $program "        if (releaseCaptureView is not null)`n        {`n            var capture" @'
    if (releaseCaptureView is not null)
    {
        var sky = renderer!.InspectComputeReuse().Single(value => value.PassId == "user-sky");
        long runs = sky.Executions - previousSkyExecutions;
        if (runs != (game.Tick is 0 or CoastScene.SunChange ? 1 : 0))
            throw new InvalidOperationException($"Unexpected sky bake at {game.Tick}: {runs}");
        previousSkyExecutions = sky.Executions;
        var history = renderer.InspectColorHistory().Single();
        if (history.Frames != game.Tick + 1)
            throw new InvalidOperationException($"Foam history discontinuity at {game.Tick}: {history.Frames}");
        if (game.Tick is 0 or 1 or CoastScene.FirstImage or CoastScene.SecondImage or CoastScene.WaveChange or
            CoastScene.SunChange - 1 or CoastScene.SunChange or CoastScene.SunChange + 1 or CoastScene.LastImage)
            Console.WriteLine($"COAST_FRAME tick={game.Tick} skyRuns={runs} total={sky.Executions} history={history.Frames}");
    }
    if (coastCapture)
    {
        var capture
'@
$program=Replace-Once $program 'new FileStream(releaseCapturePath!, FileMode.CreateNew, FileAccess.Write, FileShare.None)' 'new FileStream(Path.Combine(output, $"frame-{game.Tick:D3}.ppm"), FileMode.CreateNew, FileAccess.Write, FileShare.None)'
$program=Replace-Once $program "            window.Close();`n        }`n#if SKELETON_DEV`n        if (developmentShaders" @'
    }
    if (releaseCaptureView is not null)
    {
        if (game.Tick == CoastScene.LastImage) window.Close();
        else game.Step(default);
    }
#if SKELETON_DEV
    if (developmentShaders
'@
[IO.File]::WriteAllText($path,$program)
