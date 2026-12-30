using Engine.Gameplay;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

// Lets the split packager detect a pre-Android manifest reader without loading its code.
[assembly: System.Reflection.AssemblyMetadata("Engine.Sdk.Pack", "android-arm64")]

namespace Engine.Gameplay.SdkGenerator;

public sealed record BinarySdkFile(string Path, string Sha256, long Bytes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pack = null);
public sealed record BinarySdkProfile(string TemplateId, string PropsPath, string[] PublicAssemblies,
    string BinariesPathCoreClr, string BinariesPathNativeAot,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BinariesPathWasm = null);
public sealed record BinarySdkComponent(string Name, string Sha256, long Bytes);
public sealed record BinarySdkManifest(int SchemaVersion, string Contract, string SdkVersion,
    string TargetFramework, string RuntimeIdentifier, BinarySdkFile[] Files, BinarySdkProfile[] Profiles,
    string SourcesPath, string? SourceRevision = null, string? SourceManifestPath = null, string? SourceFingerprint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int FixedShaderContract = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BinarySdkComponent[]? Components = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Browser = null);
public sealed record GeneratedBinarySdkBinding(string SdkRoot, string ManifestSha256, string ProfileId,
    string PropsPath, string SourcesPath, string? SourceRevision, string? SourceManifestPath, string? SourceFingerprint);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(BinarySdkManifest))]
internal partial class BinarySdkJson : JsonSerializerContext;

/// <summary>Verified binary SDK payload. Reference sources are deliberately outside the build proof.</summary>
internal sealed class BinarySdkBinding
{
    private static readonly string[] RequiredFixedShaders = ["shaders/geometry-validate.comp.spv", "shaders/resource-pack.comp.spv",
        "shaders/finite-validation.comp.spv", "shaders/hdr.frag.spv", "shaders/hdr.frag.spv.reflection.json",
        "shaders/neural.comp.spv", "shaders/neural.comp.spv.reflection.json"];
    private static readonly string[] RequiredForwardFxaaShaders = ["shaders/forward-fxaa.comp.spv", "shaders/forward-fxaa.comp.spv.reflection.json"];
    internal string Root { get; }
    internal string ManifestSha256 { get; }
    private readonly BinarySdkManifest manifest;
    private BinarySdkProfile? profile;

    private BinarySdkBinding(string root, string hash, BinarySdkManifest value)
    { Root = root; ManifestSha256 = hash; manifest = value; }

