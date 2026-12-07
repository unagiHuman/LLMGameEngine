using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned named material products shared by the skeleton Cook and product host.</summary>
public static class AuthorShaderMaterialProduct
{
    private const string LibraryName = "material-library.json";
    private const string EmptyEnvironmentReference = "builtin:empty-scene-environment";

    public static string Save(string directory, MaterialProgramLibrary library)
    {
        if (!library.IsAuthorComposition)
            throw new RenderContractException("AUTHOR_MATERIAL_LIBRARY_REQUIRED");
        var saved = new HashSet<string>(StringComparer.Ordinal);
        string Export(MaterialShaderPackage package)
        {
            string folder = "materials/" + package.Manifest.CacheKey;
            if (saved.Add(folder))
            {
                var output = Directory.CreateDirectory(Path.Combine(directory, folder)).FullName;
                foreach (var (name, bytes) in package.ExportFiles())
                    File.WriteAllBytes(Path.Combine(output, name), bytes);
            }
            return folder + "/package.json";
        }
        var bytes = Encoding.UTF8.GetBytes(MaterialProgramLibraryJson.Write(library, Export,
            _ => throw new RenderContractException("MATERIAL_TEXTURE_EXPORT_REQUIRED"),
            cube => cube.ContentSha256 == AuthorShaderComposition.EmptySceneCube.Value.ContentSha256 ? EmptyEnvironmentReference
                : throw new RenderContractException("MATERIAL_CUBE_EXPORT_REQUIRED")));
        File.WriteAllBytes(Path.Combine(directory, LibraryName), bytes);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    public static MaterialProgramLibrary Load(string directory, string expectedHash) => Load(directory, expectedHash, null);

    /// <summary>Load a cooked library with the explicit field extent budget of its verified owning plan.</summary>
    public static MaterialProgramLibrary Load(string directory, string expectedHash, ColorPipelinePlan? plan)
    {
        string path = Path.Combine(directory, LibraryName);
        if (!File.Exists(path))
            throw new RenderContractException("MATERIAL_LIBRARY_SIZE");
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is <= 0 or > 1048576) throw new RenderContractException("MATERIAL_LIBRARY_SIZE");
        byte[] bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != expectedHash)
            throw new RenderContractException("MATERIAL_LIBRARY_HASH");
        var programs = new Dictionary<string, MaterialShaderPackage>(StringComparer.Ordinal);
        MaterialShaderPackage LoadProgram(string reference)
        {
            if (programs.TryGetValue(reference, out var existing)) return existing;
            const string prefix = "materials/";
            const string suffix = "/package.json";
            const int keyLength = 64;
            if (!reference.StartsWith(prefix, StringComparison.Ordinal) ||
                !reference.EndsWith(suffix, StringComparison.Ordinal) || reference.Length != prefix.Length + keyLength + suffix.Length)
                throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");
            string key = reference.Substring(prefix.Length, keyLength);
            if (!key.All(char.IsAsciiHexDigitLower))
                throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");
            var package = MaterialShaderPackage.Load(Path.Combine(directory, reference));
            if (package.Manifest.CacheKey != key) throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");
            programs.Add(reference, package);
            return package;
        }
        var library = MaterialProgramLibraryJson.Read(bytes, directory, LoadProgram,
            _ => throw new RenderContractException("MATERIAL_TEXTURE_EXPORT_REQUIRED"),
            reference => reference == EmptyEnvironmentReference ? AuthorShaderComposition.EmptySceneCube.Value
                : throw new RenderContractException("MATERIAL_CUBE_EXPORT_REQUIRED"), authorFieldBudget: plan?.MaterialFieldExtentBudget);
        if (!library.IsAuthorComposition) throw new RenderContractException("AUTHOR_MATERIAL_LIBRARY_REQUIRED");
        return library;
    }
}
