namespace Engine.Rendering.PipelineProbe;

// Exercises the same policy used by the window and the Live clock without a native window.
internal static class FocusPauseChecks
{
    internal static int Run()
    {
        var ordinary = new ShowcasePausePolicy(false);
        ordinary.LoseFocus(false);
        if (!ordinary.Paused || ordinary.FocusLossCount != 1 || ShowcasePausePolicy.AdvanceClock(ordinary.Paused, false))
            throw new InvalidOperationException("FOCUS_PAUSE_DEFAULT");
        var capture = new ShowcasePausePolicy(true);
        capture.LoseFocus(false);
        if (capture.Paused || capture.FocusLossCount != 1 || !ShowcasePausePolicy.AdvanceClock(capture.Paused, false))
            throw new InvalidOperationException("FOCUS_PAUSE_CAPTURE");
        capture.SetPaused(true); // Space/session manual pause is independent of the focus policy.
        capture.LoseFocus(false);
        if (!capture.Paused || capture.FocusLossCount != 2 || ShowcasePausePolicy.AdvanceClock(capture.Paused, false)
            || ShowcasePausePolicy.AdvanceClock(false, true))
            throw new InvalidOperationException("FOCUS_PAUSE_MANUAL");
        capture.SetPaused(false);
        if (!ShowcasePausePolicy.AdvanceClock(capture.Paused, false)) throw new InvalidOperationException("FOCUS_PAUSE_RESUME");
        var keyboard = new ShowcasePausePolicy(false);
        keyboard.LoseFocus(true);
        if (keyboard.Paused || keyboard.FocusLossCount != 1) throw new InvalidOperationException("FOCUS_PAUSE_KEYBOARD");
        Console.WriteLine("focus-pause-check: passed");
        return 0;
    }
}
