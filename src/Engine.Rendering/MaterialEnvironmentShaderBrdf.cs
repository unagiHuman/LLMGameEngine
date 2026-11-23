namespace Engine.Rendering;

public static partial class MaterialEnvironmentShader
{
    // Fixed Forward and the public typed material graph use the same split-sum fit.
    private static readonly string EnvironmentBrdfSource = LoadEnvironmentBrdf();

    private static string LoadEnvironmentBrdf()
    {
        using var stream = typeof(MaterialEnvironmentShader).Assembly.GetManifestResourceStream("llmge/environment-brdf.slang")
            ?? throw new InvalidOperationException("Missing environment BRDF shader resource.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string EnvironmentBrdfExpression(string term)
    {
        var function = EnvironmentBrdfSource.AsSpan(EnvironmentBrdfSource.IndexOf($"float3 environment{term}Weight(", StringComparison.Ordinal));
        const string start = "return ";
        function = function[(function.IndexOf(start, StringComparison.Ordinal) + start.Length)..];
        return function[..function.IndexOf(';')].ToString();
    }
}
