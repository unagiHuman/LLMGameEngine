using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>明示した制作入力とGPU所有量の予算。既存presetの件数契約を変更しない。</summary>
public sealed record RenderBudgetPolicy
{
    public const string Capability = "device-budget-v1";
    public const long DefaultInputBytes = 8L * 1024 * 1024;
    public const long CompatibilityMemoryBytes = 64L * 1024 * 1024;
    public const long DefaultCompositionInspectBytes = 1024L * 1024;
    public const long MaximumCompositionInspectBytes = 16L * 1024 * 1024;
    // The policy travels with the hash-bound target plan, including scenes without addon assets.
    internal Engine.Three.ThreeCapabilityProfile? ThreeCapabilities { get; init; }
    public long InputBytes { get; }
    public long NativeBytes { get; }
    public long ReservedInFlightBytes { get; }
    public long ReservedUploadBytes { get; }
    public long CompositionInspectBytes { get; }
    public static RenderBudgetPolicy Compatibility { get; } = new();
    public RenderBudgetPolicy(long nativeBytes = CompatibilityMemoryBytes, long inputBytes = DefaultInputBytes,
        long reservedInFlightBytes = 0, long reservedUploadBytes = 0)
        : this(nativeBytes, inputBytes, reservedInFlightBytes, reservedUploadBytes, DefaultCompositionInspectBytes) { }
    private RenderBudgetPolicy(long nativeBytes, long inputBytes, long reservedInFlightBytes, long reservedUploadBytes, long compositionInspectBytes)
    {
        if (nativeBytes < 1 || inputBytes < 1 || reservedInFlightBytes < 0 || reservedUploadBytes < 0
            || reservedInFlightBytes > nativeBytes || reservedUploadBytes > nativeBytes - reservedInFlightBytes)
            throw new RenderContractException("DEVICE_BUDGET_POLICY");
        if (compositionInspectBytes < 1 || compositionInspectBytes > MaximumCompositionInspectBytes)
            throw new RenderContractException("TARGET_INSPECT_BUDGET", $"予算={compositionInspectBytes} byte、許容範囲=1..{MaximumCompositionInspectBytes} byte");
        NativeBytes = nativeBytes; InputBytes = inputBytes;
        ReservedInFlightBytes = reservedInFlightBytes; ReservedUploadBytes = reservedUploadBytes;
        CompositionInspectBytes = compositionInspectBytes;
    }
    /// <summary>Return a policy with an explicit composition inspection byte budget.</summary>
    public RenderBudgetPolicy WithCompositionInspectBudget(long bytes)
        => new(NativeBytes, InputBytes, ReservedInFlightBytes, ReservedUploadBytes, bytes) { ThreeCapabilities = ThreeCapabilities };
    public void ValidateInput(long bytes)
    { if (bytes < 0 || bytes > InputBytes) throw new RenderContractException("DEVICE_BUDGET_INPUT", $"必要量={bytes} byte、入力予算={InputBytes} byte"); }
    public void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject(); writer.WriteNumber("nativeBytes", NativeBytes); writer.WriteNumber("inputBytes", InputBytes);
        writer.WriteNumber("reservedInFlightBytes", ReservedInFlightBytes); writer.WriteNumber("reservedUploadBytes", ReservedUploadBytes);
        if (CompositionInspectBytes != DefaultCompositionInspectBytes) writer.WriteNumber("compositionInspectBytes", CompositionInspectBytes);
        ThreeCapabilities?.WriteTo(writer);
        writer.WriteEndObject();
    }
    public static RenderBudgetPolicy Read(JsonElement value)
    {
        string[] fields = ["nativeBytes", "inputBytes", "reservedInFlightBytes", "reservedUploadBytes"];
        bool hasInspect = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("compositionInspectBytes", out _);
        bool hasThree = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("threeCapabilities", out _);
        if (hasThree) fields = [..fields, "threeCapabilities"];
        if (hasInspect) fields = [..fields, "compositionInspectBytes"];
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != fields.Length
            || value.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length
            || value.EnumerateObject().Any(p => !fields.Contains(p.Name))) throw new RenderContractException("DEVICE_BUDGET_POLICY");
        return new(value.GetProperty(fields[0]).GetInt64(), value.GetProperty(fields[1]).GetInt64(),
            value.GetProperty(fields[2]).GetInt64(), value.GetProperty(fields[3]).GetInt64(),
            hasInspect ? value.GetProperty("compositionInspectBytes").GetInt64() : DefaultCompositionInspectBytes)
        {
            ThreeCapabilities = hasThree ? Engine.Three.ThreeCapabilityProfile.Read(value.GetProperty("threeCapabilities")) : null
        };
    }
}

/// <summary>件数枠から独立した、割当前の保守的なCPU宣言量検査。</summary>
public static class RenderDeclarationBudget
{
    public static long TextBytes(string? value) => value is null ? 0 : checked(24L + Encoding.UTF8.GetByteCount(value) + (long)value.Length * 2);
    public static void Check(long bytes, long limit = RenderBudgetPolicy.DefaultInputBytes)
    { if (limit < 1 || bytes < 0 || bytes > limit) throw new RenderContractException("DEVICE_BUDGET_INPUT", $"必要量={bytes} byte、入力予算={limit} byte"); }
    public static string[] Warnings(int resources, int passes, int histories = 0, int nativeFunctions = 0, int nodes = 0)
    {
        var warnings = new List<string>();
        if (resources > 128) warnings.Add($"資源{resources}件：旧Graph最大128件を超える。");
        if (passes > 64) warnings.Add($"Pass{passes}件：旧Graph最大64件を超える。");
        if (histories > 6) warnings.Add($"History{histories}件：旧最大6件を超える。両面の容量を検査する。");
        if (nativeFunctions > 32) warnings.Add($"Native{nativeFunctions}件：旧最大32件を超える。");
        if (nodes > 4096) warnings.Add($"nodes{nodes}件：旧最大4096件を超える。");
        return warnings.ToArray();
    }
    public static string[] AuthoringWarnings(int passes,int buffers,int histories,int combined,int historyGuide=6)
    {
        var values=new List<string>();
        if(passes>32)values.Add($"作者Pass{passes}件：旧最大32件を超える。");
        if(buffers>32)values.Add($"作者Buffer{buffers}件：旧最大32件を超える。");
        if(histories>historyGuide)values.Add($"作者History{histories}件：旧目安{historyGuide}件を超える。");
        if(combined>64)values.Add($"作者combined{combined}件：旧最大64件を超える。");
        return values.ToArray();
    }
}