    internal static BinarySdkBinding Load(string sdkRoot, string? templateId = null, string? expectedHash = null)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sdkRoot));
        RejectBuildSyntax(root);
        string path = AssetCache.SafePath(root, "binary-sdk.json");
        var streams = new List<FileStream>();
        try
        {
            var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read); streams.Add(input);
            if (input.Length is < 2 or > 1_048_576) throw new GameException("SDK_BINARY_MANIFEST_BOUNDS");
            byte[] bytes = new byte[(int)input.Length]; input.ReadExactly(bytes);
            string hash = GameFormat.Hash(bytes);
            if (expectedHash is not null && (!ValidHash(expectedHash) || hash != expectedHash))
                throw new GameException("SDK_BINARY_MANIFEST_HASH");
            using var strict = GameFormat.ParseStrict(bytes);
            var value = JsonSerializer.Deserialize(bytes, BinarySdkJson.Default.BinarySdkManifest)
                ?? throw new GameException("SDK_BINARY_MANIFEST");
            bool modular = value.SchemaVersion == 2 && value.Contract == "engine-binary-sdk-v2";
            if (!modular && (value.SchemaVersion != 1 || value.Contract != "engine-binary-sdk-v1") || value.SdkVersion != "10.0.403" ||
                value.TargetFramework != "net10.0" || value.RuntimeIdentifier != "win-x64" || value.SourcesPath != "sources" ||
                value.Files is not { Length: > 0 and <= 4096 } || value.Profiles is not { Length: > 0 and <= 64 } ||
                value.SourceRevision is { Length: > 256 } ||
                value.SourceManifestPath is not (null or "sources/source-manifest.json") ||
                (value.SourceFingerprint is not null && !ValidHash(value.SourceFingerprint)) || value.FixedShaderContract is < 0 or > 2)
                throw new GameException("SDK_BINARY_MANIFEST_SCHEMA");
            // Older manifests either predate components or include all three pins.
            if (value.Browser.HasValue && value.Components is null ||
                value.Components is { } components &&
                (components.Any(c => c is null || !ValidHash(c.Sha256) || c.Bytes <= 0) ||
                 (value.Browser == false
                    ? components is not [{ Name: "windows-native" }]
                    : components is not [{ Name: "web" }, { Name: "browser-wasm" }, { Name: "windows-native" }])))
                throw new GameException("SDK_BINARY_COMPONENT_SCHEMA");
            var inventory = new Dictionary<string, BinarySdkFile>(StringComparer.OrdinalIgnoreCase);
            var largeFiles = new List<(FileStream Stream, string Sha256)>();
            // The immutable inventory includes the absent packs too. A partially
            // installed pack is never valid, including for unrelated profiles.
            var installed = new Dictionary<string, bool>(StringComparer.Ordinal);
            long total = 0;
            foreach (var file in value.Files)
            {
                if (file is null || file.Path is null || file.Path.Contains('\\') ||
                    file.Path.Equals("sources", StringComparison.OrdinalIgnoreCase) ||
                    file.Path.StartsWith("sources/", StringComparison.OrdinalIgnoreCase) ||
                    !ValidHash(file.Sha256) || file.Bytes is < 0 or > 536_870_912 ||
                    !inventory.TryAdd(file.Path, file)) throw new GameException("SDK_BINARY_FILE_SCHEMA");
                RejectBuildSyntax(file.Path);
                string payload = AssetCache.SafePath(root, file.Path);
                if ((value.FixedShaderContract >= 1 && RequiredFixedShaders.Contains(file.Path, StringComparer.OrdinalIgnoreCase)
                    || value.FixedShaderContract >= 2 && RequiredForwardFxaaShaders.Contains(file.Path, StringComparer.OrdinalIgnoreCase)) && !File.Exists(payload))
                    throw new GameException("SDK_BINARY_FIXED_SHADER_MISSING: " + payload);
                total = checked(total + file.Bytes);
                if (total > 2_147_483_648L) throw new GameException("SDK_BINARY_PAYLOAD_BOUNDS");
                const string android = "platforms/android-arm64/";
                if (file.Path.StartsWith(android, StringComparison.OrdinalIgnoreCase) != (file.Pack == "android-arm64") ||
                    file.Pack == "android-arm64" && !file.Path.StartsWith(android, StringComparison.Ordinal))
                    throw new GameException("SDK_BINARY_FILE_SCHEMA");
                if (file.Pack is string pack)
                {
                    if (!modular || pack is not ("addons" or "csharp" or "csharp-web" or "android-arm64") ||
                        file.Path is "modules.json" or "build/profiles/js-three-v1.props")
                        throw new GameException("SDK_BINARY_FILE_SCHEMA");
                    bool present = File.Exists(payload);
                    if (!installed.TryAdd(pack, present) && installed[pack] != present)
                        throw new GameException("SDK_MODULE_INCOMPLETE: " + pack + " " + file.Path);
                    if (!present) continue;
                }
                var stream = File.Open(payload, FileMode.Open, FileAccess.Read, FileShare.Read); streams.Add(stream);
                if (stream.Length != file.Bytes) throw new GameException("SDK_BINARY_FILE_HASH");
                if (file.Bytes >= 1024 * 1024) largeFiles.Add((stream, file.Sha256));
                else if (Convert.ToHexStringLower(SHA256.HashData(stream)) != file.Sha256)
                    throw new GameException("SDK_BINARY_FILE_HASH");
            }
            // These are independent read-locked streams. Verify the largest files first to
            // bound the tail while retaining full inventory and content verification.
            var hashing = largeFiles.OrderByDescending(file => file.Stream.Length).ToArray();
            var mismatches = new bool[hashing.Length];
            var errors = new System.Runtime.ExceptionServices.ExceptionDispatchInfo?[hashing.Length];
            Parallel.For(0, hashing.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var (stream, expected) = hashing[i];
                try { mismatches[i] = Convert.ToHexStringLower(SHA256.HashData(stream)) != expected; }
                catch (IOException error) { errors[i] = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); }
            });
            for (int i = 0; i < hashing.Length; i++)
            {
                errors[i]?.Throw();
                if (mismatches[i]) throw new GameException("SDK_BINARY_FILE_HASH");
            }
            if (value.FixedShaderContract >= 1)
                foreach (string required in RequiredFixedShaders)
                    if (!inventory.ContainsKey(required)) throw new GameException("SDK_BINARY_FIXED_SHADER_MISSING: " + AssetCache.SafePath(root, required));
            if (value.FixedShaderContract >= 2)
                foreach (string required in RequiredForwardFxaaShaders)
                    if (!inventory.ContainsKey(required)) throw new GameException("SDK_BINARY_FIXED_SHADER_MISSING: " + AssetCache.SafePath(root, required));
            VerifyPayloadInventory(root, inventory.Values
                .Where(f => f.Pack == null || installed[f.Pack])
                .ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase));
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in value.Profiles)
            {
                if (item is null || !ValidName(item.TemplateId) || !names.Add(item.TemplateId) ||
                    item.PropsPath is null || !item.PropsPath.EndsWith(".props", StringComparison.Ordinal) ||
                    !inventory.ContainsKey(item.PropsPath) || item.PublicAssemblies is not { Length: > 0 and <= 64 })
                    throw new GameException("SDK_BINARY_PROFILE_SCHEMA");
                string props = AssetCache.SafePath(root, item.PropsPath); RejectBuildSyntax(props);
                ValidateDirectory(root, item.BinariesPathCoreClr);
                ValidateDirectory(root, item.BinariesPathNativeAot);
                if (item.BinariesPathWasm is not null)
                {
                    if (item.TemplateId is not ("browser-host-v1" or "browser-scene-v1" or "browser-surface-v1")) throw new GameException("SDK_BINARY_WASM_PROFILE");
                    ValidateDirectory(root, item.BinariesPathWasm);
                }
                else if (item.TemplateId is "browser-host-v1" or "browser-scene-v1" or "browser-surface-v1") throw new GameException("SDK_BINARY_WASM_PROFILE");
                foreach (string payload in inventory.Keys.Where(p =>
                    p.StartsWith(item.BinariesPathNativeAot + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    string fileName = Path.GetFileName(payload);
                    if (fileName.Equals("Engine.Reload.CoreClr", StringComparison.OrdinalIgnoreCase) ||
                        fileName.StartsWith("Engine.Reload.CoreClr.", StringComparison.OrdinalIgnoreCase) ||
                        fileName.Equals("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase) ||
                        fileName.StartsWith("Microsoft.CodeAnalysis.", StringComparison.OrdinalIgnoreCase))
                        throw new GameException("SDK_BINARY_NATIVE_CORECLR_PAYLOAD");
                }
                var assemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string assembly in item.PublicAssemblies)
                {
                    // Web profiles share the verified scene-window closure. Their one
                    // additional runtime assembly is pinned by the optional web component.
                    if (value.Components != null && item.BinariesPathWasm != null)
                    {
                        if (!ValidAssembly(assembly) || !assemblies.Add(assembly) ||
                            (assembly != "Engine.Gameplay.Browser.Runtime" &&
                             !inventory.ContainsKey("lib/scene-window/coreclr/" + assembly + ".dll")))
                            throw new GameException("SDK_BINARY_PUBLIC_API");
                        continue;
                    }
                    if (!ValidAssembly(assembly) || !assemblies.Add(assembly) ||
                        !inventory.ContainsKey(item.BinariesPathCoreClr + "/" + assembly + ".dll") ||
                        !inventory.ContainsKey(item.BinariesPathNativeAot + "/" + assembly + ".dll") ||
                        item.BinariesPathWasm is not null && !inventory.ContainsKey(item.BinariesPathWasm + "/" + assembly + ".dll"))
                        throw new GameException("SDK_BINARY_PUBLIC_API");
                }
            }
            if (value.Browser is bool browser &&
                value.Profiles.Count(p => p.BinariesPathWasm != null) != (browser ? 3 : 0))
                throw new GameException("SDK_BINARY_WASM_PROFILE");
            var result = new BinarySdkBinding(root, hash, value);
            if (templateId is not null) result.SelectProfile(templateId);
            return result;
        }
        finally { foreach (var stream in streams) stream.Dispose(); }
    }

    internal void SelectProfile(string templateId, string[]? publicAssemblies = null)
    {
        if (manifest.Browser == false && templateId.StartsWith("browser-", StringComparison.Ordinal))
            throw new GameException("SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。");
        profile = manifest.Profiles.SingleOrDefault(p => p.TemplateId == templateId)
            ?? throw new GameException("SDK_BINARY_PROFILE");
        if (manifest.SchemaVersion == 2 && !File.Exists(AssetCache.SafePath(Root, profile.PropsPath)))
            throw new GameException("SDK_MODULE_MISSING: engine modules add " +
                manifest.Files.Single(f => f.Path == profile.PropsPath).Pack);
        if (publicAssemblies is not null && !profile.PublicAssemblies.SequenceEqual(publicAssemblies))
            throw new GameException("SDK_BINARY_PUBLIC_API");
    }

    internal void PrepareOutput(string output)
    {
        string target = Path.GetFullPath(output);
        for (string? ancestor = target; ancestor is not null; ancestor = Path.GetDirectoryName(ancestor))
            if ((File.Exists(ancestor) || Directory.Exists(ancestor)) &&
                (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0)
                throw new GameException("SDK_BINARY_OUTPUT_PATH");
        if (target.Equals(Root, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(Path.TrimEndingDirectorySeparator(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new GameException("SDK_BINARY_GAME_IN_SDK_ROOT");
        _ = RelativeRoot(target);
        if (File.Exists(target)) throw new GameException("OUTPUT_EXISTS");
        if (!Directory.Exists(target)) { Directory.CreateDirectory(target); return; }
        if (!Directory.EnumerateFileSystemEntries(target).Any()) return;
        if (!Root.StartsWith(Path.TrimEndingDirectorySeparator(target) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new GameException("OUTPUT_EXISTS");
        // A pre-existing nested SDK is allowed, but no previous game or unrelated sibling
        // can be overwritten. Follow only the path to the already verified SDK root.
        string current = target;
        foreach (string segment in Path.GetRelativePath(target, Root).Split(Path.DirectorySeparatorChar))
        {
            string next = Path.Combine(current, segment);
            string[] entries = Directory.GetFileSystemEntries(current);
            if (entries.Length != 1 || !entries[0].Equals(next, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(next))
                throw new GameException("OUTPUT_EXISTS");
            current = next;
        }
    }

    internal void WriteProject(string output, string name, string projectText)
        => WriteProject(output, name, XDocument.Parse(projectText));

    internal void WriteProject(string output, string name, XDocument project)
    {
        var selected = profile ?? throw new GameException("SDK_BINARY_PROFILE");
        string relative = RelativeRoot(output);
        var root = project.Root ?? throw new GameException("SDK_BINARY_PROJECT");
        foreach (var item in root.Descendants("ProjectReference").ToArray()) item.Remove();
        foreach (var item in root.Descendants("Reference").Where(r =>
            (string?)r.Attribute("Include") is "Microsoft.CodeAnalysis" or "Microsoft.CodeAnalysis.CSharp").ToArray()) item.Remove();
        foreach (var item in root.Descendants("_LockedWindowsSdkRoot").ToArray()) item.Remove();
        foreach (var item in root.Descendants("AdditionalNativeLibraryDirectories").ToArray()) item.Remove();
        foreach (var item in root.Descendants("Target").Where(t =>
            (string?)t.Attribute("Name") == "CheckLockedWindowsSdk").ToArray()) item.Remove();
        string sdkExpression = "$(MSBuildProjectDirectory)/" + (relative == "." ? "" : relative + "/");
        string propsRelative = (relative == "." ? "" : relative + "/") + selected.PropsPath;
        var properties = new XElement("PropertyGroup",
            new XElement("EngineBinarySdkRoot", sdkExpression),
            new XElement("EngineBinarySdkManifestSha256", ManifestSha256),
            new XElement("EngineBinarySdkProfile", selected.TemplateId));
        // Some historic Physics templates inherited these from the engine checkout.
        // A binary game must carry the same settings without importing that checkout.
        foreach (var setting in new (string Name, string Value)[]
        {
            ("TargetFramework", "net10.0"), ("LangVersion", "14.0"), ("Nullable", "enable"),
            ("ImplicitUsings", "enable"), ("TreatWarningsAsErrors", "true"), ("Deterministic", "true"),
            ("RestorePackagesWithLockFile", "true"), ("IsAotCompatible", "true"),
            ("WindowsSdkPackageVersion", "10.0.26100.9169")
        }) if (!root.Descendants(setting.Name).Any()) properties.Add(new XElement(setting.Name, setting.Value));
        foreach (var item in root.Descendants("NuGetLockFilePath").ToArray()) item.Remove();
        if (selected.BinariesPathWasm is null)
        {
            properties.Add(new XElement("NuGetLockFilePath", new XAttribute("Condition", "'$(PublishAot)' != 'true'"), "packages.binary-coreclr.lock.json"));
            properties.Add(new XElement("NuGetLockFilePath", new XAttribute("Condition", "'$(PublishAot)' == 'true'"), "packages.binary-nativeaot.lock.json"));
        }
        else
        {
            properties.Add(new XElement("NuGetLockFilePath", new XAttribute("Condition", "'$(RuntimeIdentifier)' != 'browser-wasm' and '$(PublishAot)' != 'true'"), "packages.binary-coreclr.lock.json"));
            properties.Add(new XElement("NuGetLockFilePath", new XAttribute("Condition", "'$(RuntimeIdentifier)' != 'browser-wasm' and '$(PublishAot)' == 'true'"), "packages.binary-nativeaot.lock.json"));
            properties.Add(new XElement("NuGetLockFilePath", new XAttribute("Condition", "'$(RuntimeIdentifier)' == 'browser-wasm'"), "packages.binary-wasm.lock.json"));
        }
        // Add SDK exclusions before its Import and the implicit SDK target imports. A nested SDK
        // contains reference .cs files which must never enter the game's default Compile glob.
        string exclude = relative == "." ? "**/*" : relative + "/**/*";
        if (relative == ".") throw new GameException("SDK_BINARY_GAME_IN_SDK_ROOT");
        properties.Add(new XElement("DefaultItemExcludes", "$(DefaultItemExcludes);" + exclude));
        root.Add(properties, new XElement("Import", new XAttribute("Project", propsRelative)),
            new XElement("ItemGroup", new XElement("Compile", new XAttribute("Remove", relative + "/**/*.cs"))));
        if (root.Descendants("ProjectReference").Any()) throw new GameException("SDK_BINARY_SOURCE_REFERENCE");
        project.Save(Path.Combine(output, name + ".csproj"));
        File.WriteAllText(Path.Combine(output, "global.json"), "{\n  \"sdk\": {\n    \"version\": \"10.0.403\",\n    \"rollForward\": \"disable\",\n    \"allowPrerelease\": false\n  }\n}\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "Directory.Build.props"), "<Project />\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "Directory.Build.targets"), "<Project />\n", new UTF8Encoding(false));
        bool js = selected.TemplateId.StartsWith("js-", StringComparison.Ordinal);
        var nuget = new XDocument(new XElement("configuration", new XElement("packageSources",
            new XElement("clear"), new XElement("add", new XAttribute("key", "EngineBinarySdk"),
                new XAttribute("value", relative + "/packages")),
            js ? new XElement("add", new XAttribute("key", "nuget.org"), new XAttribute("value", "https://api.nuget.org/v3/index.json")) : null),
            // JS games: the native shaderc comes from nuget.org (not in the SDK); everything else, libnode included (J27), from the SDK feed.
            js ? new XElement("packageSourceMapping",
                new XElement("packageSource", new XAttribute("key", "nuget.org"),
                    new XElement("package", new XAttribute("pattern", "Silk.NET.Shaderc.Native"))),
                new XElement("packageSource", new XAttribute("key", "EngineBinarySdk"), new XElement("package", new XAttribute("pattern", "*")))) : null));
        nuget.Save(Path.Combine(output, "NuGet.Config"));
        File.WriteAllText(Path.Combine(output, "BINARY-SDK.md"),
            "# Binary engine SDK\n\nThis game compiles against the SDK DLLs through `" + propsRelative + "`. " +
            "It has no engine ProjectReference. The SDK manifest SHA256 is pinned in the game project; regenerate explicitly after replacing the SDK.\n\n" +
            "Use docs/getting-started.md and find-api.ps1 for public API signatures and XML summaries. Engine sources are not distributed.\n\n" +
            "Build with .NET SDK 10.0.403: `dotnet build -c Release -r win-x64`. " +
            "Publish NativeAOT with `dotnet publish -c Release -r win-x64 -p:PublishAot=true`. " +
            "NativeAOT still requires the installed Windows C++ toolchain and performs whole-program compilation/linking. " +
            (js ? "NuGet.Config uses the SDK's packaged feed, and nuget.org only for Silk.NET.Shaderc.Native.\n"
                : "NuGet.Config uses only the SDK's packaged feed.\n"), new UTF8Encoding(false));
    }

    internal GeneratedBinarySdkBinding Describe(string output)
    {
        var selected = profile ?? throw new GameException("SDK_BINARY_PROFILE");
        return new(RelativeRoot(output), ManifestSha256, selected.TemplateId, selected.PropsPath,
            manifest.SourcesPath, manifest.SourceRevision, manifest.SourceManifestPath, manifest.SourceFingerprint);
    }

    internal IEnumerable<string> GameFiles(string output)
    {
        var pending = new Stack<string>(); pending.Push(output);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string file in Directory.GetFiles(directory)) yield return file;
            foreach (string child in Directory.GetDirectories(directory))
                if (!Path.GetFullPath(child).Equals(Root, StringComparison.OrdinalIgnoreCase)) pending.Push(child);
        }
    }

    private string RelativeRoot(string output)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(output), Root).Replace('\\', '/');
        if (Path.IsPathRooted(relative)) throw new GameException("SDK_BINARY_PORTABLE_PATH");
        RejectBuildSyntax(relative); return relative;
    }

    private static void VerifyPayloadInventory(string root, Dictionary<string, BinarySdkFile> inventory)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(); pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                string relative = Path.GetRelativePath(root, entry).Replace('\\', '/');
                // Do not inspect even the attributes of the reference-source entry. Its
                // complete subtree may change or disappear independently of the SDK DLLs.
                if (relative.Equals("sources", StringComparison.OrdinalIgnoreCase)) continue;
                RejectBuildSyntax(relative);
                string safe = AssetCache.SafePath(root, relative);
                if ((File.GetAttributes(safe) & FileAttributes.Directory) != 0)
                {
                    pending.Push(safe); continue;
                }
                if (relative.Equals("binary-sdk.json", StringComparison.OrdinalIgnoreCase)) continue;
                // This one bounded, strictly validated SDK-local setting is not a
                // payload file. All manifest entries and other inventory remain checked.
                if (relative.Equals("dev-session-policy.json", StringComparison.Ordinal))
                {
                    using var policy = File.Open(safe, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (policy.Length is < 2 or > 128) throw new GameException("SDK_DEV_POLICY_INVALID");
                    byte[] policyBytes = new byte[(int)policy.Length]; policy.ReadExactly(policyBytes);
                    using var json = GameFormat.ParseStrict(policyBytes);
                    var element = json.RootElement;
                    if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Count() != 1 ||
                        !element.TryGetProperty("inPlaceSwap", out var value) || value.ValueKind != JsonValueKind.False)
                        throw new GameException("SDK_DEV_POLICY_INVALID");
                    continue;
                }
                if (!found.Add(relative) || !inventory.ContainsKey(relative))
                    throw new GameException("SDK_BINARY_FILE_INVENTORY");
            }
        }
        if (!found.SetEquals(inventory.Keys)) throw new GameException("SDK_BINARY_FILE_INVENTORY");
    }

    private static void ValidateDirectory(string root, string relative)
    {
        if (relative is null || relative.Contains('\\') || relative.EndsWith('/'))
            throw new GameException("SDK_BINARY_PROFILE_SCHEMA");
        RejectBuildSyntax(relative); _ = AssetCache.SafePath(root, relative);
    }
    private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool ValidName(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static bool ValidAssembly(string? value) => value is { Length: > 0 and <= 128 } &&
        value.StartsWith("Engine.", StringComparison.Ordinal) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_');
    internal static void RejectBuildSyntax(string path)
    {
        if (path.IndexOfAny(['$', '@', '%', ';', '*', '?', '\r', '\n']) >= 0)
            throw new GameException("SDK_BINARY_PATH_SYNTAX");
    }
}
