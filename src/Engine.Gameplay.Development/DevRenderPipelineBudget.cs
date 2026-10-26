namespace Engine.Gameplay.Development;

/// <summary>Console起動者の明示予算をrunnerへ継承する。保存物の要求値でhost予算を増やさない。</summary>
public static class DevRenderPipelineBudget
{
    public const string EnvironmentName = "ENGINE_RENDER_PIPELINE_INPUT_BYTES";
    public static long? InputBytes
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(EnvironmentName);
            if (value is null) return null;
            if (!long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long bytes)
                || bytes < 80 || bytes > int.MaxValue) throw new GameException("DEV_PIPELINE_BUDGET_POLICY");
            return bytes;
        }
    }
    public static bool IsBudgetEncoding(int encoding) => encoding is 5 or 6;
    public static int AssetLimit(string kind, int encoding)
        => kind == "render-pipeline" && IsBudgetEncoding(encoding)
            ? checked((int)(InputBytes ?? throw new GameException("DEV_PIPELINE_BUDGET_REQUIRED"))) : 1024 * 1024;
}
