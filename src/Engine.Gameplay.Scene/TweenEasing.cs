namespace Engine.Gameplay.Scene;

public enum TweenEase
{
    Linear, SmoothStep, SmootherStep,
    InQuad, OutQuad, InOutQuad, InCubic, OutCubic, InOutCubic,
    InQuart, OutQuart, InOutQuart, InQuint, OutQuint, InOutQuint,
    InSine, OutSine, InOutSine, InExpo, OutExpo, InOutExpo,
    InCirc, OutCirc, InOutCirc, InBack, OutBack, InOutBack,
    InElastic, OutElastic, InOutElastic, InBounce, OutBounce, InOutBounce
}

/// <summary>Finite normalized input is clamped to [0,1]. Back/Elastic retain their intentional overshoot.</summary>
public static class TweenEasing
{
    public static float Evaluate(TweenEase ease, double time)
    {
        if (!Enum.IsDefined(ease) || !double.IsFinite(time)) throw new GameException("TWEEN_EASING");
        double t = Math.Clamp(time, 0, 1);
        if (t == 0 || t == 1) return (float)t;
        if (ease == TweenEase.Linear) return (float)t;
        if (ease == TweenEase.SmoothStep) return (float)(t * t * (3 - 2 * t));
        if (ease == TweenEase.SmootherStep) return (float)(t * t * t * (t * (t * 6 - 15) + 10));
        int group = ((int)ease - 3) / 3, direction = ((int)ease - 3) % 3;
        double value = direction switch { 0 => In(t), 1 => 1 - In(1 - t), _ => t < .5 ? In(2 * t) / 2 : 1 - In(2 - 2 * t) / 2 };
        return (float)value;

        double In(double x) => group switch
        {
            0 => x * x, 1 => x * x * x, 2 => x * x * x * x, 3 => x * x * x * x * x,
            4 => 1 - Math.Cos(x * Math.PI / 2), 5 => Math.Pow(2, 10 * x - 10),
            6 => 1 - Math.Sqrt(Math.Max(0, 1 - x * x)),
            7 => x * x * ((1.70158 + 1) * x - 1.70158),
            8 => -Math.Pow(2, 10 * x - 10) * Math.Sin((10 * x - 10.75) * (2 * Math.PI / 3)),
            9 => 1 - Bounce(1 - x), _ => throw new GameException("TWEEN_EASING")
        };
    }
    private static double Bounce(double x)
    {
        const double n = 7.5625, d = 2.75;
        if (x < 1 / d) return n * x * x;
        if (x < 2 / d) { x -= 1.5 / d; return n * x * x + .75; }
        if (x < 2.5 / d) { x -= 2.25 / d; return n * x * x + .9375; }
        x -= 2.625 / d; return n * x * x + .984375;
    }
}
