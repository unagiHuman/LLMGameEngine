using System.Collections.ObjectModel;

namespace Engine.Gameplay.Scene;

public enum CurveInterpolation { Step, Linear, CubicHermite }
/// <summary>Time is seconds; tangents are value/second. Interpolation selects the segment AFTER this key.</summary>
public readonly record struct ScalarCurveKey(double Time, float Value, CurveInterpolation Interpolation = CurveInterpolation.Linear,
    float InTangent = 0, float OutTangent = 0);

/// <summary>Owned immutable scalar curve, with clamped end values. No time accumulation or callbacks.</summary>
public sealed class ScalarAnimationCurve
{
    public const int MaximumKeys = 1024;
    private readonly ScalarCurveKey[] keys;
    public ReadOnlyCollection<ScalarCurveKey> Keys { get; }
    public double StartTime => keys[0].Time;
    public double EndTime => keys[^1].Time;
    public ScalarAnimationCurve(IEnumerable<ScalarCurveKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys); this.keys = keys.Take(MaximumKeys + 1).ToArray();
        if (this.keys.Length is < 1 or > MaximumKeys) throw new GameException("TWEEN_CURVE_KEYS");
        double previous = -1;
        foreach (var key in this.keys)
        {
            if (!double.IsFinite(key.Time) || key.Time < 0 || key.Time > TweenSettings.MaximumElapsedSeconds || key.Time <= previous
                || !float.IsFinite(key.Value) || !float.IsFinite(key.InTangent) || !float.IsFinite(key.OutTangent) || !Enum.IsDefined(key.Interpolation))
                throw new GameException("TWEEN_CURVE_KEY");
            previous = key.Time;
        }
        Keys = Array.AsReadOnly(this.keys);
    }
    public float Evaluate(double time)
    {
        if (!double.IsFinite(time)) throw new GameException("TWEEN_CURVE_TIME");
        if (time <= StartTime) return keys[0].Value;
        if (time >= EndTime) return keys[^1].Value;
        int low = 0, high = keys.Length - 1;
        while (high - low > 1) { int mid = (low + high) / 2; if (keys[mid].Time <= time) low = mid; else high = mid; }
        var a = keys[low]; var b = keys[high];
        if (time == a.Time || a.Interpolation == CurveInterpolation.Step) return a.Value;
        double span = b.Time - a.Time, t = (time - a.Time) / span;
        double value;
        if (a.Interpolation == CurveInterpolation.Linear) value = (1 - t) * a.Value + t * b.Value;
        else
        {
            double t2 = t * t, t3 = t2 * t;
            value = (2 * t3 - 3 * t2 + 1) * a.Value + (t3 - 2 * t2 + t) * span * a.OutTangent
                + (-2 * t3 + 3 * t2) * b.Value + (t3 - t2) * span * b.InTangent;
        }
        float result = (float)value;
        if (!float.IsFinite(result)) throw new GameException("TWEEN_CURVE_VALUE");
        return result;
    }
}
