using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal sealed record TrailCookedLook(TrailLook Look, string Path, string Sha256);
internal sealed record TrailContentManifest(int SchemaVersion, string Contract, string SourceHash, string EngineBuildHash, string GameBuildHash, TrailCookedLook[] Looks, string GameId = "lantern-trail");
internal sealed record TrailPayloadFile(string Path, long Bytes, string Sha256);
internal sealed record TrailDistributionManifest(int SchemaVersion, string Contract, string Runtime, string Rid, TrailPayloadFile[] Files);

// Player-owned products only. No engine root, compiler, cache or C# source is resolved here.
internal sealed class TrailPlayerContent
{
    internal readonly TrailContentManifest Manifest;
    private readonly Dictionary<string, byte[]> packages = new(StringComparer.Ordinal);
    private TrailPlayerContent(TrailContentManifest manifest) => Manifest = manifest;
    internal byte[] Package(TrailLook look)
    {
        if (!Manifest.Looks.Any(p => p.Look == look)) throw new RenderContractException("PLAYER_LOOK_NOT_COOKED");
        return packages[look.Id];
    }
    internal static TrailPlayerContent Load(string root)
    {
        root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
        var distribution = JsonSerializer.Deserialize<TrailDistributionManifest>(File.ReadAllText(System.IO.Path.Combine(root, "distribution.manifest.json")), TrailRuntime.Json)
            ?? throw new InvalidDataException("PLAYER_MANIFEST");
        if (distribution.SchemaVersion != 1 || distribution.Contract != "lantern-trail-player-v1" || distribution.Runtime != "CoreCLR-self-contained" || distribution.Rid != "win-x64"
            || distribution.Files is not { Length: > 0 and <= 1024 }) throw new InvalidDataException("PLAYER_MANIFEST_CONTRACT");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in distribution.Files)
        {
            if (!paths.Add(entry.Path)) throw new InvalidDataException("PLAYER_DUPLICATE_PATH");
            string path = Resolve(root, entry.Path);
            if (new FileInfo(path).Length != entry.Bytes || TrailRuntime.Hash(File.ReadAllBytes(path)) != entry.Sha256) throw new InvalidDataException("PLAYER_PAYLOAD_HASH: " + entry.Path);
        }
        var manifest = JsonSerializer.Deserialize<TrailContentManifest>(File.ReadAllText(Resolve(root, "content/trail-content.json")), TrailRuntime.Json)
            ?? throw new InvalidDataException("PLAYER_CONTENT");
        if (manifest.SchemaVersion != 1 || manifest.Contract != "lantern-trail-content-v1" || manifest.Looks is not { Length: 2 }
            || manifest.EngineBuildHash != TrailRuntime.Hash(File.ReadAllBytes(typeof(ForwardRenderer).Assembly.Location))
            || manifest.GameBuildHash != TrailRuntime.Hash(File.ReadAllBytes(typeof(TrailGame).Assembly.Location))) throw new InvalidDataException("PLAYER_BUILD_BINDING");
        var result = new TrailPlayerContent(manifest);
        foreach (var entry in manifest.Looks)
        {
            byte[] bytes = File.ReadAllBytes(Resolve(root, "content/" + entry.Path));
            if (TrailRuntime.Hash(bytes) != entry.Sha256) throw new InvalidDataException("PLAYER_COOK_HASH");
            _ = DevelopmentPipelinePackage.Load(bytes);
            result.packages.Add(entry.Look.Id, bytes);
        }
        return result;
    }
    private static string Resolve(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Contains('\\') || System.IO.Path.IsPathRooted(relative) || relative.Split('/').Any(p => p is "" or "." or "..")) throw new InvalidDataException("PLAYER_PAYLOAD_PATH");
        string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
        if (!path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PLAYER_PAYLOAD_PATH");
        for (string? p = path; p is not null; p = System.IO.Path.GetDirectoryName(p))
        {
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("PLAYER_PAYLOAD_REDIRECT");
            if (string.Equals(p, root, StringComparison.OrdinalIgnoreCase)) break;
        }
        return path;
    }
    internal static void Export(TrailRuntime runtime, string sourceHash, string output)
    {
        Directory.CreateDirectory(output); var looks = new List<TrailCookedLook>();
        foreach (var look in new[] { TrailLook.Day, TrailLook.Night })
        {
            if (!runtime.Preview(look)) throw new InvalidOperationException(runtime.Error);
            byte[] package = runtime.Package(); string name = look.Id + ".pipeline";
            File.WriteAllBytes(System.IO.Path.Combine(output, name), package); looks.Add(new(look, name, TrailRuntime.Hash(package)));
        }
        var manifest = new TrailContentManifest(1, "lantern-trail-content-v1", sourceHash,
            TrailRuntime.Hash(File.ReadAllBytes(typeof(ForwardRenderer).Assembly.Location)), TrailRuntime.Hash(File.ReadAllBytes(typeof(TrailGame).Assembly.Location)), looks.ToArray(), runtime.Code.GameId);
        File.WriteAllText(System.IO.Path.Combine(output, "trail-content.json"), JsonSerializer.Serialize(manifest, TrailRuntime.Json));
    }
}
