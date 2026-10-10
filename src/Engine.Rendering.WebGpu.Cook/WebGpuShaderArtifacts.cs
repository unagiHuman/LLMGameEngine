using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Engine.Rendering.WebGpu.Cook;

public static class WebGpuShaderArtifacts
{
    /// <summary>Exports content and publishes its hash manifest last. Consumers verify content against that manifest.</summary>
    public static WebGpuShaderCliReceipt Write(WebGpuShaderResult result, string outputDirectory, string name)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9_-]{1,128}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))) throw new ArgumentException("Invalid artifact name.");
        string directory = Path.GetFullPath(outputDirectory);
        WebGpuShaderCooker.RefuseRedirected(directory);
        Directory.CreateDirectory(directory);
        string wgsl = Path.Combine(directory, name + ".wgsl"), reflection = Path.Combine(directory, name + ".reflection.json"), manifest = Path.Combine(directory, name + ".manifest.json");
        foreach (string path in new[] { wgsl, reflection, manifest }) WebGpuShaderCooker.RefuseRedirected(path);
        // Preserve Slang's original bytes, including CRLF; the manifest hashes those exact bytes.
        File.WriteAllText(wgsl, result.Wgsl, new UTF8Encoding(false, true));
        File.WriteAllText(reflection, result.SlangReflectionJson, new UTF8Encoding(false, true));
        string temporary = manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(result.Manifest, WebGpuShaderJson.Default.WebGpuShaderManifest));
        File.Move(temporary, manifest, overwrite: true);
        return new(wgsl, reflection, manifest, result.Manifest.CacheKey, result.Telemetry);
    }
}
