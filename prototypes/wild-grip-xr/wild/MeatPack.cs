using Engine.Rendering.Vulkan;

namespace MeatVolumePrototype;

/// <summary>The compiled materials of the evening, a folder for each: written on a Mac, read by the iPhone app, which cannot compile shaders.</summary>
internal static class MeatPack
{
    private const string Standard = "-standard", Entry = "package.json";
    public static void Write(string folder, MaterialProgramLibrary programs, MaterialShaderPackage standard)
    {
        if (Directory.Exists(folder)) throw new IOException("Output exists: " + folder);
        foreach (var (id, package) in programs.Programs.Append(new(Standard, standard)))
        {
            string own = Path.Combine(folder, id), entry = Path.GetFileName(package.PackagePath); Directory.CreateDirectory(own);
            foreach (var (name, bytes) in package.ExportFiles()) File.WriteAllBytes(Path.Combine(own, name == entry ? Entry : name), bytes);
        }
    }
    public static (MaterialProgramLibrary Programs, MaterialShaderPackage Standard) Read(string folder)
    {
        var packages = Directory.GetDirectories(folder).AsParallel().Select(own => (Id: Path.GetFileName(own), Package: MaterialShaderPackage.Load(Path.Combine(own, Entry)))).ToDictionary(p => p.Id, p => p.Package, StringComparer.Ordinal);
        packages.Remove(Standard, out var standard); return (new(packages), standard!);
    }
}
