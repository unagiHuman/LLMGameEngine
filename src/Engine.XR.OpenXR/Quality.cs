using Silk.NET.OpenXR;
using T = Silk.NET.OpenXR.StructureType;

namespace Engine.XR.OpenXR;

internal sealed class ResolutionControl
{
    static int Number(string name, int fallback, int min, int max)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(raw)) return fallback;
        if (!int.TryParse(raw, out var n) || n < min || n > max)
            throw new ArgumentException($"{name} must be {min}..{max}");
        return n;
    }

    public int Percent { get; private set; } = Number("ENGINE_XR_SCALE", 100, 70, 100);
    public bool Adaptive { get; }
    readonly int budgetUs = Number("ENGINE_XR_GPU_US", 8000, 1000, 13000);
    int warm = 24, expensive, cheap, overload;
    double minimum = double.PositiveInfinity;
    double average;

    public ResolutionControl(bool supported)
    {
        Adaptive = supported && Environment.GetEnvironmentVariable("ENGINE_XR_DYNAMIC") == "1";
    }

    public uint Size(uint pixels) => Percent == 100 ? pixels : Math.Max(1u, pixels * (uint)Percent / 100);
    public void Observe(double gpuMs, long periodNs)
    {
        if (!Adaptive || gpuMs <= 0 || !double.IsFinite(gpuMs) || periodNs <= 0) return;
        double target = Math.Min(budgetUs / 1000d, periodNs * .75e-6);
        // On a sudden fill-rate spike, estimate the linear scale from pixel area.
        // Three consecutive samples and their minimum reject a single shader or upload stall.
        if (gpuMs > target * 1.30 && Percent > 70)
        {
            minimum = Math.Min(minimum, gpuMs);
            if (++overload == 3)
            {
                int desired = (int)Math.Floor(Percent * Math.Sqrt(target / minimum) / 5) * 5;
                Change(Math.Max(Percent - 20, desired), minimum, target);
                return;
            }
        }
        else { minimum = double.PositiveInfinity; overload = 0; }
        if (warm > 0) { warm--; return; }
        average = average == 0 ? gpuMs : average + .15 * (Math.Min(gpuMs, target * 3) - average);
        expensive = average > target * 1.05 ? expensive + 1 : 0;
        cheap = average < target * .72 ? cheap + 1 : 0;
        int step = expensive >= 8 ? -5 : cheap >= 60 ? 5 : 0;
        if (step == 0) return;
        Change(Percent + step, average, target);
    }

    void Change(int desired, double measured, double target)
    {
        int next = Math.Clamp(desired, 70, 100);
        overload = 0;
        minimum = double.PositiveInfinity;
        expensive = cheap = 0;
        if (next == Percent) return;
        Console.WriteLine(FormattableString.Invariant($"XR scale {Percent}->{next} gpu={measured:F3} target={target:F3}"));
        Percent = next;
        average = 0;
        warm = 12;
    }
}

public sealed unsafe partial class OpenXRHost
{
    static readonly string[] FoveationExtensions = ["XR_FB_swapchain_update_state", "XR_FB_foveation",
        "XR_FB_foveation_configuration", "XR_FB_foveation_vulkan"];
    static int level;
    static bool meta;
    static void ConfigureQuality(List<string> names, IXRApplication application)
    {
        level = Environment.GetEnvironmentVariable("ENGINE_XR_FFR")?.ToLowerInvariant() switch
        {
            null or "" or "off" => 0, "low" => 1, "medium" => 2, "high" => 3,
            _ => throw new ArgumentException("ENGINE_XR_FFR must be off, low, medium or high")
        };
        meta = level != 0 && application is not VulkanXRGame && FoveationExtensions.All(names.Contains);
        Console.WriteLine($"XR FFR requested={level} MetaExtensions={meta}");
    }

    static void ApplyProfile(Session session, Swapchain chain)
    {
        var create = (delegate* unmanaged<Session, FoveationProfileCreateInfoFB*, FoveationProfileFB*, Result>)Fn("xrCreateFoveationProfileFB");
        var update = (delegate* unmanaged<Swapchain, SwapchainStateFoveationFB*, Result>)Fn("xrUpdateSwapchainFB");
        var destroy = (delegate* unmanaged<FoveationProfileFB, Result>)Fn("xrDestroyFoveationProfileFB");
        var detail = new FoveationLevelProfileCreateInfoFB { Type = T.FoveationLevelProfileCreateInfoFB,
            Level = (FoveationLevelFB)level, Dynamic = FoveationDynamicFB.DisabledFB };
        var info = new FoveationProfileCreateInfoFB { Type = T.FoveationProfileCreateInfoFB, Next = &detail };
        FoveationProfileFB profile;
        Check(create(session, &info, &profile), "create FFR profile");
        try
        {
            var state = new SwapchainStateFoveationFB { Type = T.SwapchainStateFoveationFB, Profile = profile };
            Check(update(chain, &state), "set FFR profile");
        }
        finally { Cleanup(destroy(profile), "destroy FFR profile"); }
    }
}
