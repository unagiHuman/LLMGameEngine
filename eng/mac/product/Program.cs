using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Js.Game;

#if ENGINE_JS_PHYSICS
Engine.Js.Physics.JsPhysics.Enable();
#endif
string root = AppContext.BaseDirectory;
string frameworks = Path.GetFullPath(Path.Combine(root, "../Frameworks"));
string[] settings = File.ReadAllLines(Path.Combine(root, "../Resources/player.txt"));
string[] libraries = ["libnode.dylib", "libshaderc_shared.dylib", "libMoltenVK.dylib"];
var pending = new HashSet<string>(libraries);
foreach (string name in libraries)
{
    string path = Path.Combine(root, name);
    if (!File.Exists(path) || File.ResolveLinkTarget(path, true)?.FullName != Path.Combine(frameworks, name))
        throw new FileNotFoundException("Missing bundled library", name);
}

// Use the same user folder for play and explicit save tests. Ordinary release
// checks start empty and must never open the player's existing saves.
if (args.Contains("--use-saves"))
{
    string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
    if (!Path.IsPathFullyQualified(data)) return 2;
    args = [.. args.Where(a => a != "--use-saves"), "--storage", Path.Combine(data, "LLMGameEngine", "Games", settings[1])];
}
int frames = 0;
void Observe()
{
    uint count = ImageCount();
    for (uint i = 0; i < count; i++)
    {
        string path = Marshal.PtrToStringUTF8(ImageName(i));
        if (path == null || !libraries.Contains(Path.GetFileName(path))) continue;
        string name = Path.GetFileName(path);
        string actual = File.ResolveLinkTarget(path, true)?.FullName ?? Path.GetFullPath(path);
        if (actual != Path.Combine(frameworks, name))
            throw new InvalidOperationException("Unexpected library: " + actual);
        if (pending.Remove(name)) Console.WriteLine("PRODUCT_IMAGE " + name);
    }
}
string ticket = Environment.GetEnvironmentVariable("ENGINE_PRODUCT_CHECK");
Environment.SetEnvironmentVariable("ENGINE_PRODUCT_CHECK", null);
int code = JsGame.Run(args, new JsGameOptions {
    Title = settings[0], StorageId = settings[1],
    BeforeFrame = (_, _) => { if (frames++ % 10 == 0 && pending.Count != 0) Observe(); }
});
if (code != 0 || string.IsNullOrEmpty(ticket)) return code;
if (pending.Count != 0 || frames == 0) return 3;
string proof = args switch {
    ["--self-test"] => "self",
    ["--stats", var file, "--seconds", "10"] => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))),
    _ => throw new ArgumentException("Unexpected product check")
};
Console.WriteLine($"PRODUCT_OK {ticket} {proof}");
return 0;

[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_image_count")]
static extern uint ImageCount();
[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_get_image_name")]
static extern nint ImageName(uint i);
