using System.Runtime.InteropServices;
using Engine.Js.Game;

// Observe actual dyld images inside the process (also works with hardened runtime).
// Never ask the engine to start with a missing library: its ordinary developer
// path could otherwise fall back to a system-wide MoltenVK.
string[] libraries = ["libnode.dylib", "libshaderc_shared.dylib", "libMoltenVK.dylib"];
var pending = new HashSet<string>(libraries);
var root = AppContext.BaseDirectory;
var bundled = new DirectoryInfo(root).Name == "MacOS";
string expected = bundled ? Path.GetFullPath(Path.Combine(root, "../Frameworks")) : root;
foreach (string name in libraries)
    if (!File.Exists(Path.Combine(root, name)) || !File.Exists(Path.Combine(expected, name)))
        throw new FileNotFoundException("Missing local library", name);

int frames = 0;
void Observe()
{
    uint count = ImageCount();
    for (uint i = 0; i < count; i++)
    {
        var path = Marshal.PtrToStringUTF8(ImageName(i));
        if (path == null || !libraries.Contains(Path.GetFileName(path))) continue;
        var name = Path.GetFileName(path);
        var actual = File.ResolveLinkTarget(path, true)?.FullName ?? Path.GetFullPath(path);
        if (pending.Remove(name)) Console.WriteLine("PROBE_IMAGE " + actual);
        if (actual != Path.Combine(expected, name))
            throw new InvalidOperationException("Unexpected library: " + actual);
    }
}
int code = JsGame.Run(args, new JsGameOptions
{
    Title = "Lake",
    BeforeFrame = (_, _) => { if (frames++ % 10 == 0 && pending.Count != 0) Observe(); }
});
if (code != 0) return code;
if (pending.Count == 0) return 0;
Console.Error.WriteLine("Unobserved libraries: " + string.Join(", ", pending));
return 3;

[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_image_count")]
static extern uint ImageCount();
[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_get_image_name")]
static extern nint ImageName(uint i);
